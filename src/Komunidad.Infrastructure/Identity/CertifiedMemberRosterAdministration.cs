using System.Security.Cryptography;
using System.Text;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<CertifiedMemberRosterPage> ListCertifiedMemberRostersAsync(long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await RequireHoaRosterAccessAsync(clock.GetUtcNow(), ct);
        const int limit = 20;
        var rows = await database.CertifiedMemberRosters.AsNoTracking().Where(x => before == null || x.Sequence < before)
            .OrderByDescending(x => x.Sequence).Take(limit + 1).Select(x => new { x.Sequence, Item = new CertifiedMemberRosterItem(
                x.Id, x.AsOf, x.RowCount, x.ReferenceSha256, x.CapturedAt, x.RecordedAt, x.Secretary, x.President, x.CertifiedSha256) })
            .ToListAsync(ct);
        return new CertifiedMemberRosterPage(rows.Take(limit).Select(x => x.Item).ToList(), rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    public async Task CaptureMemberRosterAsync(Guid id, CancellationToken ct)
    {
        if (id == Guid.Empty) { throw InvalidRoster(); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireHoaRosterAccessAsync(now, ct);
        var previous = await database.CertifiedMemberRosters.Where(x => x.Id == id).Select(x => (Guid?)x.CapturedBy).SingleOrDefaultAsync(ct);
        if (previous is not null)
        {
            if (previous == user) { return; }
            throw RosterConflict();
        }
        var date = PlanToday(now);
        var (csv, count) = await ReadRosterReferenceAsync(date, ct);
        var content = Encoding.UTF8.GetBytes("\uFEFF" + csv);
        if (content.Length > CertifiedMemberRoster.MaxFileBytes)
        {
            throw new AdministrationException("member_roster.reference_too_large", AdministrationError.Conflict);
        }
        database.CertifiedMemberRosters.Add(new CertifiedMemberRoster(database.CurrentTenantId!.Value, id, date, count,
            content, RosterHash(content), user, now));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task RecordCertifiedMemberRosterAsync(Guid id, string? secretary, string? president, byte[] pdf, CancellationToken ct)
    {
        var secretaryName = RosterOfficerName(secretary);
        var presidentName = RosterOfficerName(president);
        if (pdf.Length is <= 5 or > CertifiedMemberRoster.MaxFileBytes || !pdf.AsSpan().StartsWith("%PDF-"u8)) { throw InvalidRoster(); }
        var hash = RosterHash(pdf);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var user = await RequireHoaRosterAccessAsync(now, ct);
        var roster = await database.CertifiedMemberRosters.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw MissingRoster();
        if (roster.RecordedAt is not null)
        {
            if (roster.RecordedBy == user && roster.Secretary == secretaryName && roster.President == presidentName && roster.CertifiedSha256 == hash) { return; }
            throw RosterConflict();
        }
        roster.Record(pdf, hash, secretaryName, presidentName, user, now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<CertifiedMemberRosterFile> ReadCapturedRosterAsync(Guid id, bool certified, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await RequireHoaRosterAccessAsync(clock.GetUtcNow(), ct);
        var file = await database.CertifiedMemberRosters.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.AsOf, Content = certified ? x.SignedPdf : x.ReferenceCsv }).SingleOrDefaultAsync(ct);
        if (file?.Content is not { } bytes) { throw MissingRoster(); }
        return new CertifiedMemberRosterFile(file.AsOf, bytes);
    }

    private static string RosterOfficerName(string? name)
    {
        var text = name?.Trim();
        if (text is not { Length: > 0 and <= 120 } || text.Any(char.IsControl)) { throw InvalidRoster(); }
        return text;
    }

    private static string RosterHash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static AdministrationException InvalidRoster() => new("member_roster.invalid_certification");
    private static AdministrationException MissingRoster() => new("member_roster.not_found", AdministrationError.NotFound);
    private static AdministrationException RosterConflict() => new("member_roster.conflict", AdministrationError.Conflict);
}
