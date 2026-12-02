using System.Data;
using System.Text.Json;
using Komunidad.Application.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class PrivacyRequestAdministration
{
    private const int ExportLifetimeDays = 7;
    private const int ExportSectionLimit = 1000;
    private static readonly JsonSerializerOptions ExportJson = new(JsonSerializerOptions.Web) { WriteIndented = true };

    public async Task<byte[]> DownloadExportAsync(Guid id, CancellationToken ct)
    {
        byte[] file;
        await using (var snapshot = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct))
        {
            var generatedAt = clock.GetUtcNow();
            var request = await RequireExportAsync(id, generatedAt, ct);
            var user = request.RequestedBy;
            var association = await database.Associations.AsNoTracking().Select(x => new { id = x.TenantId, x.Name }).SingleAsync(ct);
            var memberships = await ReadExportSectionAsync(database.Memberships.AsNoTracking().Where(x => x.UserId == user)
                .OrderBy(x => x.Sequence).Select(x => new { role = x.Role.ToString(), x.StartsAt, x.EndsAt, x.IsRevoked }), ct);
            var unitAccess = await ReadExportSectionAsync(database.UnitGrants.AsNoTracking().Where(x => x.UserId == user)
                .OrderBy(x => x.Sequence).Select(x => new { x.UnitId, role = x.Role.ToString(), x.StartsAt, x.EndsAt, x.RevokedAt }), ct);
            var deposits = await ReadExportSectionAsync(database.BankDeposits.AsNoTracking().Where(x => x.SubmittedBy == user)
                .OrderBy(x => x.Sequence).Select(x => new { x.Id, x.UnitId, x.SubmittedAt, x.AmountCentavos }), ct);
            var privacyRequests = await ReadExportSectionAsync(database.PrivacyRequests.AsNoTracking().Where(x => x.RequestedBy == user)
                .OrderBy(x => x.Sequence).Select(x => new { x.Id, x.Kind, x.RequestedAt, x.ClosedAt, x.Outcome }), ct);
            file = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1,
                generatedAt,
                association,
                accountId = user,
                requestId = request.Id,
                memberships,
                unitAccess,
                depositSubmissions = deposits,
                privacyRequests,
                communicationPreferences = new { communityUpdates = await ReadConsentAsync(user, ct) }
            }, ExportJson);
        }

        await using var audit = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var recordedAt = clock.GetUtcNow();
        await RequireExportAsync(id, recordedAt, ct);
        await database.Database.ExecuteSqlInterpolatedAsync($"SELECT komunidad.record_privacy_export({id}, {recordedAt})", ct);
        await audit.CommitAsync(ct);
        return file;
    }

    private async Task<PrivacyRequest> RequireExportAsync(Guid id, DateTimeOffset now, CancellationToken ct)
    {
        var user = await RequireAsync(review: false, now, ct);
        var request = await database.PrivacyRequests.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.RequestedBy == user, ct)
            ?? throw new AdministrationException("privacy_request.not_found", AdministrationError.NotFound);
        if (ExportDeadline(request) is not { } until || request.ClosedAt > now || now >= until)
        {
            throw new AdministrationException("privacy_request.export_unavailable", AdministrationError.Conflict);
        }
        return request;
    }

    private static DateTimeOffset? ExportDeadline(PrivacyRequest request)
        => request.ExportApproved ? request.ClosedAt?.AddDays(ExportLifetimeDays) : null;

    private static async Task<List<T>> ReadExportSectionAsync<T>(IQueryable<T> query, CancellationToken ct)
    {
        var rows = await query.Take(ExportSectionLimit + 1).ToListAsync(ct);
        if (rows.Count > ExportSectionLimit)
        {
            throw new AdministrationException("privacy_request.export_too_large", AdministrationError.Conflict);
        }
        return rows;
    }
}
