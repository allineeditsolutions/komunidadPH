using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class BillingRateAdministration
{
    public async Task<BillingRunReview> ReviewRunAsync(DateOnly dueOn, CancellationToken ct)
    {
        var period = ReadPeriod(dueOn);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireAsync(RolePermissions.BillingRatesRead, ct);
        var existing = await FindRunAsync(period, ct);
        if (existing is not null)
        {
            return new BillingRunReview(period, existing.DueOn, null, ToItem(existing), existing.EntryCount, 0, existing.TotalCentavos, []);
        }
        var settings = await ReadRunSettingsAsync(dueOn, ct);
        return await BuildReviewAsync(period, dueOn, settings, ct);
    }

    public async Task<BillingRunItem> PostRunAsync(PostBillingRunRequest request, CancellationToken ct)
    {
        var period = ReadPeriod(request.DueOn);
        if (request.ReviewHash is not { Length: 64 })
        {
            throw new AdministrationException("billing.run_review_required");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireAsync(RolePermissions.BillingRunsPost, ct);
        var existing = await FindRunAsync(period, ct);
        if (existing is not null)
        {
            if (existing.ReviewHash == request.ReviewHash && existing.DueOn == request.DueOn) { return ToItem(existing); }
            throw new AdministrationException("billing.run_exists", AdministrationError.Conflict);
        }
        var settings = await ReadRunSettingsAsync(request.DueOn, ct);
        var review = await BuildReviewAsync(period, request.DueOn, settings, ct);
        if (review.ReviewHash != request.ReviewHash || review.TotalCentavos is not { } total)
        {
            throw new AdministrationException("billing.run_review_changed", AdministrationError.Conflict);
        }
        var run = await SaveRunAsync(review, settings, request.ReviewHash, total, actor.UserId!.Value, clock.GetUtcNow(), ct);
        await transaction.CommitAsync(ct);
        return ToItem(run);
    }

    public async Task<ScheduledBillingOutcome> PostScheduledRunAsync(CancellationToken ct)
    {
        if (actor.UserId is not null || database.CurrentTenantId is null)
        {
            throw new AdministrationException("billing.access_denied", AdministrationError.Forbidden);
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(8)).DateTime);
        var period = ReadPeriod(today);
        var type = await database.Associations.Select(x => x.Type).SingleAsync(ct);
        var current = await settingsResolver.ResolveAsync(type, now, ct);
        var schedule = current.Single(x => x.Key == SettingCatalog.ScheduledBillingDay);
        var day = schedule.Value.GetInt32();
        if (day == 0 || day > today.Day) { return ScheduledBillingOutcome.Skipped; }
        var dueOn = period.AddDays(day - 1);
        var cutoff = StartOfPhilippineDay(dueOn);
        if (schedule.EffectiveAt is not { } effectiveAt || effectiveAt > cutoff)
        {
            return ScheduledBillingOutcome.Skipped;
        }
        if (await FindRunAsync(period, ct) is not null) { return ScheduledBillingOutcome.AlreadyPosted; }
        var settings = await settingsResolver.ResolveAsync(type, cutoff, ct);
        var review = await BuildReviewAsync(period, dueOn, settings, ct);
        if (review.ReviewHash is not { } hash || review.TotalCentavos is not { } total) { return ScheduledBillingOutcome.Blocked; }
        await SaveRunAsync(review, settings, hash, total, null, now, ct);
        await transaction.CommitAsync(ct);
        return ScheduledBillingOutcome.Posted;
    }

    private async Task<BillingRun> SaveRunAsync(BillingRunReview review, IReadOnlyList<SettingValueItem> settings,
        string hash, long total, Guid? user, DateTimeOffset now, CancellationToken ct)
    {
        var tenant = database.CurrentTenantId!.Value;
        var snapshot = new SettingSnapshot(tenant, now, JsonSerializer.Serialize(settings, JsonSerializerOptions.Web));
        var run = new BillingRun(tenant, review.DueOn, snapshot, hash, user, now,
            review.Units.Count, review.EntryCount, total);
        database.SettingSnapshots.Add(snapshot);
        database.BillingRuns.Add(run);
        database.DuesChargeEntries.AddRange(review.Units.SelectMany(unit => unit.Lines.Select(line =>
            new DuesChargeEntry(run, unit.UnitId, line.SpaceId, line.RateId!.Value, line.Quantity!.Value, line.AmountCentavos!.Value,
                unit.DeveloperLiable))));
        await database.SaveChangesAsync(ct);
        return run;
    }

    private async Task<BillingRunReview> BuildReviewAsync(DateOnly period, DateOnly dueOn,
        IReadOnlyList<SettingValueItem> settings, CancellationToken ct)
    {
        var preview = await ReadDuesAsync(dueOn, 0, int.MaxValue - 1, ct);
        var units = preview.Units.Items;
        var blocked = units.Count(unit => unit.TotalCentavos is null);
        var entries = units.Sum(unit => unit.Lines.Count);
        var total = units.Sum(unit => (decimal)(unit.TotalCentavos ?? 0));
        if (blocked > 0 || units.Count == 0 || total > BillingRun.MaxTotalCentavos)
        {
            return new BillingRunReview(period, dueOn, null, null, entries, blocked, null, units);
        }
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { dueOn, settings, units }, JsonSerializerOptions.Web);
        var hash = Convert.ToHexStringLower(SHA256.HashData(payload));
        return new BillingRunReview(period, dueOn, hash, null, entries, 0, (long)total, units);
    }

    private async Task<IReadOnlyList<SettingValueItem>> ReadRunSettingsAsync(DateOnly dueOn, CancellationToken ct)
    {
        var associationType = await database.Associations.Select(x => x.Type).SingleAsync(ct);
        return await settingsResolver.ResolveAsync(associationType, StartOfPhilippineDay(dueOn), ct);
    }

    private static DateTimeOffset StartOfPhilippineDay(DateOnly date)
        => new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime();

    private Task<BillingRun?> FindRunAsync(DateOnly period, CancellationToken ct)
        => database.BillingRuns.AsNoTracking().SingleOrDefaultAsync(x => x.Period == period, ct);

    private static DateOnly ReadPeriod(DateOnly dueOn)
    {
        if (dueOn == DateOnly.MinValue || dueOn == DateOnly.MaxValue) { throw new AdministrationException("billing.invalid_due_date"); }
        return new DateOnly(dueOn.Year, dueOn.Month, 1);
    }

    private static BillingRunItem ToItem(BillingRun run) =>
        new(run.Id, run.Period, run.DueOn, run.SettingsSnapshotId, run.PostedAt, run.UnitCount, run.EntryCount,
            run.TotalCentavos, run.PostedBy is null);
}
