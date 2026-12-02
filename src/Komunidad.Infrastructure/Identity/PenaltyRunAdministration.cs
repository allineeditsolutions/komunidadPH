using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<PenaltyRunReview> ReviewPenaltyRunAsync(CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequirePenaltyTreasurerAsync(now, ct);
        var today = PlanToday(now);
        var existing = await FindPenaltyRunAsync(today, ct);
        if (existing is not null)
        {
            var snapshot = await database.SettingSnapshots.Where(x => x.Id == existing.SettingsSnapshotId)
                .Select(x => x.Payload).SingleAsync(ct);
            var effective = JsonSerializer.Deserialize<SettingValueItem[]>(snapshot, JsonSerializerOptions.Web)!;
            var grace = effective.Single(x => x.Key == "billing.grace_days").Value.GetInt32();
            return new PenaltyRunReview(existing.AssessedOn, existing.MonthlyPercent, grace, null, existing.TotalCentavos, [], ToPenaltyItem(existing));
        }
        return await BuildPenaltyReviewAsync(now, today, await ReadPenaltySettingsAsync(now, ct), ct);
    }

    public async Task<PenaltyRunItem> PostPenaltyRunAsync(PostPenaltyRunRequest request, CancellationToken ct)
    {
        if (request.ReviewHash is not { Length: 64 } || request.AssessedOn is { Year: 1 } or { Year: 9999 })
        {
            throw new AdministrationException("penalty.review_required");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequirePenaltyTreasurerAsync(now, ct);
        var existing = await FindPenaltyRunAsync(request.AssessedOn, ct);
        if (existing is not null)
        {
            if (existing.AssessedOn == request.AssessedOn && existing.ReviewHash == request.ReviewHash) { return ToPenaltyItem(existing); }
            throw new AdministrationException("penalty.run_exists", AdministrationError.Conflict);
        }
        var today = PlanToday(now);
        if (request.AssessedOn != today) { throw PenaltyReviewChanged(); }
        var effective = await ReadPenaltySettingsAsync(now, ct);
        var review = await BuildPenaltyReviewAsync(now, today, effective, ct);
        if (review.ReviewHash != request.ReviewHash || review.TotalCentavos is not > 0) { throw PenaltyReviewChanged(); }

        var snapshot = new SettingSnapshot(database.CurrentTenantId!.Value, now, JsonSerializer.Serialize(effective, JsonSerializerOptions.Web));
        var run = new PenaltyRun(snapshot, today, request.ReviewHash, review.MonthlyPercent, review.Lines.Count,
            review.TotalCentavos.Value, user, now);
        database.SettingSnapshots.Add(snapshot);
        database.PenaltyRuns.Add(run);
        database.PenaltyEntries.AddRange(review.Lines.Select(line =>
            new PenaltyEntry(run, line.UnitId, line.ChargeId, line.PrincipalCentavos, line.AmountCentavos)));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToPenaltyItem(run);
    }

    private async Task<PenaltyRunReview> BuildPenaltyReviewAsync(DateTimeOffset now, DateOnly today,
        IReadOnlyList<SettingValueItem> effective, CancellationToken ct)
    {
        var rate = effective.Single(x => x.Key == SettingCatalog.MonthlyPenaltyPercent);
        var grace = effective.Single(x => x.Key == "billing.grace_days");
        var percent = rate.Value.GetInt32();
        var graceDays = grace.Value.GetInt32();
        if (percent == 0) { return new PenaltyRunReview(today, percent, graceDays, null, 0, []); }
        var units = await ReadPenaltyEstimatesAsync(null, now, today, percent, graceDays, ct);
        var lines = units.SelectMany(unit => unit.Charges.Where(x => x.EstimatedCentavos > 0)
            .Select(x => new PenaltyRunLine(unit.UnitId, unit.UnitCode, x.ChargeId, x.DueOn, x.SpaceCode,
                x.OutstandingCentavos - x.PlanProtectedCentavos, x.EstimatedCentavos))).ToList();
        var total = lines.Sum(line => (decimal)line.AmountCentavos);
        if (total > BillingRun.MaxTotalCentavos) { return new PenaltyRunReview(today, percent, graceDays, null, null, []); }
        var hash = lines.Count == 0 ? null : Convert.ToHexStringLower(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new { today, rate, grace, lines }, JsonSerializerOptions.Web)));
        return new PenaltyRunReview(today, percent, graceDays, hash, (long)total, lines);
    }

    private async Task<IReadOnlyList<SettingValueItem>> ReadPenaltySettingsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var type = await database.Associations.Select(association => association.Type).SingleAsync(ct);
        return await settings.ResolveAsync(type, now, ct);
    }

    private async Task<Guid> RequirePenaltyTreasurerAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user ||
            !(await AdministrationGuard.ActiveRolesAsync(database, user, now, ct)).Contains(AssociationRole.Treasurer))
        {
            throw Denied();
        }
        return user;
    }

    private Task<PenaltyRun?> FindPenaltyRunAsync(DateOnly date, CancellationToken ct)
    {
        var period = new DateOnly(date.Year, date.Month, 1);
        return database.PenaltyRuns.AsNoTracking().SingleOrDefaultAsync(run => run.Period == period, ct);
    }

    private static PenaltyRunItem ToPenaltyItem(PenaltyRun run)
        => new(run.Id, run.AssessedOn, run.MonthlyPercent, run.EntryCount, run.TotalCentavos);

    private static AdministrationException PenaltyReviewChanged()
        => new("penalty.review_changed", AdministrationError.Conflict);

    private IQueryable<PostedPenalty> PostedPenaltyAmounts(DateTimeOffset through, DateOnly asOf) =>
        from entry in database.PenaltyEntries.AsNoTracking()
        join run in database.PenaltyRuns.AsNoTracking()
            on new { entry.TenantId, Id = entry.RunId } equals new { run.TenantId, run.Id }
        join charge in database.DuesChargeEntries.AsNoTracking()
            on new { entry.TenantId, Id = entry.ChargeId } equals new { charge.TenantId, charge.Id }
        join originalRun in database.BillingRuns.AsNoTracking()
            on new { charge.TenantId, Id = charge.BillingRunId } equals new { originalRun.TenantId, originalRun.Id }
        where run.PostedAt <= through && run.AssessedOn <= asOf
        select new PostedPenalty
        {
            Id = entry.Id, UnitId = entry.UnitId, AmountCentavos = entry.AmountCentavos, SpaceId = charge.SpaceId,
            OriginalDueOn = originalRun.DueOn, AssessedOn = run.AssessedOn, PostedAt = run.PostedAt, Period = run.Period
        };

    private sealed class PostedPenalty
    {
        public Guid Id { get; init; }
        public Guid UnitId { get; init; }
        public long AmountCentavos { get; init; }
        public Guid? SpaceId { get; init; }
        public DateOnly OriginalDueOn { get; init; }
        public DateOnly AssessedOn { get; init; }
        public DateTimeOffset PostedAt { get; init; }
        public DateOnly Period { get; init; }
    }

    private IQueryable<PostedPenaltyCredit> PostedPenaltyCredits(DateTimeOffset through, DateOnly asOf) =>
        from credit in database.PenaltyCredits.AsNoTracking()
        join original in PostedPenaltyAmounts(through, asOf) on credit.PenaltyEntryId equals original.Id
        where credit.PostedAt <= through && credit.EffectiveOn <= asOf
        select new PostedPenaltyCredit
        {
            Id = credit.Id, UnitId = credit.UnitId, PenaltyEntryId = credit.PenaltyEntryId, AmountCentavos = credit.AmountCentavos,
            EffectiveOn = credit.EffectiveOn, PostedAt = credit.PostedAt, RunPostedAt = original.PostedAt,
            AssessedOn = original.AssessedOn, OriginalDueOn = original.OriginalDueOn, Period = original.Period, SpaceId = original.SpaceId
        };

    private sealed class PostedPenaltyCredit
    {
        public Guid Id { get; init; }
        public Guid UnitId { get; init; }
        public Guid PenaltyEntryId { get; init; }
        public long AmountCentavos { get; init; }
        public DateOnly EffectiveOn { get; init; }
        public DateTimeOffset PostedAt { get; init; }
        public DateTimeOffset RunPostedAt { get; init; }
        public DateOnly AssessedOn { get; init; }
        public DateOnly OriginalDueOn { get; init; }
        public DateOnly Period { get; init; }
        public Guid? SpaceId { get; init; }
    }
}
