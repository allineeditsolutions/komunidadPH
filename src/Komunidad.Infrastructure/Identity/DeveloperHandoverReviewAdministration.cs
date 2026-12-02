using System.Data;
using System.Security.Cryptography;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class DeveloperProjectAdministration
{
    public async Task<DeveloperHandoverReviewPage> ReadHandoverReviewsAsync(long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var (project, roles) = await RequireReviewAsync(now, ct);
        var cutoff = await ReadHandoverCutoffAsync(database, ct);
        const int limit = 20;
        var rows = await database.DeveloperHandoverReviews.AsNoTracking()
            .Where(row => before == null || row.Sequence < before).OrderByDescending(row => row.Sequence).Take(limit + 1)
            .Select(row => new
            {
                row.Sequence,
                Item = new DeveloperHandoverReviewItem(row.Id, row.PreparedAt, row.SnapshotAt, row.Readiness, row.OpenItems,
                    row.ArchiveSha256, row.ApprovedOn, row.BoardResolution, row.PresidentId, row.TreasurerId, row.PresidentSignedAt,
                    row.TreasurerSignedAt, row.CutoffAt)
            }).ToListAsync(ct);
        var latest = before is null ? rows.FirstOrDefault()?.Item : null;
        var open = cutoff is null && project.Stage != ProjectStage.TurnedOver;
        var download = HasBoardPackageRole(roles);
        var me = actor.UserId!.Value;
        var signAs = open && latest is not null
            ? latest.PresidentId == me && latest.PresidentSignedAt is null && roles.Contains(AssociationRole.BoardMember) ? "President"
            : latest.TreasurerId == me && latest.TreasurerSignedAt is null && roles.Contains(AssociationRole.Treasurer) ? "Treasurer" : null
            : null;
        return new DeveloperHandoverReviewPage(open && download, download,
            open && roles.Contains(AssociationRole.AssociationAdmin) && latest is { Readiness: 100, ApprovedOn: null },
            signAs, now, rows.Take(limit).Select(row => row.Item).ToList(), rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task PinBoardPackageAsync(Guid id, DeveloperHandoverSnapshot snapshot, byte[] archive, CancellationToken ct)
    {
        if (id == Guid.Empty || !snapshot.BoardReview || snapshot.Preview.TenantId != database.CurrentTenantId)
        {
            throw new AdministrationException("developer_handover.invalid_review");
        }
        if (archive.Length > DeveloperHandoverReview.MaxArchiveBytes)
        {
            throw new AdministrationException("developer_handover.too_large", AdministrationError.Conflict);
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (project, roles) = await RequireReviewAsync(now, ct);
        if (!HasBoardPackageRole(roles)) { throw Denied(); }
        var existing = await database.DeveloperHandoverReviews.Where(row => row.Id == id).Select(row => (Guid?)row.PreparedBy).SingleOrDefaultAsync(ct);
        if (existing == actor.UserId) { return; }
        if (existing.HasValue || project.Stage == ProjectStage.TurnedOver || await ReadHandoverCutoffAsync(database, ct) is not null)
        {
            throw HandoverConflict();
        }
        database.DeveloperHandoverReviews.Add(new DeveloperHandoverReview(project.TenantId, id, actor.UserId!.Value, now,
            snapshot.Preview.AsOf, snapshot.Preview.Readiness, snapshot.Preview.Counts.OpenItems,
            Convert.ToHexStringLower(SHA256.HashData(archive)), archive));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<byte[]> DownloadBoardPackageAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var (_, roles) = await RequireReviewAsync(clock.GetUtcNow(), ct);
        if (!HasBoardPackageRole(roles)) { throw Denied(); }
        var archive = await database.DeveloperHandoverReviews.AsNoTracking().Where(row => row.Id == id)
            .Select(row => row.Archive).SingleOrDefaultAsync(ct) ?? throw MissingReview();
        await database.Database.ExecuteSqlInterpolatedAsync($"SELECT komunidad.record_developer_handover_review_download({id})", ct);
        await transaction.CommitAsync(ct);
        return archive;
    }

    public async Task CertifyHandoverAsync(Guid id, CertifyDeveloperHandover request, CancellationToken ct)
    {
        var resolution = request.BoardResolution?.Trim();
        if (request.PresidentId == Guid.Empty || request.TreasurerId == Guid.Empty || request.PresidentId == request.TreasurerId ||
            resolution is not { Length: > 0 and <= 200 } || resolution.Any(char.IsControl) || request.ApprovedOn.Year is < 1900 or > 9998)
        {
            throw new AdministrationException("developer_handover.invalid_certification");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (_, roles) = await RequireReviewAsync(now, ct);
        if (!roles.Contains(AssociationRole.AssociationAdmin)) { throw Denied(); }
        var review = await LatestReviewAsync(id, ct);
        if (review.CertifiedAt is not null)
        {
            if (review.PresidentId == request.PresidentId && review.TreasurerId == request.TreasurerId &&
                review.ApprovedOn == request.ApprovedOn && review.BoardResolution == resolution) { return; }
            throw HandoverConflict();
        }
        if (review.Readiness != 100 || review.OpenItems != 0 || await ReadHandoverCutoffAsync(database, ct) is not null)
        {
            throw HandoverConflict();
        }
        await RequireSignatoryTermsAsync(request.PresidentId, request.TreasurerId, now, ApprovedCutoff(request.ApprovedOn, now), ct);
        review.Certify(actor.UserId!.Value, now, request.PresidentId, request.TreasurerId, resolution, request.ApprovedOn);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task SignHandoverAsync(Guid id, SignDeveloperHandover request, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (_, roles) = await RequireReviewAsync(now, ct);
        var review = await LatestReviewAsync(id, ct);
        if (review.ApprovedOn is not { } approvedOn || review.PresidentId is not { } president || review.TreasurerId is not { } treasurer ||
            !string.Equals(review.ArchiveSha256, request.ArchiveSha256, StringComparison.Ordinal)) { throw HandoverConflict(); }
        var signingAsPresident = actor.UserId == president && roles.Contains(AssociationRole.BoardMember);
        if (!signingAsPresident && (actor.UserId != treasurer || !roles.Contains(AssociationRole.Treasurer))) { throw Denied(); }
        if ((signingAsPresident ? review.PresidentSignedAt : review.TreasurerSignedAt) is not null) { return; }
        var cutoff = ApprovedCutoff(approvedOn, now);
        await RequireSignatoryTermsAsync(president, treasurer, now, cutoff, ct);
        var secondSignature = (signingAsPresident ? review.TreasurerSignedAt : review.PresidentSignedAt) is not null;
        if (secondSignature)
        {
            var checklist = await ReadChecklistAsync(now, InventoryDate(now), ct);
            if (checklist.Any(item => !item.Completed))
            {
                throw new AdministrationException("developer_handover.readiness_incomplete", AdministrationError.Conflict);
            }
        }
        review.Sign(signingAsPresident, now, secondSignature ? cutoff : null);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<DeveloperHandoverReview> LatestReviewAsync(Guid id, CancellationToken ct)
    {
        var latest = await database.DeveloperHandoverReviews.OrderByDescending(row => row.Sequence).FirstOrDefaultAsync(ct)
            ?? throw MissingReview();
        if (latest.Id != id) { throw HandoverConflict(); }
        return latest;
    }

    private async Task<(DeveloperProject Project, List<AssociationRole> Roles)> RequireReviewAsync(DateTimeOffset now, CancellationToken ct)
    {
        var user = RequireActor();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if (!roles.Any(role => RolePermissions.Grants(role, RolePermissions.DeveloperHandoverReview))) { throw Denied(); }
        var project = await database.DeveloperProjects.AsNoTracking().SingleOrDefaultAsync(ct) ?? throw Missing();
        return (project, roles);
    }

    private async Task RequireSignatoryTermsAsync(Guid president, Guid treasurer, DateTimeOffset now, DateTimeOffset cutoff, CancellationToken ct)
    {
        var eligible = await database.Memberships.CountAsync(row => !row.IsRevoked && row.StartsAt <= now &&
            (row.EndsAt == null || row.EndsAt > cutoff) &&
            ((row.UserId == president && row.Role == AssociationRole.BoardMember) ||
             (row.UserId == treasurer && row.Role == AssociationRole.Treasurer)), ct);
        if (eligible != 2) { throw new AdministrationException("developer_handover.signatories_invalid", AdministrationError.Conflict); }
    }

    private static DateTimeOffset ApprovedCutoff(DateOnly date, DateTimeOffset now)
    {
        var approved = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime();
        return approved > now ? approved : now;
    }

    internal static Task<DateTimeOffset?> ReadHandoverCutoffAsync(KomunidadDbContext database, CancellationToken ct) =>
        database.Database.SqlQueryRaw<DateTimeOffset?>("SELECT komunidad.developer_handover_cutoff() AS \"Value\"").SingleAsync(ct);

    internal static async Task<bool> CanGrantDeveloperTermAsync(KomunidadDbContext database, AssociationRole role,
        DateTimeOffset startsAt, DateTimeOffset? endsAt, CancellationToken ct) =>
        !RolePermissions.Grants(role, RolePermissions.DeveloperProjectsRead) ||
        await ReadHandoverCutoffAsync(database, ct) is not { } cutoff || (startsAt < cutoff && endsAt <= cutoff);

    private static AdministrationException MissingReview() => new("developer_handover.review_not_found", AdministrationError.NotFound);
    private static AdministrationException HandoverConflict() => new("developer_handover.conflict", AdministrationError.Conflict);
    private static bool HasBoardPackageRole(List<AssociationRole> roles) =>
        roles.Any(role => role is AssociationRole.BoardMember or AssociationRole.Treasurer);
}
