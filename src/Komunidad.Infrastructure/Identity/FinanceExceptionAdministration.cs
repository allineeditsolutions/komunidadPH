using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<FinanceExceptionPage> ReadFinanceExceptionsAsync(string? category, DateOnly? from, DateOnly? to,
        long? before, long? through, int limit, CancellationToken ct)
    {
        category ??= "all";
        if (category is not ("all" or "waivers" or "reversals" or "rejected-deposits" or "settings") ||
            before is <= 0 || through is < 0 || before > through || (before is not null && through is null) ||
            limit is < 1 or > 100 || from > to ||
            from is { Year: < 2000 or > 2100 } || to is { Year: < 2000 or > 2100 })
        {
            throw new AdministrationException("report.invalid_exception_filters");
        }
        var first = from.HasValue ? PhilippineDayMicros(from.Value) : long.MinValue;
        var end = to.HasValue ? PhilippineDayMicros(to.Value.AddDays(1)) : long.MaxValue;

        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireFinanceReportsAsync(clock.GetUtcNow(), ct);
        var head = await database.AuditHeads.AsNoTracking().Select(x => (long?)x.Sequence).SingleOrDefaultAsync(ct) ?? 0;
        var upper = Math.Min(through ?? head, head);
        var rows = await database.Database.SqlQuery<ExceptionReportRow>($"""
            WITH candidates AS (
                SELECT e.tenant_id, e.sequence, e.payload::jsonb AS data
                FROM komunidad.audit_events e
                WHERE e.tenant_id = {database.CurrentTenantId!.Value}
                    AND e.sequence <= {upper} AND e.sequence < {before ?? long.MaxValue}
                    AND (e.payload::jsonb->>'action') IN ('dues_charge.reversed', 'office_payment.reversed',
                        'penalty_entry.credited', 'bank_deposit.corrected', 'bank_deposit.rejected', 'settings.approved', 'settings.rejected')
            ), classified AS (
                SELECT e.tenant_id, e.sequence, e.data,
                    CASE e.data->>'action'
                        WHEN 'dues_charge.reversed' THEN CASE WHEN dispute.waived THEN 'dues_waived' ELSE 'dues_reversed' END
                        WHEN 'penalty_entry.credited' THEN CASE WHEN e.data->'after'->>'waiver' = 'true' THEN 'penalty_waived' ELSE 'penalty_corrected' END
                        WHEN 'office_payment.reversed' THEN 'payment_reversed'
                        WHEN 'bank_deposit.corrected' THEN 'deposit_corrected'
                        WHEN 'bank_deposit.rejected' THEN 'deposit_rejected'
                        WHEN 'settings.approved' THEN 'setting_approved'
                        WHEN 'settings.rejected' THEN 'setting_rejected'
                    END AS kind
                FROM candidates e
                LEFT JOIN komunidad.charge_disputes dispute ON dispute.tenant_id = e.tenant_id AND dispute.waived
                    AND e.data->>'action' = 'dues_charge.reversed'
                    AND dispute.charge_id = (e.data->'after'->>'chargeId')::uuid
                    AND dispute.dues_charge_id = dispute.charge_id
            ), categories AS (
                SELECT e.*, CASE
                    WHEN e.kind IN ('dues_waived', 'penalty_waived') THEN 'waivers'
                    WHEN e.kind IN ('setting_approved', 'setting_rejected') THEN 'settings'
                    WHEN e.kind = 'deposit_rejected' THEN 'rejected-deposits'
                    ELSE 'reversals' END AS category
                FROM classified e
            )
            SELECT e.sequence AS "Sequence", (e.data->>'occurredAtMicros')::bigint AS "RecordedMicros",
                e.category AS "Category", e.kind AS "Kind", u.code AS "UnitCode",
                CASE WHEN e.kind = 'deposit_corrected' THEN -(e.data->'after'->>'amountCentavos')::bigint
                    ELSE (e.data->'after'->>'amountCentavos')::bigint END AS "AmountCentavos",
                CASE WHEN e.category = 'settings' THEN e.data->'after'->>'key' END AS "SettingKey",
                CASE WHEN e.category = 'settings' THEN (e.data->'after'->>'effectiveAtMicros')::bigint END AS "EffectiveMicros"
            FROM categories e
            LEFT JOIN komunidad.units u ON u.tenant_id = e.tenant_id AND u.id = (e.data->'after'->>'unitId')::uuid
            WHERE ({category} = 'all' OR e.category = {category})
                AND (e.data->>'occurredAtMicros')::bigint >= {first}
                AND (e.data->>'occurredAtMicros')::bigint < {end}
            ORDER BY e.sequence DESC LIMIT {limit + 1}
            """).ToListAsync(ct);
        var items = rows.Take(limit).Select(x => new FinanceExceptionItem(x.Sequence, FromAuditMicros(x.RecordedMicros), x.Category,
            x.Kind, x.UnitCode, x.AmountCentavos, x.SettingKey, x.EffectiveMicros is { } effective ? FromAuditMicros(effective) : null)).ToList();
        return new FinanceExceptionPage(items, rows.Count > limit ? items[^1].Sequence : null, upper);
    }

    private static long PhilippineDayMicros(DateOnly day)
        => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUnixTimeMilliseconds() * 1000;

    private static DateTimeOffset FromAuditMicros(long micros) => DateTimeOffset.UnixEpoch.AddTicks(micros * 10);

    private sealed class ExceptionReportRow
    {
        public long Sequence { get; init; }
        public long RecordedMicros { get; init; }
        public string Category { get; init; } = "";
        public string Kind { get; init; } = "";
        public string? UnitCode { get; init; }
        public long? AmountCentavos { get; init; }
        public string? SettingKey { get; init; }
        public long? EffectiveMicros { get; init; }
    }
}
