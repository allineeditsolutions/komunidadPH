using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class InvitationService
{
    public async Task<DeveloperBuyerDirectory> ReadBuyerUnitsAsync(long after, string? search, CancellationToken ct)
    {
        const int limit = 50;
        AdministrationGuard.ValidateCursor(after, limit);
        search = search?.Trim().ToLowerInvariant();
        if (search is { Length: > 80 } || search?.Any(char.IsControl) == true)
        {
            throw new AdministrationException("developer_buyer.invalid_search");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireBuyerIssuerAsync(now, ct);
        var owners = AssignedBuyerUnits(database, now);
        var rows = await BuyerUnits(database, now).Where(unit => unit.Sequence > after &&
                (string.IsNullOrEmpty(search) || unit.Code.ToLower().Contains(search)))
            .OrderBy(unit => unit.Sequence).Select(unit => new
            {
                unit.Id, unit.Code, unit.Sequence, HasOwner = owners.Any(grant => grant.UnitId == unit.Id)
            }).Take(limit + 1).ToListAsync(ct);
        var ids = rows.Take(limit).Select(row => (Guid?)row.Id).ToArray();
        var pending = await database.Invitations.AsNoTracking().Where(invite => invite.UnitId != null && ids.Contains(invite.UnitId) &&
                invite.AcceptedAt == null && invite.RevokedAt == null && invite.ExpiresAt > now)
            .ToDictionaryAsync(invite => invite.UnitId!.Value, ct);
        return new DeveloperBuyerDirectory(rows.Take(limit).Select(row => new DeveloperBuyerUnit(row.Id, row.Code,
            row.HasOwner, pending.TryGetValue(row.Id, out var invitation) ? new DeveloperBuyerPending(invitation.Id,
                protector.Unprotect(invitation.RecipientCiphertext), invitation.ExpiresAt) : null)).ToList(),
            rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task<DeveloperBuyerInvitation> InviteBuyerAsync(DeveloperBuyerRequest request, CancellationToken ct)
    {
        var username = NormalizeUsername(request.Username);
        var notice = notices.GetCurrent();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var term = await RequireBuyerIssuerAsync(now, ct);
        var code = await BuyerUnits(database, now).Where(unit => unit.Id == request.UnitId)
            .Select(unit => unit.Code).SingleOrDefaultAsync(ct);
        if (code is null) { throw new AdministrationException("developer_buyer.sold_unit_required"); }
        if (await AssignedBuyerUnits(database, now).AnyAsync(grant => grant.UnitId == request.UnitId, ct))
        {
            throw new AdministrationException("developer_buyer.owner_exists", AdministrationError.Conflict);
        }
        var previous = await database.Invitations.SingleOrDefaultAsync(invite =>
            invite.UnitId == request.UnitId && invite.AcceptedAt == null && invite.RevokedAt == null, ct);
        if (previous is not null)
        {
            if (previous.IsPendingAt(now)) { throw new AdministrationException("developer_buyer.invitation_exists", AdministrationError.Conflict); }
            previous.Revoke(now);
            await database.SaveChangesAsync(ct);
        }
        var projectName = await database.Associations.Select(project => project.Name).SingleAsync(ct);
        var invitation = await IssueInTransactionAsync(database,
            new CreateInvitationRequest(request.Username, nameof(AssociationRole.Owner), null, null,
                term < now.AddDays(2) ? term : now.AddDays(2), "developer_buyer"),
            username, AssociationRole.Owner, notice, now, ct, request.UnitId);
        await transaction.CommitAsync(ct);
        return new DeveloperBuyerInvitation(invitation, projectName, code);
    }

    private async Task<DateTimeOffset> RequireBuyerIssuerAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } issuer ||
            await DeveloperTeamAccess.TermAsync(database, issuer, ct) is not { } term || term <= now)
        {
            throw TeamDenied();
        }
        return term;
    }

    private static IQueryable<Unit> BuyerUnits(KomunidadDbContext scope, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        return scope.Units.AsNoTracking().Where(unit => scope.DeveloperInventoryUnits.Any(row => row.UnitId == unit.Id && row.SoldOn <= today));
    }

    private static IQueryable<UnitGrant> AssignedBuyerUnits(KomunidadDbContext scope, DateTimeOffset now) =>
        scope.UnitGrants.AsNoTracking().Where(grant => grant.Role == AssociationRole.Owner && grant.RevokedAt == null &&
            (grant.EndsAt == null || grant.EndsAt > now));
}
