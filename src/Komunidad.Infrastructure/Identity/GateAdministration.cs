using System.Data;
using System.Security.Cryptography;
using System.Text;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class VisitorPassAdministration
{
    public async Task<GatePassItem> CheckGatePassAsync(string? credential, CancellationToken ct)
    {
        var (hash, fallback) = ParseGateCredential(credential);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireGuardAsync(now, ct);
        var passes = database.VisitorPasses.AsNoTracking();
        if (fallback)
        {
            hash = await GateCodeHashAsync(hash, ct);
            var visit = VisitDate(now);
            passes = passes.Where(x => x.VisitOn == visit && x.CodeHash == hash);
        }
        else { passes = passes.Where(x => x.TokenHash == hash); }
        var pass = await passes.SingleOrDefaultAsync(ct) ?? throw GateUnavailable();
        await EnsureGatePassAsync(pass, now, ct);
        if (await database.GateEntries.AnyAsync(x => x.PassId == pass.Id, ct)) { throw GateUnavailable(); }
        var unit = await database.Units.Where(x => x.Id == pass.UnitId).Select(x => x.Code).SingleAsync(ct);
        return new GatePassItem(pass.Id, Open(pass.Id, "visitor", pass.VisitorNameProtected), unit, pass.StartsAt, pass.EndsAt, 1);
    }

    public async Task<GateEntryItem> RecordGateEntryAsync(RecordGateEntry request, CancellationToken ct)
    {
        if (request.PassId == Guid.Empty || request.OperationId == Guid.Empty) { throw InvalidGateCredential(); }
        var (hash, fallback) = ParseGateCredential(request.Credential);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var guard = await RequireGuardAsync(now, ct);
        if (fallback) { hash = await GateCodeHashAsync(hash, ct); }
        var pass = await database.VisitorPasses.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.PassId &&
            (fallback ? x.CodeHash == hash : x.TokenHash == hash), ct) ?? throw GateUnavailable();
        var previous = await database.GateEntries.AsNoTracking().SingleOrDefaultAsync(x => x.PassId == pass.Id, ct);
        if (previous is not null && (previous.OperationId != request.OperationId || previous.GuardId != guard))
        {
            throw GateUnavailable();
        }
        if (previous is null)
        {
            await EnsureGatePassAsync(pass, now, ct);
            if (await database.GateEntries.AnyAsync(x => x.OperationId == request.OperationId, ct)) { throw GateUnavailable(); }
        }
        var unit = await database.Units.Where(x => x.Id == pass.UnitId).Select(x => x.Code).SingleAsync(ct);
        var visitor = Open(pass.Id, "visitor", pass.VisitorNameProtected);
        if (previous is not null) { return new GateEntryItem(pass.Id, visitor, unit, previous.EnteredAt); }
        // Use storage precision in the original response so retries return the same timestamp.
        var enteredAt = GateTimestamp(now);
        database.GateEntries.Add(new GateEntry(pass.TenantId, pass.Id, request.OperationId, guard, enteredAt));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new GateEntryItem(pass.Id, visitor, unit, enteredAt);
    }

    public async Task<GateEntryItem> RecordGateExitAsync(Guid passId, RecordGateExit request, CancellationToken ct)
    {
        if (passId == Guid.Empty || request.OperationId == Guid.Empty) { throw ExitUnavailable(); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = GateTimestamp(clock.GetUtcNow());
        var guard = await RequireGuardAsync(now, ct);
        var visit = await (from entry in database.GateEntries.AsNoTracking()
                           join pass in database.VisitorPasses.AsNoTracking() on new { entry.TenantId, Id = entry.PassId } equals new { pass.TenantId, pass.Id }
                           join unit in database.Units.AsNoTracking() on new { pass.TenantId, Id = pass.UnitId } equals new { unit.TenantId, unit.Id }
                           where entry.PassId == passId
                           select new { entry.TenantId, entry.EnteredAt, pass.VisitorNameProtected, unit.Code }).SingleOrDefaultAsync(ct)
            ?? throw ExitUnavailable();
        var previous = await database.GateExits.AsNoTracking().SingleOrDefaultAsync(x => x.PassId == passId, ct);
        if (previous is not null && (previous.OperationId != request.OperationId || previous.GuardId != guard)) { throw ExitUnavailable(); }
        var departed = previous?.ExitedAt ?? now;
        if (previous is null && (departed < visit.EnteredAt || await database.GateExits.AnyAsync(x => x.OperationId == request.OperationId, ct)))
        {
            throw ExitUnavailable();
        }
        var visitor = Open(passId, "visitor", visit.VisitorNameProtected);
        if (previous is null)
        {
            database.GateExits.Add(new GateExit(visit.TenantId, passId, request.OperationId, guard, departed));
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        return new GateEntryItem(passId, visitor, visit.Code, visit.EnteredAt, departed);
    }

    public async Task<GateEntryPage> ListGateVisitsAsync(GateVisitView view, long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        await RequireGuardAsync(now, ct);
        var date = VisitDate(now);
        var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(8)).ToUniversalTime();
        var end = start.AddDays(1);
        const int limit = 30;
        var exits = view == GateVisitView.Exits;
        var visits = from entry in database.GateEntries.AsNoTracking()
                     join pass in database.VisitorPasses.AsNoTracking() on new { entry.TenantId, Id = entry.PassId } equals new { pass.TenantId, pass.Id }
                     join unit in database.Units.AsNoTracking() on new { pass.TenantId, Id = pass.UnitId } equals new { unit.TenantId, unit.Id }
                     join exit in database.GateExits.AsNoTracking() on new { entry.TenantId, entry.PassId } equals new { exit.TenantId, exit.PassId } into departures
                     from exit in departures.DefaultIfEmpty()
                     select new { Sequence = exits ? (long?)exit!.Sequence : entry.Sequence, pass.Id, pass.VisitorNameProtected, unit.Code,
                         entry.EnteredAt, ExitedAt = (DateTimeOffset?)exit!.ExitedAt };
        visits = view switch
        {
            GateVisitView.Inside => visits.Where(x => x.ExitedAt == null),
            GateVisitView.Exits => visits.Where(x => x.ExitedAt >= start && x.ExitedAt < end),
            _ => visits.Where(x => x.EnteredAt >= start && x.EnteredAt < end)
        };
        var rows = await visits.Where(x => before == null || x.Sequence < before).OrderByDescending(x => x.Sequence).Take(limit + 1).ToListAsync(ct);
        return new GateEntryPage(date, rows.Take(limit).Select(x => new GateEntryItem(x.Id,
                Open(x.Id, "visitor", x.VisitorNameProtected), x.Code, x.EnteredAt, x.ExitedAt)).ToList(),
            rows.Count > limit ? rows[limit - 1].Sequence : null);
    }

    private async Task<Guid> RequireGuardAsync(DateTimeOffset now, CancellationToken ct)
    {
        var user = actor.UserId ?? throw Denied();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if ((!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) ||
            !roles.Any(role => RolePermissions.Grants(role, RolePermissions.GateOperate))) { throw Denied(); }
        return user;
    }

    private async Task EnsureGatePassAsync(VisitorPass pass, DateTimeOffset now, CancellationToken ct)
    {
        if (pass.RevokedAt != null || pass.CreatedAt > now || pass.StartsAt > now || pass.EndsAt <= now ||
            !await EligibleUnits(pass.HostId, now, pass.EndsAt, VisitDate(now)).ContainsAsync(pass.UnitId, ct)) { throw GateUnavailable(); }
    }

    private async Task<string> GateCodeHashAsync(string code, CancellationToken ct)
    {
        var key = await database.VisitorCodeKeys.AsNoTracking().Select(x => x.ProtectedKey).SingleOrDefaultAsync(ct) ?? throw GateUnavailable();
        return Convert.ToHexStringLower(HMACSHA256.HashData(DecodeCodeKey(key), Encoding.ASCII.GetBytes(code)));
    }

    private static (string Key, bool Fallback) ParseGateCredential(string? credential)
    {
        if (credential is { Length: 6 } && credential.All(char.IsAsciiDigit)) { return (credential, true); }
        if (credential is not { Length: 22 } || !credential.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) { throw InvalidGateCredential(); }
        return (Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(credential))), false);
    }

    private static AdministrationException InvalidGateCredential() => new("gate.invalid_credential");
    private static AdministrationException GateUnavailable() => new("gate.pass_unavailable", AdministrationError.Conflict);
    private static AdministrationException ExitUnavailable() => new("gate.exit_unavailable", AdministrationError.Conflict);
    private static DateTimeOffset GateTimestamp(DateTimeOffset now) => new(now.UtcTicks - now.UtcTicks % 10, TimeSpan.Zero);
}
