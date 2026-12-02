using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<DuesReversalItem> ReverseDuesChargeAsync(Guid unitId, Guid chargeId, ReverseDuesChargeRequest request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (reason is not { Length: > 0 and <= 240 } || reason.Any(char.IsControl))
        {
            throw new AdministrationException("statement.invalid_reversal_reason");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, clock.GetUtcNow(), ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.DuesChargesReverse)))
        {
            throw Denied();
        }
        if (await database.ChargeDisputes.AnyAsync(x => x.UnitId == unitId && x.ChargeId == chargeId && x.Waived == null, ct))
        {
            throw new AdministrationException("dispute.review_required", AdministrationError.Conflict);
        }
        var charge = await database.DuesChargeEntries.AsNoTracking().SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == chargeId, ct);
        if (charge is null)
        {
            var penalty = await database.PenaltyEntries.AsNoTracking().SingleOrDefaultAsync(x => x.UnitId == unitId && x.Id == chargeId, ct)
                ?? throw new AdministrationException("statement.charge_not_found", AdministrationError.NotFound);
            var credit = await database.PenaltyCredits.AsNoTracking().SingleOrDefaultAsync(x => x.PenaltyEntryId == chargeId, ct);
            if (credit is not null)
            {
                if (credit.IsWaiver || credit.Reason != reason) { throw new AdministrationException("statement.already_reversed", AdministrationError.Conflict); }
                return new DuesReversalItem(credit.Id, chargeId, credit.AmountCentavos, credit.EffectiveOn, credit.Reason);
            }
            credit = await AddPenaltyCreditAsync(penalty, reason, user, clock.GetUtcNow(), false, ct);
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new DuesReversalItem(credit.Id, chargeId, credit.AmountCentavos, credit.EffectiveOn, credit.Reason);
        }
        var existing = await database.DuesReversals.AsNoTracking().SingleOrDefaultAsync(x => x.ChargeId == charge.Id, ct);
        if (existing is not null)
        {
            if (existing.Reason == reason) { return ReversalItem(existing); }
            throw new AdministrationException("statement.already_reversed", AdministrationError.Conflict);
        }
        if (charge.DeveloperLiable && await database.DeveloperDuesAllocations.AnyAsync(row => row.ChargeId == chargeId &&
            !database.OfficePaymentReversals.Any(reversed => reversed.PaymentId == row.PaymentId), ct))
        {
            throw new AdministrationException("inventory.reverse_payment_first", AdministrationError.Conflict);
        }
        var reversal = await AddDuesReversalAsync(charge, reason, user, clock.GetUtcNow(), ct);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ReversalItem(reversal);
    }

    private async Task<PenaltyCredit> AddPenaltyCreditAsync(PenaltyEntry entry, string reason, Guid user, DateTimeOffset now,
        bool waiver, CancellationToken ct)
    {
        var run = await database.PenaltyRuns.AsNoTracking().SingleAsync(x => x.Id == entry.RunId, ct);
        if (now < run.PostedAt) { throw new AdministrationException("statement.charge_not_found", AdministrationError.NotFound); }
        var credit = new PenaltyCredit(entry, user, now, PlanToday(now), reason, waiver);
        database.PenaltyCredits.Add(credit);
        return credit;
    }

    private async Task<DuesReversal> AddDuesReversalAsync(DuesChargeEntry charge, string reason, Guid user, DateTimeOffset now, CancellationToken ct)
    {
        var dueOn = await database.BillingRuns.Where(x => x.Id == charge.BillingRunId).Select(x => x.DueOn).SingleAsync(ct);
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var reversal = new DuesReversal(charge, dueOn > today ? dueOn : today, reason, user, now);
        database.DuesReversals.Add(reversal);
        return reversal;
    }

    private static DuesReversalItem ReversalItem(DuesReversal reversal)
        => new(reversal.Id, reversal.ChargeId, reversal.AmountCentavos, reversal.EffectiveOn, reversal.Reason);

    public async Task<AdministrationPage<UnitItem>> ListStatementUnitsAsync(long after, int limit, string? search, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        search = search?.Trim().ToUpperInvariant();
        if (search?.Length > 64) { throw new AdministrationException("statement.invalid_search"); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var access = await ResolveStatementAccessAsync(clock.GetUtcNow(), ct);
        return await ReadStatementUnitsPageAsync(access, after, limit, search, ct);
    }

    private async Task<AdministrationPage<UnitItem>> ReadStatementUnitsPageAsync(StatementAccess access, long after,
        int limit, string? search, CancellationToken ct)
    {
        var rows = await database.Units.AsNoTracking().Where(unit => unit.Sequence > after &&
                (search == null || unit.Code.Contains(search)) && (access.FullUnits.Any(full => full.Id == unit.Id) ||
                    access.TenantTerms.Any(term => term.UnitId == unit.Id)))
            .OrderBy(x => x.Sequence).Take(limit + 1).Select(x => new UnitItem(x.Id, x.Sequence, x.Code)).ToListAsync(ct);
        return new AdministrationPage<UnitItem>(rows.Take(limit).ToList(), rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task<UnitStatement> ReadStatementAsync(Guid unitId, DateOnly? asOf, int after, int limit, DateTimeOffset? through, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(after, limit);
        var now = clock.GetUtcNow();
        var date = asOf ?? DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        if (date == DateOnly.MinValue || date == DateOnly.MaxValue || through > now ||
            (after > 0 && (through is null || asOf is null)) || after > int.MaxValue - limit)
        {
            throw new AdministrationException("statement.invalid_date_or_cursor");
        }
        var cutOff = (through ?? now).ToUniversalTime();
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        return await ReadStatementCoreAsync(unitId, date, after, limit, now, cutOff, ct);
    }

    private async Task<UnitStatement> ReadStatementCoreAsync(Guid unitId, DateOnly date, int after, int limit,
        DateTimeOffset now, DateTimeOffset cutOff, CancellationToken ct, StatementAccess? access = null)
    {
        access ??= await ResolveStatementAccessAsync(now, ct);
        var (unit, lease) = await ResolveStatementUnitAsync(access, unitId, ct);
        return await ReadStatementLedgerAsync(unit, lease, access, date, after, limit, now, cutOff, ct);
    }

    private async Task<(Unit Unit, UnitOccupancy? Lease)> ResolveStatementUnitAsync(StatementAccess access, Guid unitId, CancellationToken ct)
    {
        var unit = await access.FullUnits.SingleOrDefaultAsync(x => x.Id == unitId, ct);
        if (unit is not null) { return (unit, null); }
        var lease = await access.TenantTerms.SingleOrDefaultAsync(x => x.UnitId == unitId, ct) ?? throw MissingUnit();
        return (await database.Units.AsNoTracking().SingleAsync(x => x.Id == unitId, ct), lease);
    }

    private async Task<UnitStatement> ReadStatementLedgerAsync(Unit unit, UnitOccupancy? lease, StatementAccess access,
        DateOnly date, int after, int limit, DateTimeOffset now, DateTimeOffset cutOff, CancellationToken ct)
    {
        if (lease is not null && (date < lease.StartsOn || date >= lease.EndsOn))
        {
            throw new AdministrationException("statement.outside_lease");
        }
        var unitId = unit.Id;
        var fromDate = lease?.StartsOn ?? DateOnly.MinValue;
        var user = actor.UserId!.Value;
        var filingScope = await ResolveResidentBillingScopeAsync(unitId, user, now, ct);
        var canSubmitDeposit = filingScope.Owner || filingScope.Lease is not null;
        var opening = lease is not null ? null : await database.UnitOpeningEntries.AsNoTracking()
            .Where(x => x.UnitId == unitId && x.AsOf <= date && x.PostedAt <= cutOff)
            .Select(x => new StatementOpening(x.AsOf, x.AmountCentavos)).SingleOrDefaultAsync(ct);
        var charges = from charge in database.DuesChargeEntries.AsNoTracking()
                      join run in database.BillingRuns.AsNoTracking()
                          on new { charge.TenantId, Id = charge.BillingRunId } equals new { run.TenantId, run.Id }
                      where charge.UnitId == unitId && !charge.DeveloperLiable && run.DueOn >= fromDate && run.DueOn <= date && run.PostedAt <= cutOff
                      select new { charge.Id, Period = (DateOnly?)run.Period, DueOn = (DateOnly?)run.DueOn, EntryOn = run.DueOn,
                          charge.SpaceId, charge.AmountCentavos, OriginalChargeId = (Guid?)null, PaymentMethod = (string?)null,
                          InvoiceNumber = (string?)null, OriginalPaymentId = (Guid?)null, IsPenalty = false };
        var reversals = from reversal in database.DuesReversals.AsNoTracking()
                        join charge in database.DuesChargeEntries.AsNoTracking()
                            on new { reversal.TenantId, Id = reversal.ChargeId } equals new { charge.TenantId, charge.Id }
                        join run in database.BillingRuns.AsNoTracking()
                            on new { charge.TenantId, Id = charge.BillingRunId } equals new { run.TenantId, run.Id }
                        where reversal.UnitId == unitId && !charge.DeveloperLiable && run.DueOn >= fromDate &&
                            reversal.EffectiveOn <= date && reversal.PostedAt <= cutOff
                        select new { reversal.Id, Period = (DateOnly?)run.Period, DueOn = (DateOnly?)run.DueOn, EntryOn = reversal.EffectiveOn,
                            charge.SpaceId, reversal.AmountCentavos, OriginalChargeId = (Guid?)reversal.ChargeId, PaymentMethod = (string?)null,
                            InvoiceNumber = (string?)null, OriginalPaymentId = (Guid?)null, IsPenalty = false };
        var payments = database.OfficePayments.AsNoTracking()
            .Where(payment => payment.UnitId == unitId && payment.ReceivedOn >= fromDate && payment.ReceivedOn <= date && payment.PostedAt <= cutOff &&
                !database.DeveloperDuesAllocations.Any(row => row.PaymentId == payment.Id))
            .Select(payment => new { payment.Id, Period = (DateOnly?)null, DueOn = (DateOnly?)null, EntryOn = payment.ReceivedOn,
                SpaceId = (Guid?)null, AmountCentavos = -payment.AmountCentavos, OriginalChargeId = (Guid?)null,
                PaymentMethod = (string?)payment.Method, InvoiceNumber = access.CanPostPayments ? payment.InvoiceNumber : null,
                OriginalPaymentId = (Guid?)null, IsPenalty = false });
        var paymentReversals = from reversal in database.OfficePaymentReversals.AsNoTracking()
                               join payment in database.OfficePayments.AsNoTracking()
                                   on new { reversal.TenantId, Id = reversal.PaymentId } equals new { payment.TenantId, payment.Id }
                               where reversal.UnitId == unitId && payment.ReceivedOn >= fromDate &&
                                   reversal.EffectiveOn <= date && reversal.PostedAt <= cutOff &&
                                   !database.DeveloperDuesAllocations.Any(row => row.PaymentId == payment.Id)
                               select new { reversal.Id, Period = (DateOnly?)null, DueOn = (DateOnly?)null, EntryOn = reversal.EffectiveOn,
                                   SpaceId = (Guid?)null, reversal.AmountCentavos, OriginalChargeId = (Guid?)null,
                                   PaymentMethod = (string?)payment.Method, InvoiceNumber = (string?)null, OriginalPaymentId = (Guid?)payment.Id, IsPenalty = false };
        var deposits = from decision in database.BankDepositDecisions.AsNoTracking()
                       join deposit in database.BankDeposits.AsNoTracking()
                           on new { decision.TenantId, Id = decision.DepositId } equals new { deposit.TenantId, deposit.Id }
                       where deposit.UnitId == unitId && decision.Approved && decision.DecidedOn >= fromDate &&
                           decision.DecidedOn <= date && decision.DecidedAt <= cutOff
                       select new { deposit.Id, Period = (DateOnly?)null, DueOn = (DateOnly?)null, EntryOn = decision.DecidedOn,
                           SpaceId = (Guid?)null, AmountCentavos = -deposit.AmountCentavos, OriginalChargeId = (Guid?)null,
                           PaymentMethod = (string?)"Bank deposit", InvoiceNumber = (string?)null, OriginalPaymentId = (Guid?)null, IsPenalty = false };
        var depositCorrections = from correction in database.BankDepositCorrections.AsNoTracking()
                                 join deposit in database.BankDeposits.AsNoTracking()
                                     on new { correction.TenantId, Id = correction.DepositId } equals new { deposit.TenantId, deposit.Id }
                                 join decision in database.BankDepositDecisions.AsNoTracking()
                                     on new { correction.TenantId, correction.DepositId } equals new { decision.TenantId, decision.DepositId }
                                 where deposit.UnitId == unitId && decision.DecidedOn >= fromDate &&
                                     correction.CorrectedOn <= date && correction.CorrectedAt <= cutOff
                                 select new { correction.Id, Period = (DateOnly?)null, DueOn = (DateOnly?)null, EntryOn = correction.CorrectedOn,
                                     SpaceId = (Guid?)null, deposit.AmountCentavos, OriginalChargeId = (Guid?)null,
                                     PaymentMethod = (string?)"Bank deposit", InvoiceNumber = (string?)null, OriginalPaymentId = (Guid?)deposit.Id, IsPenalty = false };
        var penalties = PostedPenaltyAmounts(cutOff, date).Where(x => x.UnitId == unitId &&
            x.OriginalDueOn >= fromDate && x.AssessedOn >= fromDate)
            .Select(x => new { x.Id, Period = (DateOnly?)x.Period, DueOn = (DateOnly?)x.OriginalDueOn, EntryOn = x.AssessedOn,
                x.SpaceId, x.AmountCentavos, OriginalChargeId = (Guid?)null, PaymentMethod = (string?)null,
                InvoiceNumber = (string?)null, OriginalPaymentId = (Guid?)null, IsPenalty = true });
        var penaltyCredits = PostedPenaltyCredits(cutOff, date).Where(x => x.UnitId == unitId &&
            x.OriginalDueOn >= fromDate && x.AssessedOn >= fromDate)
            .Select(x => new { x.Id, Period = (DateOnly?)x.Period, DueOn = (DateOnly?)x.OriginalDueOn, EntryOn = x.EffectiveOn,
                x.SpaceId, x.AmountCentavos, OriginalChargeId = (Guid?)x.PenaltyEntryId, PaymentMethod = (string?)null,
                InvoiceNumber = (string?)null, OriginalPaymentId = (Guid?)null, IsPenalty = true });
        var dues = await charges.SumAsync(x => (decimal)x.AmountCentavos, ct);
        var reversalsTotal = await reversals.SumAsync(x => (decimal)x.AmountCentavos, ct);
        var credits = payments.Concat(deposits);
        var paymentTotal = await credits.SumAsync(x => (decimal)x.AmountCentavos, ct);
        var openingAmount = opening?.AmountCentavos ?? 0;
        var paymentOffsets = paymentReversals.Concat(depositCorrections);
        var paymentReversalTotal = await paymentOffsets.SumAsync(x => (decimal)x.AmountCentavos, ct);
        var penaltyTotal = await penalties.SumAsync(x => (decimal)x.AmountCentavos, ct);
        var penaltyCreditTotal = await penaltyCredits.SumAsync(x => (decimal)x.AmountCentavos, ct);
        var balance = dues + reversalsTotal + paymentTotal + paymentReversalTotal + openingAmount + penaltyTotal + penaltyCreditTotal;
        if (dues + penaltyTotal + Math.Max(0, openingAmount) > BillingRun.MaxTotalCentavos ||
            paymentTotal + Math.Min(0, openingAmount) < -BillingRun.MaxTotalCentavos)
        {
            throw new AdministrationException("statement.total_out_of_range");
        }
        var summary = new UnitStatement(unit.Id, unit.Code, date, cutOff, opening, (long)dues, (long)reversalsTotal, (long)paymentTotal,
            (long)paymentReversalTotal, (long)balance, access.CanPostPayments, canSubmitDeposit,
            new AdministrationPage<StatementCharge>([], null), filingScope.Owner, lease?.StartsOn, lease?.EndsOn,
            (long)penaltyTotal, (long)penaltyCreditTotal);
        if (limit == 0) { return summary; }
        var entries = charges.Concat(reversals).Concat(penalties).Concat(penaltyCredits).Concat(credits).Concat(paymentOffsets).OrderBy(x => x.EntryOn)
            .ThenBy(x => x.PaymentMethod != null).ThenBy(x => x.IsPenalty).ThenBy(x => x.OriginalChargeId != null)
            .ThenBy(x => x.OriginalPaymentId != null).ThenBy(x => x.SpaceId != null)
            .ThenBy(x => x.PaymentMethod == "Bank deposit").ThenBy(x => x.Id);
        var priorCharges = after == 0 ? 0m : await entries.Take(after).SumAsync(x => (decimal)x.AmountCentavos, ct);
        var page = await entries.Skip(after).Take(limit + 1).ToListAsync(ct);
        var spaceIds = page.Take(limit).Where(x => x.SpaceId.HasValue).Select(x => x.SpaceId!.Value).ToArray();
        var codes = await database.BillableSpaces.AsNoTracking().Where(x => x.UnitId == unitId && spaceIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var reversed = new HashSet<Guid>();
        var disputeCharges = page.Take(limit).Where(x => x.OriginalChargeId == null && x.PaymentMethod == null)
            .Select(x => x.Id).ToArray();
        if (access.CanReverseDues || canSubmitDeposit)
        {
            reversed = (await database.DuesReversals.AsNoTracking().Where(x => x.UnitId == unitId && disputeCharges.Contains(x.ChargeId))
                .Select(x => x.ChargeId).ToListAsync(ct)).ToHashSet();
            reversed.UnionWith(await database.PenaltyCredits.AsNoTracking().Where(x => x.UnitId == unitId &&
                disputeCharges.Contains(x.PenaltyEntryId)).Select(x => x.PenaltyEntryId).ToListAsync(ct));
        }
        var reversalCharges = page.Take(limit).Where(x => x.OriginalChargeId.HasValue).Select(x => x.OriginalChargeId!.Value).ToArray();
        var disputes = await database.ChargeDisputes.AsNoTracking().Where(x =>
            (disputeCharges.Contains(x.ChargeId) && (x.FiledBy == user || access.CanReverseDues && x.Waived == null)) ||
            (reversalCharges.Contains(x.ChargeId) && x.Waived == true))
            .Select(x => new { x.ChargeId, Mine = x.FiledBy == user, x.Waived, DecisionReason = x.FiledBy == user ? x.DecisionReason : null })
            .ToDictionaryAsync(x => x.ChargeId, ct);
        var paymentIds = page.Take(limit).Where(x => (x.PaymentMethod is "Cash" or "Check") && x.OriginalPaymentId == null)
            .Select(x => x.Id).ToArray();
        var reversedPayments = await database.OfficePaymentReversals.AsNoTracking()
            .Where(x => x.UnitId == unitId && paymentIds.Contains(x.PaymentId))
            .Select(x => new { x.PaymentId, Visible = x.EffectiveOn <= date && x.PostedAt <= cutOff })
            .ToDictionaryAsync(x => x.PaymentId, x => x.Visible, ct);
        var depositIds = page.Take(limit).Where(x => x.PaymentMethod == "Bank deposit" && x.OriginalPaymentId == null).Select(x => x.Id).ToArray();
        var correctedDeposits = await database.BankDepositCorrections.AsNoTracking()
            .Where(x => depositIds.Contains(x.DepositId) && x.CorrectedOn <= date && x.CorrectedAt <= cutOff)
            .Select(x => x.DepositId).ToHashSetAsync(ct);
        var running = (long)priorCharges;
        var items = page.Take(limit).Select(row =>
        {
            running += row.AmountCentavos;
            var eligibleOpening = opening is not null && opening.AsOf <= row.EntryOn ? opening.AmountCentavos : 0;
            var dispute = row.PaymentMethod is null && row.OriginalChargeId is null ? disputes.GetValueOrDefault(row.Id) : null;
            var canReverseEntry = row.PaymentMethod is null
                ? access.CanReverseDues && row.OriginalChargeId == null && !reversed.Contains(row.Id) &&
                    (dispute is null || dispute.Waived is not null)
                : access.CanReversePayments && (row.PaymentMethod is "Cash" or "Check") &&
                    row.OriginalPaymentId == null && !reversedPayments.ContainsKey(row.Id);
            var canDispute = row.PaymentMethod is null && row.OriginalChargeId is null && row.AmountCentavos > 0 &&
                row.DueOn is { } dueOn && filingScope.Covers(dueOn) && (!row.IsPenalty || filingScope.Covers(row.EntryOn)) &&
                dispute is null && !reversed.Contains(row.Id);
            return new StatementCharge(row.Id, row.Period, row.DueOn, row.EntryOn,
                row.SpaceId is { } id ? codes[id] : null, row.AmountCentavos, running + eligibleOpening,
                row.OriginalChargeId, canReverseEntry, row.PaymentMethod, row.InvoiceNumber, row.OriginalPaymentId,
                row.OriginalPaymentId == null &&
                    (row.PaymentMethod == "Bank deposit" ? correctedDeposits.Contains(row.Id) :
                        row.PaymentMethod != null && reversedPayments.GetValueOrDefault(row.Id)), canDispute,
                dispute?.Mine == true ? DisputeStatus(dispute.Waived) : null, dispute?.DecisionReason,
                row.OriginalChargeId is { } original && disputes.GetValueOrDefault(original)?.Waived == true, row.IsPenalty);
        }).ToList();
        return summary with { Charges = new AdministrationPage<StatementCharge>(items, page.Count > limit ? after + limit : null) };
    }

    private async Task<StatementAccess> ResolveStatementAccessAsync(DateTimeOffset now, CancellationToken ct, bool residentOnly = false)
    {
        var user = actor.UserId ?? throw Denied();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) { throw Denied(); }
        if (residentOnly && !roles.Any(role => RolePermissions.Grants(role, RolePermissions.PrivacyRequestsSelf))) { throw Denied(); }
        var units = database.Units.AsNoTracking();
        var noTerms = database.UnitOccupancies.Where(_ => false);
        if (!residentOnly && (roles.Contains(AssociationRole.Treasurer) ||
            roles.Any(role => RolePermissions.Grants(role, RolePermissions.TenantManage))))
        {
            return new StatementAccess(units, noTerms, roles.Any(role => RolePermissions.Grants(role, RolePermissions.DuesChargesReverse)),
                roles.Any(role => RolePermissions.Grants(role, RolePermissions.OfficePaymentsPost)),
                roles.Any(role => RolePermissions.Grants(role, RolePermissions.OfficePaymentsReverse)));
        }
        var grantingRoles = await settings.GrantingRolesAsync(roles, RolePermissions.UnitRead, now, ct);
        var owner = grantingRoles.Contains(AssociationRole.Owner);
        var resident = grantingRoles.Contains(AssociationRole.Resident);
        if (!residentOnly && !owner && !resident) { throw Denied(); }
        var ownerGrants = UnitBillingAccess.OwnerGrants(database, user, now);
        return new StatementAccess(owner ? units.Where(unit => ownerGrants.Any(grant => grant.UnitId == unit.Id)) : units.Where(_ => false),
            resident ? UnitBillingAccess.BillToTerms(database, user, now) : noTerms, false, false, false);
    }

    private sealed record StatementAccess(IQueryable<Unit> FullUnits, IQueryable<UnitOccupancy> TenantTerms,
        bool CanReverseDues, bool CanPostPayments, bool CanReversePayments);
}
