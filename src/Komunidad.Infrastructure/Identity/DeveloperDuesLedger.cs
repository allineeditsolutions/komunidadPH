using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

internal static class DeveloperDuesLedger
{
    internal static IQueryable<DeveloperCharge> Charges(KomunidadDbContext database, DateTimeOffset now, DateOnly today) =>
        from charge in database.DuesChargeEntries.AsNoTracking()
        join run in database.BillingRuns.AsNoTracking()
            on new { charge.TenantId, Id = charge.BillingRunId } equals new { run.TenantId, run.Id }
        where charge.DeveloperLiable && run.PostedAt <= now
        let netCharge = charge.AmountCentavos + (database.DuesReversals.Where(reversal => reversal.ChargeId == charge.Id &&
            reversal.PostedAt <= now && reversal.EffectiveOn <= today).Sum(reversal => (long?)reversal.AmountCentavos) ?? 0)
        let allocated = (from allocation in database.DeveloperDuesAllocations
                         join payment in database.OfficePayments on new { allocation.TenantId, Id = allocation.PaymentId }
                             equals new { payment.TenantId, payment.Id }
                         where allocation.ChargeId == charge.Id && payment.PostedAt <= now && payment.ReceivedOn <= today &&
                             !database.OfficePaymentReversals.Any(reversal => reversal.PaymentId == payment.Id &&
                                 reversal.PostedAt <= now && reversal.EffectiveOn <= today)
                         select (decimal?)allocation.AmountCentavos).Sum() ?? 0
        select new DeveloperCharge
        {
            Id = charge.Id, UnitId = charge.UnitId, SpaceId = charge.SpaceId, DueOn = run.DueOn,
            AmountCentavos = netCharge, OutstandingCentavos = Math.Max(0, netCharge - allocated)
        };

    internal static IQueryable<DeveloperInventoryUnit> Unsold(KomunidadDbContext database, DateOnly on)
        => database.DeveloperInventoryUnits.AsNoTracking().Where(row => row.StartsOn <= on && (row.SoldOn == null || row.SoldOn > on));

    internal static async Task<bool> IsSettledAsync(KomunidadDbContext database, DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        var inventory = database.DeveloperInventoryUnits.Where(row => row.StartsOn <= today);
        if (!await inventory.AnyAsync(ct) ||
            await database.Units.AnyAsync(unit => !inventory.Any(row => row.UnitId == unit.Id), ct)) { return false; }
        var charges = Charges(database, now, today);
        return !await charges.AnyAsync(row => row.OutstandingCentavos > 0, ct) &&
            !await Unsold(database, today).AnyAsync(unit => !charges.Any(row => row.UnitId == unit.UnitId), ct);
    }

    internal static long Amount(decimal value) => value <= BillingRun.MaxTotalCentavos ? (long)value :
        throw new Application.Identity.AdministrationException("inventory.total_out_of_range");

    internal sealed class DeveloperCharge
    {
        public Guid Id { get; init; }
        public Guid UnitId { get; init; }
        public Guid? SpaceId { get; init; }
        public DateOnly DueOn { get; init; }
        public long AmountCentavos { get; init; }
        public decimal OutstandingCentavos { get; init; }
    }
}
