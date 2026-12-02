using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<OfficePaymentItem> PostOfficePaymentAsync(Guid unitId, PostOfficePaymentRequest request, CancellationToken ct,
        bool developerDues = false)
    {
        if (request.RequestId == Guid.Empty) { throw new AdministrationException("payment.request_id_required"); }
        if (request.AmountCentavos is <= 0 or > OfficePayment.MaxCentavos) { throw new AdministrationException("payment.invalid_amount"); }
        if (request.Method is not ("Cash" or "Check")) { throw new AdministrationException("payment.invalid_method"); }
        var invoice = request.InvoiceNumber?.Trim();
        if (invoice is { Length: 0 }) { invoice = null; }
        if (invoice is not null && (invoice.Length > 80 || invoice.Any(char.IsControl)))
        {
            throw new AdministrationException("payment.invalid_invoice");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.OfficePaymentsPost)))
        {
            throw Denied();
        }
        if (developerDues && !await database.DeveloperProjects.AnyAsync(ct))
        {
            throw new AdministrationException("project.not_found", AdministrationError.NotFound);
        }
        var unit = await database.Units.AsNoTracking().SingleOrDefaultAsync(x => x.Id == unitId, ct) ?? throw MissingUnit();
        var existing = await database.OfficePayments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.RequestId, ct);
        if (existing is not null)
        {
            var wasDeveloperDues = await database.DeveloperDuesAllocations.AnyAsync(row => row.PaymentId == existing.Id, ct);
            if (existing.UnitId == unitId && existing.AmountCentavos == request.AmountCentavos &&
                existing.Method == request.Method && existing.InvoiceNumber == invoice && wasDeveloperDues == developerDues)
            {
                return PaymentItem(existing);
            }
            throw new AdministrationException("payment.request_conflict", AdministrationError.Conflict);
        }
        var payment = new OfficePayment(request.RequestId, unit, request.AmountCentavos, request.Method, invoice, user, now);
        database.OfficePayments.Add(payment);
        if (developerDues)
        {
            var today = PlanToday(now);
            var charges = await DeveloperDuesLedger.Charges(database, now, today)
                .Where(row => row.UnitId == unitId && row.OutstandingCentavos > 0)
                .OrderBy(row => row.DueOn).ThenBy(row => row.SpaceId != null).ThenBy(row => row.Id).ToListAsync(ct);
            if (charges.Sum(row => row.OutstandingCentavos) < payment.AmountCentavos)
            {
                throw new AdministrationException("inventory.payment_exceeds_balance", AdministrationError.Conflict);
            }
            var remaining = payment.AmountCentavos;
            foreach (var charge in charges)
            {
                var applied = Math.Min(remaining, (long)charge.OutstandingCentavos);
                database.DeveloperDuesAllocations.Add(new DeveloperDuesAllocation(payment, charge.Id, applied));
                remaining -= applied;
                if (remaining == 0) { break; }
            }
        }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return PaymentItem(payment);
    }

    private static OfficePaymentItem PaymentItem(OfficePayment payment) =>
        new(payment.Id, payment.UnitId, payment.AmountCentavos, payment.Method, payment.InvoiceNumber, payment.ReceivedOn);

    public async Task<OfficePaymentReversalItem> ReverseOfficePaymentAsync(Guid unitId, Guid paymentId,
        ReverseOfficePaymentRequest request, CancellationToken ct, bool developerDues = false)
    {
        var reason = request.Reason?.Trim();
        if (reason is not { Length: > 0 and <= 240 } || reason.Any(char.IsControl))
        {
            throw new AdministrationException("payment.invalid_reversal_reason");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.OfficePaymentsReverse)))
        {
            throw Denied();
        }
        var payment = await database.OfficePayments.AsNoTracking().SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == paymentId, ct)
            ?? throw new AdministrationException("payment.not_found", AdministrationError.NotFound);
        if (await database.DeveloperDuesAllocations.AnyAsync(row => row.PaymentId == paymentId, ct) != developerDues)
        {
            throw new AdministrationException("payment.not_found", AdministrationError.NotFound);
        }
        var existing = await database.OfficePaymentReversals.AsNoTracking().SingleOrDefaultAsync(x => x.PaymentId == paymentId, ct);
        if (existing is not null)
        {
            if (existing.Reason == reason) { return ReversalItem(existing); }
            throw new AdministrationException("payment.already_reversed", AdministrationError.Conflict);
        }
        if (now < payment.PostedAt) { throw new AdministrationException("payment.reversal_before_payment", AdministrationError.Conflict); }
        var reversal = new OfficePaymentReversal(payment, reason, user, now);
        database.OfficePaymentReversals.Add(reversal);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ReversalItem(reversal);
    }

    private static OfficePaymentReversalItem ReversalItem(OfficePaymentReversal reversal) =>
        new(reversal.Id, reversal.PaymentId, reversal.AmountCentavos, reversal.EffectiveOn);
}
