using System.Security.Cryptography;
using System.Text;
using Komunidad.Application.Audit;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class InvitationService(KomunidadDbContext database, IdentityStoreDbContext identity,
    UserManager<ApplicationUser> users, AdministrationActor actor, AuditContext audit, TimeProvider clock,
    IPrivacyNoticeProvider notices, IDataProtectionProvider protection) : IInvitationService
{
    private readonly IDataProtector protector = protection.CreateProtector("KomunidadPH.Invitation.Recipient.v1");

    public async Task<InvitationCreated> CreateAsync(CreateInvitationRequest request, CancellationToken cancellationToken)
    {
        var username = NormalizeUsername(request.Username);
        var role = AdministrationGuard.ParseRole(request.Role);
        if (request.Purpose is not ("onboarding" or "officer_turnover" or "role_change"))
        {
            throw new AdministrationException("invitation.invalid_purpose");
        }
        var notice = notices.GetCurrent();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        var roles = await AdministrationGuard.RequireAsync(database, actor, clock, cancellationToken);
        if (!roles.Any(x => RolePermissions.CanAssign(x, role)))
        {
            throw new AdministrationException("membership.role_not_delegable", AdministrationError.Forbidden);
        }
        var now = clock.GetUtcNow();
        if (role == AssociationRole.AuthorizedRepresentative && request.EndsAt is null)
        {
            throw new AdministrationException("invitation.invalid_dates");
        }
        var result = await IssueInTransactionAsync(database, request, username, role, notice, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<IReadOnlyList<DeveloperTeamInvitation>> InviteDeveloperTeamAsync(DeveloperTeamInviteRequest request,
        bool requireAcknowledgment, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } issuer) { throw TeamDenied(); }
        var username = NormalizeUsername(request.Username);
        var role = AdministrationGuard.ParseRole(request.Role);
        if (!RolePermissions.IsDeveloperStaff(role) || request.Projects is not { Count: > 0 and <= 25 } ||
            request.Projects.Contains(Guid.Empty) || request.Projects.Distinct().Count() != request.Projects.Count)
        {
            throw new AdministrationException("developer_team.invalid");
        }

        var notice = notices.GetCurrent();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var options = new DbContextOptionsBuilder<KomunidadDbContext>().UseNpgsql(database.Database.GetDbConnection()).Options;
        var issued = new List<DeveloperTeamInvitation>();
        // Adopt the same transaction and take tenant locks in the same order for every batch.
        foreach (var tenantId in request.Projects.Order())
        {
            await using var project = new KomunidadDbContext(options, new TenantScope(tenantId), audit);
            await project.Database.UseTransactionAsync(transaction.GetDbTransaction(), ct);
            await AdministrationGuard.LockTenantAsync(project, ct);
            var now = clock.GetUtcNow();
            var term = await DeveloperTeamAccess.TermAsync(project, issuer, ct);
            if (term is null || term <= now) { throw TeamDenied(); }
            if (requireAcknowledgment && !await new PrivacyAcknowledgments(project, clock).HasCurrentInTransactionAsync(issuer, notice, ct))
            {
                throw new AdministrationException("privacy.acknowledgment_required", AdministrationError.Forbidden);
            }
            var name = await project.Associations.Select(association => association.Name).SingleAsync(ct);
            var invitation = await IssueInTransactionAsync(project,
                new CreateInvitationRequest(request.Username, request.Role, null, term, null, "developer_team"),
                username, role, notice, now, ct);
            issued.Add(new DeveloperTeamInvitation(invitation.Id, tenantId, invitation.Token, invitation.ExpiresAt, name));
        }
        await transaction.CommitAsync(ct);
        return issued;
    }

    internal async Task<List<DeveloperTeamPending>> ReadDeveloperPendingAsync(KomunidadDbContext scope, DateTimeOffset now,
        CancellationToken ct)
    {
        var pending = await scope.Invitations.AsNoTracking().Where(invite => invite.Purpose == "developer_team" &&
            invite.AcceptedAt == null && invite.RevokedAt == null && invite.ExpiresAt > now && invite.EndsAt > now)
            .OrderBy(invite => invite.ExpiresAt).ThenBy(invite => invite.Sequence).ToListAsync(ct);
        return pending.Select(invite => new DeveloperTeamPending(invite.Id, protector.Unprotect(invite.RecipientCiphertext),
            invite.Role.ToString(), invite.ExpiresAt)).ToList();
    }

    private async Task<InvitationCreated> IssueInTransactionAsync(KomunidadDbContext scope, CreateInvitationRequest request,
        string username, AssociationRole role, PrivacyNotice notice, DateTimeOffset now, CancellationToken cancellationToken,
        Guid? unitId = null)
    {
        var startsAt = request.StartsAt ?? now;
        if (!await DeveloperProjectAdministration.CanGrantDeveloperTermAsync(scope, role, startsAt, request.EndsAt, cancellationToken))
        {
            throw new AdministrationException("developer_handover.term_conflict", AdministrationError.Conflict);
        }
        var expiresAt = request.ExpiresAt ?? now.AddDays(2);
        if (request.ExpiresAt is null && request.EndsAt is { } end && expiresAt > end) { expiresAt = end; }
        var targetId = await FindTargetAsync(scope, username, cancellationToken);
        if (targetId == actor.UserId)
        {
            throw new AdministrationException("membership.self_change_blocked", AdministrationError.Forbidden);
        }
        if (RolePermissions.IsDeveloperStaff(role) && targetId != Guid.Empty && await scope.Memberships.AnyAsync(member =>
            member.UserId == targetId && member.Role == role && !member.IsRevoked && member.EndsAt > now, cancellationToken))
        {
            throw new AdministrationException("invitation.membership_exists", AdministrationError.Conflict);
        }
        var recipientHash = Hash(username);
        var previous = unitId is not null ? [] : await scope.Invitations.Where(x => x.UnitId == null &&
            x.RecipientHash == recipientHash && x.Role == role && x.AcceptedAt == null && x.RevokedAt == null).ToListAsync(cancellationToken);
        foreach (var old in previous) { old.Revoke(now); }
        // Release the partial unique key before inserting the replacement, within this same transaction.
        if (previous.Count > 0) { await scope.SaveChangesAsync(cancellationToken); }
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Invitation invitation;
        try
        {
            invitation = new Invitation(scope.CurrentTenantId!.Value, protector.Protect(request.Username), recipientHash,
                targetId == Guid.Empty ? null : targetId, Hash(token), role, actor.UserId!.Value, now,
                expiresAt, startsAt, request.EndsAt, request.Purpose, notice.Version, notice.Hash, unitId);
        }
        catch (ArgumentException) { throw new AdministrationException("invitation.invalid_dates"); }
        scope.Invitations.Add(invitation);
        await scope.SaveChangesAsync(cancellationToken);
        return new InvitationCreated(invitation.Id, invitation.TenantId, token, expiresAt);
    }

    public async Task<InvitationCreated> BootstrapAsync(Guid tenantId, string name, AssociationType type,
        string recipient, DateTimeOffset termEnd, CancellationToken cancellationToken)
    {
        var username = NormalizeUsername(recipient);
        var notice = notices.GetCurrent();
        Association association;
        try { association = new Association(tenantId, name, type); }
        catch (ArgumentException) { throw new AdministrationException("association.invalid_details"); }

        await using var tenant = new KomunidadDbContext(
            new DbContextOptionsBuilder<KomunidadDbContext>().UseNpgsql(database.Database.GetConnectionString()!).Options,
            new TenantScope(tenantId), new AuditContext(RequestId: Guid.NewGuid()));
        await using var transaction = await tenant.Database.BeginTransactionAsync(cancellationToken);
        // Serialize retries for this ID even before the association exists.
        await tenant.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT pg_advisory_xact_lock(hashtextextended({'b' + tenantId.ToString("D")}, 0))
            """, cancellationToken);
        await AdministrationGuard.LockTenantAsync(tenant, cancellationToken);
        var existing = await tenant.Associations.SingleOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            tenant.Associations.Add(association);
        }
        else
        {
            if (existing.Name != association.Name || existing.Type != type ||
                !await tenant.Invitations.AnyAsync(x => x.IssuedBy == null, cancellationToken) ||
                await BootstrapCompletedAsync(tenant, cancellationToken))
            {
                throw new AdministrationException("association.bootstrap_unavailable", AdministrationError.Conflict);
            }
        }

        var now = clock.GetUtcNow();
        var expiresAt = termEnd < now.AddDays(2) ? termEnd : now.AddDays(2);
        var targetId = await FindTargetAsync(tenant, username, cancellationToken);
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        Invitation invitation;
        try
        {
            invitation = new Invitation(tenantId, protector.Protect(recipient), Hash(username),
                targetId == Guid.Empty ? null : targetId, Hash(token), AssociationRole.AssociationAdmin,
                null, now, expiresAt, now, termEnd, "association_bootstrap", notice.Version, notice.Hash);
        }
        catch (ArgumentException) { throw new AdministrationException("invitation.invalid_dates"); }

        var pending = await tenant.Invitations.Where(x => x.IssuedBy == null && x.AcceptedAt == null && x.RevokedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var old in pending) { old.Revoke(now); }
        if (pending.Count > 0) { await tenant.SaveChangesAsync(cancellationToken); }
        tenant.Invitations.Add(invitation);
        await tenant.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new InvitationCreated(invitation.Id, tenantId, token, invitation.ExpiresAt);
    }

    public async Task<AdministrationPage<InvitationItem>> ListAsync(long after, int limit, CancellationToken cancellationToken)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.RequireAsync(database, actor, clock, cancellationToken);
        var rows = await database.Invitations.AsNoTracking().Where(x => x.Sequence > after)
            .OrderBy(x => x.Sequence).Take(limit + 1).ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var items = rows.Take(limit).Select(x => new InvitationItem(x.Sequence, x.Id, protector.Unprotect(x.RecipientCiphertext),
            x.Role.ToString(), x.Purpose, x.ExpiresAt, x.StartsAt, x.EndsAt,
            x.AcceptedAt is not null ? "accepted" : x.RevokedAt is not null ? "revoked" : x.IsPendingAt(now) ? "pending" : "expired")).ToList();
        return new AdministrationPage<InvitationItem>(items, rows.Count > limit ? items[^1].Sequence : null);
    }

    public async Task RevokeAsync(Guid invitationId, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        var roles = await AdministrationGuard.RequireAsync(database, actor, clock, cancellationToken);
        var invitation = await database.Invitations.SingleOrDefaultAsync(x => x.Id == invitationId, cancellationToken)
            ?? throw new AdministrationException("invitation.not_found", AdministrationError.NotFound);
        var allowed = invitation.Purpose is "developer_team" or "developer_buyer"
            ? await DeveloperTeamAccess.TermAsync(database, actor.UserId!.Value, cancellationToken) > clock.GetUtcNow()
            : roles.Any(x => RolePermissions.CanAssign(x, invitation.Role));
        if (!allowed)
        {
            throw new AdministrationException("membership.role_not_delegable", AdministrationError.Forbidden);
        }
        if (invitation.AcceptedAt is not null) { throw new AdministrationException("invitation.already_accepted", AdministrationError.Conflict); }
        invitation.Revoke(clock.GetUtcNow());
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> AcceptAsync(AcceptInvitationRequest request, CancellationToken cancellationToken)
    {
        if (request.TenantId == Guid.Empty || request.InvitationId == Guid.Empty || request.Token is not { Length: 64 } ||
            !request.Token.All(char.IsAsciiHexDigit)) { throw InvalidInvitation(); }
        var normalizedUsername = NormalizeUsername(request.Username);
        var proposedId = actor.UserId ?? Guid.NewGuid();
        await using var transaction = await identity.Database.BeginTransactionAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<KomunidadDbContext>()
            .UseNpgsql(identity.Database.GetDbConnection()).Options;
        await using var acceptance = new KomunidadDbContext(options, new TenantScope(request.TenantId),
            new AuditContext(proposedId, audit.RequestId));
        await acceptance.Database.UseTransactionAsync(transaction.GetDbTransaction(), cancellationToken);
        await AdministrationGuard.LockTenantAsync(acceptance, cancellationToken);
        var invitation = await acceptance.Invitations.SingleOrDefaultAsync(x => x.Id == request.InvitationId, cancellationToken);
        var now = clock.GetUtcNow();
        if (invitation is null || !invitation.IsPendingAt(now) || invitation.RecipientHash != Hash(normalizedUsername) ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(invitation.TokenHash), Convert.FromHexString(Hash(request.Token))))
        {
            throw InvalidInvitation();
        }
        if (invitation.Purpose == "developer_team")
        {
            if (invitation.IssuedBy is not { } leader || invitation.EndsAt is not { } endsAt ||
                await DeveloperTeamAccess.TermAsync(acceptance, leader, cancellationToken) is not { } term ||
                term <= now || term < endsAt) { throw InvalidInvitation(); }
        }
        else if (invitation.Purpose == "developer_buyer")
        {
            if (invitation.IssuedBy is not { } leader || invitation.UnitId is not { } unitId ||
                await DeveloperTeamAccess.TermAsync(acceptance, leader, cancellationToken) is not { } term || term <= now ||
                !await BuyerUnits(acceptance, now).AnyAsync(unit => unit.Id == unitId, cancellationToken) ||
                await AssignedBuyerUnits(acceptance, now).AnyAsync(grant => grant.UnitId == unitId, cancellationToken))
            {
                throw InvalidInvitation();
            }
        }
        else if (invitation.IssuedBy is { } issuer)
        {
            var issuerRoles = await AdministrationGuard.ActiveRolesAsync(acceptance, issuer, now, cancellationToken);
            if (!issuerRoles.Any(x => RolePermissions.CanAssign(x, invitation.Role))) { throw InvalidInvitation(); }
        }
        else if (await BootstrapCompletedAsync(acceptance, cancellationToken))
        {
            throw InvalidInvitation();
        }
        var notice = notices.GetCurrent();
        if (request.PrivacyNoticeVersion != notice.Version || invitation.NoticeVersion != notice.Version || invitation.NoticeHash != notice.Hash)
        {
            throw new AdministrationException("invitation.privacy_notice_changed", AdministrationError.Conflict);
        }
        if (!await DeveloperProjectAdministration.CanGrantDeveloperTermAsync(acceptance, invitation.Role, invitation.StartsAt, invitation.EndsAt, cancellationToken))
        {
            throw InvalidInvitation();
        }
        var user = await users.FindByNameAsync(request.Username);
        if (user is not null)
        {
            if (actor.UserId != user.Id || (invitation.TargetUserId is { } bound && bound != user.Id))
            {
                throw new AdministrationException("invitation.sign_in_required", AdministrationError.Forbidden);
            }
        }
        else
        {
            if (actor.UserId is not null || invitation.TargetUserId is not null) { throw InvalidInvitation(); }
            if (string.IsNullOrEmpty(request.Password) || request.Password.Length > 1024)
            {
                throw new AdministrationException("invitation.password_invalid");
            }
            user = new ApplicationUser { Id = proposedId, UserName = request.Username };
            var result = await users.CreateAsync(user, request.Password);
            if (!result.Succeeded) { throw new AdministrationException("invitation.account_invalid"); }
        }
        var membership = await acceptance.Memberships.SingleOrDefaultAsync(x => x.UserId == user.Id && x.Role == invitation.Role, cancellationToken);
        if (membership is null)
        {
            acceptance.Memberships.Add(Membership.FromInvitation(request.TenantId, user.Id, invitation.Role, invitation.StartsAt, invitation.EndsAt));
        }
        else
        {
            if (membership.IsRevoked || membership.EndsAt <= now)
            {
                membership.Renew(invitation.StartsAt, invitation.EndsAt, now);
                if (invitation.UnitId is not null)
                {
                    // Apply the membership's audited renewal before creating the replacement unit grant.
                    await acceptance.SaveChangesAsync(cancellationToken);
                }
            }
            else if (invitation.UnitId is null || membership.StartsAt > now)
            {
                throw new AdministrationException("invitation.membership_exists", AdministrationError.Conflict);
            }
        }
        if (invitation.UnitId is { } buyerUnit)
        {
            acceptance.UnitGrants.Add(new UnitGrant(request.TenantId, buyerUnit, user.Id, AssociationRole.Owner, now,
                membership?.EndsAt));
        }
        var acknowledgment = await acceptance.PrivacyAcknowledgments.SingleOrDefaultAsync(
            x => x.UserId == user.Id && x.NoticeVersion == notice.Version, cancellationToken);
        if (acknowledgment is null)
        {
            acceptance.PrivacyAcknowledgments.Add(new PrivacyAcknowledgment(request.TenantId, user.Id, notice.Version, notice.Hash, now));
        }
        else if (acknowledgment.NoticeHash != notice.Hash)
        {
            throw new AdministrationException("invitation.privacy_version_conflict", AdministrationError.Conflict);
        }
        invitation.Accept(user.Id, now);
        await acceptance.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return RolePermissions.RequiresMfa(invitation.Role);
    }

    private string NormalizeUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length is < 3 or > 64 ||
            !username.All(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_' or '.'))
        {
            throw new AdministrationException("invitation.invalid_username");
        }
        return users.NormalizeName(username)!;
    }

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static AdministrationException InvalidInvitation() => new("invitation.invalid");
    private static AdministrationException TeamDenied() => new("tenant.access_denied", AdministrationError.Forbidden);

    private static Task<Guid> FindTargetAsync(KomunidadDbContext context, string normalizedUsername, CancellationToken cancellationToken)
        => context.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM identity."AspNetUsers" WHERE "NormalizedUserName" = {normalizedUsername}
            """).SingleOrDefaultAsync(cancellationToken);

    private static async Task<bool> BootstrapCompletedAsync(KomunidadDbContext context, CancellationToken cancellationToken)
        => await context.Invitations.AnyAsync(x => x.IssuedBy == null && x.AcceptedAt != null, cancellationToken) ||
           await context.Memberships.AnyAsync(x => x.Role == AssociationRole.AssociationAdmin, cancellationToken);
}
