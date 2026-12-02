using System.Data;
using System.Globalization;
using System.Text;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<(int Year, string Csv)> ExportResidentYearEndAsync(Guid unitId, int? year, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var access = await ResolveStatementAccessAsync(now, ct, residentOnly: true);
        var (unit, lease) = await ResolveStatementUnitAsync(access, unitId, ct);
        var (start, through) = FinanceReportPeriod(year, now);
        if (lease is not null)
        {
            if (lease.StartsOn > start) { start = lease.StartsOn; }
            var leaseLastDay = lease.EndsOn!.Value.AddDays(-1);
            if (leaseLastDay < through) { through = leaseLastDay; }
            if (start > through) { throw new AdministrationException("statement.outside_lease"); }
        }

        // Both balances use the same posting snapshot so corrections reconcile with the statement.
        var closing = await ReadStatementLedgerAsync(unit, lease, access, through, 0, 0, now, now, ct);
        UnitStatement? prior = null;
        if (lease is null || start > lease.StartsOn)
        {
            prior = await ReadStatementLedgerAsync(unit, lease, access, start.AddDays(-1), 0, 0, now, now, ct);
        }
        var association = await database.Associations.AsNoTracking().Select(row => row.Name).SingleAsync(ct);
        var postedThrough = now.ToOffset(TimeSpan.FromHours(8));
        var csv = new StringBuilder("Field,Value\r\n");
        csv.Append(CultureInfo.InvariantCulture, $"Association,{FinanceCsvCell(association)}\r\nUnit,{FinanceCsvCell(unit.Code)}\r\n");
        csv.Append(CultureInfo.InvariantCulture, $"Year,{start.Year:D4}\r\nPeriod start (PH),{start:yyyy-MM-dd}\r\nPeriod through (PH),{through:yyyy-MM-dd}\r\n");
        csv.Append(CultureInfo.InvariantCulture, $"Posted through (PH),{postedThrough:O}\r\n");
        var amounts = new (string Label, long Centavos)[]
        {
            ("Balance brought forward", prior?.BalanceCentavos ?? 0),
            ("Opening balance effective in period", (closing.Opening?.AmountCentavos ?? 0) - (prior?.Opening?.AmountCentavos ?? 0)),
            ("Dues", closing.DuesCentavos - (prior?.DuesCentavos ?? 0)),
            ("Dues reversals", closing.ReversalCentavos - (prior?.ReversalCentavos ?? 0)),
            ("Late penalties", closing.PenaltyCentavos - (prior?.PenaltyCentavos ?? 0)),
            ("Penalty credits", closing.PenaltyCreditCentavos - (prior?.PenaltyCreditCentavos ?? 0)),
            ("Payments received", closing.PaymentCentavos - (prior?.PaymentCentavos ?? 0)),
            ("Payment reversals and corrections", closing.PaymentReversalCentavos - (prior?.PaymentReversalCentavos ?? 0)),
            ("Closing balance", closing.BalanceCentavos),
        };
        foreach (var (label, centavos) in amounts)
        {
            csv.Append(CultureInfo.InvariantCulture, $"{label} (PHP),{centavos / 100m:F2}\r\n");
        }
        return (start.Year, csv.ToString());
    }
}
