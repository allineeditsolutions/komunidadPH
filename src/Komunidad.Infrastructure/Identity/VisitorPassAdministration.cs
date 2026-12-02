using System.Buffers.Text;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class VisitorPassAdministration(KomunidadDbContext database, AdministrationActor actor, TimeProvider clock,
    IDataProtectionProvider protection)
{
    public async Task<VisitorPassPage> ListAsync(long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var host = await RequireHostAsync(now, ct);
        var allowed = EligibleUnits(host, now, now, VisitDate(now));
        var units = await database.Units.AsNoTracking().Where(x => allowed.Contains(x.Id)).OrderBy(x => x.Code).ThenBy(x => x.Id)
            .Select(x => new VisitorPassUnit(x.Id, x.Code)).ToListAsync(ct);
        var unitIds = units.Select(x => x.Id).ToHashSet();
        const int limit = 20;
        var rows = await (from pass in database.VisitorPasses.AsNoTracking()
                          join unit in database.Units.AsNoTracking() on new { pass.TenantId, Id = pass.UnitId } equals new { unit.TenantId, unit.Id }
                          where pass.HostId == host && (before == null || pass.Sequence < before)
                          orderby pass.Sequence descending
                          select new { Pass = pass, unit.Code, EnteredAt = database.GateEntries.Where(x => x.PassId == pass.Id)
                              .Select(x => (DateTimeOffset?)x.EnteredAt).FirstOrDefault(), ExitedAt = database.GateExits.Where(x => x.PassId == pass.Id)
                              .Select(x => (DateTimeOffset?)x.ExitedAt).FirstOrDefault() }).Take(limit + 1).ToListAsync(ct);
        var items = rows.Take(limit).Select(row => new VisitorPassItem(row.Pass.Id, row.Pass.UnitId, row.Code,
            Open(row.Pass.Id, "visitor", row.Pass.VisitorNameProtected), row.Pass.StartsAt, row.Pass.EndsAt, row.Pass.RevokedAt,
            row.EnteredAt == null && row.Pass.RevokedAt == null && row.Pass.EndsAt > now && unitIds.Contains(row.Pass.UnitId)
                ? Open(row.Pass.Id, "fallback", row.Pass.CodeProtected) : null, row.EnteredAt, row.ExitedAt)).ToList();
        return new VisitorPassPage(units, items, rows.Count > limit ? rows[limit - 1].Pass.Sequence : null);
    }

    public async Task<CreatedVisitorPass> CreateAsync(CreateVisitorPass request, CancellationToken ct)
    {
        var name = request.VisitorName?.Trim();
        if (request.Id == Guid.Empty || request.UnitId == Guid.Empty || name is not { Length: > 0 and <= 100 } || name.Any(char.IsControl))
        {
            throw new AdministrationException("visitor_pass.invalid_details");
        }
        var starts = DateTimeOffset.FromUnixTimeMilliseconds(request.StartsAt.ToUnixTimeMilliseconds());
        var ends = DateTimeOffset.FromUnixTimeMilliseconds(request.EndsAt.ToUnixTimeMilliseconds());
        if (starts >= ends || ends.Year == 9999 || ends - starts > TimeSpan.FromDays(1) || VisitDate(starts) != VisitDate(ends.AddTicks(-1)))
        {
            throw InvalidWindow();
        }
        var visit = VisitDate(starts);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var host = await RequireHostAsync(now, ct);
        var existing = await database.VisitorPasses.AsNoTracking().SingleOrDefaultAsync(x => x.HostId == host && x.Id == request.Id, ct);
        if (existing is not null)
        {
            if (existing.UnitId == request.UnitId && existing.StartsAt == starts && existing.EndsAt == ends &&
                Open(existing.Id, "visitor", existing.VisitorNameProtected) == name) { return new CreatedVisitorPass(null); }
            throw PassConflict();
        }
        if (ends <= now) { throw InvalidWindow(); }
        if (!await EligibleUnits(host, now, ends, visit).ContainsAsync(request.UnitId, ct))
        {
            throw new AdministrationException("visitor_pass.unit_access_required", AdministrationError.Forbidden);
        }
        var tenant = database.CurrentTenantId!.Value;
        var key = await ReadOrCreateCodeKeyAsync(tenant, ct);
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
        var tokenHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
        var protectedName = Protector(request.Id, "visitor").Protect(name);
        for (var attempt = 0; attempt < 12; attempt++)
        {
            var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
            var codeHash = Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(code)));
            var pass = new VisitorPass(tenant, request.Id, request.UnitId, host, protectedName, Protector(request.Id, "fallback").Protect(code),
                codeHash, tokenHash, visit, starts, ends, now);
            database.VisitorPasses.Add(pass);
            try { await database.SaveChangesAsync(ct); }
            catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } conflict)
            {
                database.Entry(pass).State = EntityState.Detached;
                if (conflict.ConstraintName == "ux_visitor_pass_code_per_day") { continue; }
                throw PassConflict();
            }
            await transaction.CommitAsync(ct);
            return new CreatedVisitorPass(token);
        }
        throw new AdministrationException("visitor_pass.unavailable", AdministrationError.Unavailable);
    }

    public async Task RevokeAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var host = await RequireHostAsync(now, ct);
        var pass = await database.VisitorPasses.SingleOrDefaultAsync(x => x.HostId == host && x.Id == id, ct)
            ?? throw new AdministrationException("visitor_pass.not_found", AdministrationError.NotFound);
        if (pass.RevokedAt is not null) { return; }
        if (pass.EndsAt <= now || await database.GateEntries.AnyAsync(x => x.PassId == id, ct)) { throw PassConflict(); }
        pass.Revoke(now);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<Guid> RequireHostAsync(DateTimeOffset now, CancellationToken ct)
    {
        var user = actor.UserId ?? throw Denied();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if ((!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) ||
            !roles.Any(role => RolePermissions.Grants(role, RolePermissions.VisitorPassesSelf))) { throw Denied(); }
        return user;
    }

    private IQueryable<Guid> EligibleUnits(Guid host, DateTimeOffset now, DateTimeOffset ends, DateOnly visit)
    {
        var memberships = database.Memberships.AsNoTracking().Where(x => x.UserId == host && !x.IsRevoked && x.StartsAt <= now &&
            (x.EndsAt == null || (x.EndsAt > now && x.EndsAt >= ends)));
        var owners = UnitBillingAccess.OwnerGrants(database, host, now).Where(x => (x.EndsAt == null || x.EndsAt >= ends) &&
            memberships.Any(m => m.Role == AssociationRole.Owner)).Select(x => x.UnitId);
        var residents = from term in UnitBillingAccess.LinkedTenantTerms(database, host, now)
                        join grant in database.UnitGrants.AsNoTracking() on new { term.TenantId, Id = term.ResidentGrantId }
                            equals new { grant.TenantId, Id = (Guid?)grant.Id }
                        where term.StartsOn <= visit && term.EndsOn > visit && (grant.EndsAt == null || grant.EndsAt >= ends) &&
                            memberships.Any(m => m.Role == AssociationRole.Resident)
                        select term.UnitId;
        return owners.Union(residents);
    }

    private async Task<byte[]> ReadOrCreateCodeKeyAsync(Guid tenant, CancellationToken ct)
    {
        var key = await database.VisitorCodeKeys.AsNoTracking().Select(x => x.ProtectedKey).SingleOrDefaultAsync(ct);
        if (key is not null) { return DecodeCodeKey(key); }
        var fresh = RandomNumberGenerator.GetBytes(32);
        database.VisitorCodeKeys.Add(new VisitorCodeKey(tenant, Protector(Guid.Empty, "code-key").Protect(Convert.ToHexString(fresh))));
        await database.SaveChangesAsync(ct);
        return fresh;
    }

    private byte[] DecodeCodeKey(string protectedKey) => Convert.FromHexString(Open(Guid.Empty, "code-key", protectedKey));

    private IDataProtector Protector(Guid id, string purpose) => protection.CreateProtector("KomunidadPH.VisitorPass.v1")
        .CreateProtector(database.CurrentTenantId!.Value.ToString("D")).CreateProtector(id.ToString("D")).CreateProtector(purpose);

    private string Open(Guid id, string purpose, string ciphertext)
    {
        try { return Protector(id, purpose).Unprotect(ciphertext); }
        catch (CryptographicException) { throw new AdministrationException("visitor_pass.unavailable", AdministrationError.Unavailable); }
    }

    private static DateOnly VisitDate(DateTimeOffset time) => DateOnly.FromDateTime(time.ToOffset(TimeSpan.FromHours(8)).DateTime);
    private static AdministrationException InvalidWindow() => new("visitor_pass.invalid_window");
    private static AdministrationException Denied() => new("visitor_pass.access_denied", AdministrationError.Forbidden);
    private static AdministrationException PassConflict() => new("visitor_pass.conflict", AdministrationError.Conflict);
}
