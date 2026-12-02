using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class DeveloperProjectAdministration
{
    private IQueryable<HandoverLedgerEntry>[] HandoverLedgerQueries(DateTimeOffset now)
    {
        var opening = database.UnitOpeningEntries.AsNoTracking().Where(row => row.PostedAt <= now)
            .Select(row => new HandoverLedgerEntry("OpeningBalance", row.OpeningBalanceId, row.UnitId, row.AsOf,
                row.PostedAt, row.AmountCentavos, null, null, null, null));
        var dues = from charge in database.DuesChargeEntries.AsNoTracking()
                   join run in database.BillingRuns.AsNoTracking() on charge.BillingRunId equals run.Id
                   where run.PostedAt <= now
                   select new HandoverLedgerEntry("DuesCharge", charge.Id, charge.UnitId, run.DueOn, run.PostedAt,
                       charge.AmountCentavos, run.Id, null, charge.SpaceId, charge.DeveloperLiable);
        var duesReversals = database.DuesReversals.AsNoTracking().Where(row => row.PostedAt <= now)
            .Select(row => new HandoverLedgerEntry("DuesReversal", row.Id, row.UnitId, row.EffectiveOn, row.PostedAt,
                row.AmountCentavos, null, row.ChargeId, null, null));
        var penalties = from entry in database.PenaltyEntries.AsNoTracking()
                        join run in database.PenaltyRuns.AsNoTracking() on entry.RunId equals run.Id
                        where run.PostedAt <= now
                        select new HandoverLedgerEntry("Penalty", entry.Id, entry.UnitId, run.AssessedOn, run.PostedAt,
                            entry.AmountCentavos, run.Id, entry.ChargeId, null, null);
        var penaltyCredits = database.PenaltyCredits.AsNoTracking().Where(row => row.PostedAt <= now)
            .Select(row => new HandoverLedgerEntry("PenaltyCredit", row.Id, row.UnitId, row.EffectiveOn, row.PostedAt,
                row.AmountCentavos, null, row.PenaltyEntryId, null, null));
        var payments = database.OfficePayments.AsNoTracking().Where(row => row.PostedAt <= now)
            .Select(row => new HandoverLedgerEntry("OfficePayment", row.Id, row.UnitId, row.ReceivedOn, row.PostedAt,
                -row.AmountCentavos, null, null, null, null));
        var paymentReversals = database.OfficePaymentReversals.AsNoTracking().Where(row => row.PostedAt <= now)
            .Select(row => new HandoverLedgerEntry("OfficePaymentReversal", row.Id, row.UnitId, row.EffectiveOn, row.PostedAt,
                row.AmountCentavos, null, row.PaymentId, null, null));
        var deposits = from decision in database.BankDepositDecisions.AsNoTracking()
                       join deposit in database.BankDeposits.AsNoTracking() on decision.DepositId equals deposit.Id
                       where decision.Approved && decision.DecidedAt <= now
                       select new HandoverLedgerEntry("ApprovedDeposit", deposit.Id, deposit.UnitId, decision.DecidedOn, decision.DecidedAt,
                           -deposit.AmountCentavos, null, null, null, null);
        var depositCorrections = from correction in database.BankDepositCorrections.AsNoTracking()
                                 join deposit in database.BankDeposits.AsNoTracking() on correction.DepositId equals deposit.Id
                                 where correction.CorrectedAt <= now
                                 select new HandoverLedgerEntry("DepositCorrection", correction.Id, deposit.UnitId,
                                     correction.CorrectedOn, correction.CorrectedAt, deposit.AmountCentavos, null, deposit.Id, null, null);
        return [opening, dues, duesReversals, penalties, penaltyCredits, payments, paymentReversals, deposits, depositCorrections];
    }

    private sealed record HandoverLedgerEntry(string Kind, Guid Id, Guid UnitId, DateOnly EffectiveOn, DateTimeOffset PostedAt,
        long AmountCentavos, Guid? RunId, Guid? OriginalEntryId, Guid? SpaceId, bool? DeveloperLiable);
}
