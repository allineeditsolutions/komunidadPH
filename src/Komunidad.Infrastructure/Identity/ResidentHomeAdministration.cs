using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<AdministrationPage<UnitItem>> ListResidentHomeUnitsAsync(long after, CancellationToken ct)
    {
        const int limit = 50;
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var access = await ResolveStatementAccessAsync(clock.GetUtcNow(), ct, residentOnly: true);
        return await ReadStatementUnitsPageAsync(access, after, limit, search: null, ct);
    }

    public async Task<ResidentHomeBalance> ReadResidentHomeAsync(Guid unitId, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var today = PlanToday(now);
        var access = await ResolveStatementAccessAsync(now, ct, residentOnly: true);
        var statement = await ReadStatementCoreAsync(unitId, today, 0, 0, now, now, ct, access);
        var user = actor.UserId!.Value;
        var since = statement.LeaseStartsOn ?? DateOnly.MinValue;
        var until = statement.LeaseEndsOn ?? DateOnly.MaxValue;
        var dues = from charge in database.DuesChargeEntries.AsNoTracking()
                   join run in database.BillingRuns.AsNoTracking()
                       on new { charge.TenantId, Id = charge.BillingRunId } equals new { run.TenantId, run.Id }
                   where charge.UnitId == unitId && !charge.DeveloperLiable && run.DueOn >= since && run.DueOn < until && run.PostedAt <= now
                   select charge.Id;
        var penalties = PostedPenaltyAmounts(now, today).Where(row => row.UnitId == unitId &&
            row.OriginalDueOn >= since && row.AssessedOn >= since).Select(row => row.Id);
        var disputes = await database.ChargeDisputes.AsNoTracking().CountAsync(row => row.UnitId == unitId &&
            row.FiledBy == user && row.FiledAt <= now && row.Waived == null &&
            (dues.Contains(row.ChargeId) || penalties.Contains(row.ChargeId)), ct);
        return new ResidentHomeBalance(today, statement.BalanceCentavos, statement.DuesCentavos + statement.ReversalCentavos,
            statement.PenaltyCentavos + statement.PenaltyCreditCentavos, statement.CanSubmitBankDeposit, disputes, statement.LeaseStartsOn);
    }
}
