using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class OfficerTurnoverService(KomunidadDbContext database, AdministrationActor actor, TimeProvider clock)
{
    public async Task<AdministrationPage<TurnoverItem>> ListAsync(long after, int limit, CancellationToken cancellationToken)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await RequireAdminAsync(cancellationToken);
        var rows = await database.OfficerTurnovers.AsNoTracking().Where(x => x.Sequence > after)
            .OrderBy(x => x.Sequence).Take(limit + 1).ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var items = rows.Take(limit).Select(x => Describe(x, now)).ToList();
        return new AdministrationPage<TurnoverItem>(items, rows.Count > limit ? items[^1].Sequence : null);
    }

    public async Task<TurnoverPlan> PreviewAsync(TurnoverRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await RequireAdminAsync(cancellationToken);
        var (plan, _) = await PrepareAsync(request, clock.GetUtcNow(), cancellationToken);
        return plan;
    }

    public async Task<TurnoverItem> ScheduleAsync(TurnoverRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        await RequireAdminAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var (plan, existing) = await PrepareAsync(request, now, cancellationToken);
        if (request.ExpectedEffectiveAt != plan.EffectiveAt)
        {
            throw Conflict("turnover.review_required");
        }
        var role = AdministrationGuard.ParseRole(plan.Role);
        var tenantId = database.CurrentTenantId!.Value;
        if (existing is null)
        {
            database.Memberships.Add(Membership.FromTurnover(tenantId, plan.SuccessorUserId, role,
                plan.EffectiveAt, plan.SuccessorEndsAt));
        }
        else
        {
            existing.Renew(plan.EffectiveAt, plan.SuccessorEndsAt, now, officerTurnover: true);
        }
        var turnover = new OfficerTurnover(tenantId, plan.OutgoingUserId, plan.SuccessorUserId, role,
            plan.EffectiveAt, plan.SuccessorEndsAt);
        database.OfficerTurnovers.Add(turnover);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Describe(turnover, now);
    }

    public async Task CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await AdministrationGuard.LockTenantAsync(database, cancellationToken);
        await RequireAdminAsync(cancellationToken);
        var turnover = await database.OfficerTurnovers.SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new AdministrationException("turnover.not_found", AdministrationError.NotFound);
        var now = clock.GetUtcNow();
        if (turnover.CancelledAt is not null) { return; }
        if (turnover.EffectiveAt <= now) { throw Conflict("turnover.already_effective"); }
        var membership = await database.Memberships.SingleOrDefaultAsync(x => x.UserId == turnover.SuccessorUserId &&
            x.Role == turnover.Role, cancellationToken);
        if (membership is null || membership.IsRevoked || membership.StartsAt != turnover.EffectiveAt ||
            membership.EndsAt != turnover.SuccessorEndsAt || membership.ChangeReason != "officer_turnover")
        {
            throw Conflict("turnover.membership_changed");
        }
        membership.Revoke("officer_turnover");
        turnover.Cancel(now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<(TurnoverPlan Plan, Membership? Existing)> PrepareAsync(TurnoverRequest request,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var role = AdministrationGuard.ParseRole(request.Role);
        if (!RolePermissions.RequiresMfa(role) || !RolePermissions.CanAssign(AssociationRole.AssociationAdmin, role) ||
            request.OutgoingUserId == request.SuccessorUserId || request.SuccessorUserId == actor.UserId ||
            request.OutgoingUserId == Guid.Empty || request.SuccessorUserId == Guid.Empty)
        {
            throw new AdministrationException("turnover.invalid_participants");
        }

        var outgoing = await database.Memberships.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == request.OutgoingUserId &&
            x.Role == role && !x.IsRevoked && x.StartsAt <= now && x.EndsAt > now, cancellationToken);
        if (outgoing?.EndsAt is not { } effectiveAt) { throw Conflict("turnover.outgoing_term_unavailable"); }
        if (request.SuccessorEndsAt <= effectiveAt || request.SuccessorEndsAt == DateTimeOffset.MaxValue)
        {
            throw new AdministrationException("turnover.invalid_term_end");
        }
        if (!await DeveloperProjectAdministration.CanGrantDeveloperTermAsync(database, role, effectiveAt, request.SuccessorEndsAt, cancellationToken))
        {
            throw Conflict("developer_handover.term_conflict");
        }
        if (await database.OfficerTurnovers.AnyAsync(x => x.OutgoingUserId == request.OutgoingUserId && x.Role == role &&
                x.EffectiveAt == effectiveAt && x.CancelledAt == null, cancellationToken))
        {
            throw Conflict("turnover.already_scheduled");
        }
        var roles = await AdministrationGuard.ActiveRolesAsync(database, request.SuccessorUserId, now, cancellationToken);
        if (roles.Count == 0) { throw Conflict("turnover.successor_not_member"); }
        var mfaEnrolled = await database.Database.SqlQuery<bool>($"""
            SELECT "TwoFactorEnabled" AS "Value" FROM identity."AspNetUsers" WHERE "Id" = {request.SuccessorUserId}
            """).SingleOrDefaultAsync(cancellationToken);
        if (!mfaEnrolled) { throw Conflict("turnover.successor_mfa_required"); }

        var existing = await database.Memberships.SingleOrDefaultAsync(x => x.UserId == request.SuccessorUserId &&
            x.Role == role, cancellationToken);
        if (existing is { IsRevoked: false } && (existing.EndsAt is null || existing.EndsAt > now))
        {
            throw Conflict("turnover.successor_term_exists");
        }
        return (new TurnoverPlan(request.OutgoingUserId, request.SuccessorUserId, role.ToString(),
            effectiveAt, request.SuccessorEndsAt.ToUniversalTime()), existing);
    }

    private async Task RequireAdminAsync(CancellationToken cancellationToken)
    {
        var roles = await AdministrationGuard.RequireAsync(database, actor, clock, cancellationToken);
        if (!roles.Contains(AssociationRole.AssociationAdmin))
        {
            throw new AdministrationException("turnover.access_denied", AdministrationError.Forbidden);
        }
    }

    private static TurnoverItem Describe(OfficerTurnover turnover, DateTimeOffset now) => new(turnover.Id, turnover.Sequence,
        new TurnoverPlan(turnover.OutgoingUserId, turnover.SuccessorUserId, turnover.Role.ToString(),
            turnover.EffectiveAt, turnover.SuccessorEndsAt),
        turnover.CancelledAt is not null ? "cancelled" : now < turnover.EffectiveAt ? "scheduled" :
        now >= turnover.SuccessorEndsAt ? "ended" : "effective", turnover.CancelledAt);

    private static AdministrationException Conflict(string code) => new(code, AdministrationError.Conflict);
}
