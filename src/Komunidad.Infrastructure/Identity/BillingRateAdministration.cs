using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class BillingRateAdministration(KomunidadDbContext database, AdministrationActor actor, TimeProvider clock,
    SettingsResolver settingsResolver)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(8)).DateTime);

    public async Task<BillingRatePage> ListAsync(long before, int limit, bool pendingOnly, CancellationToken ct)
    {
        AdministrationGuard.ValidateCursor(before, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var roles = await RequireAsync(RolePermissions.BillingRatesRead, ct);
        var canApprove = roles.Any(role => RolePermissions.Grants(role, RolePermissions.SettingsApprove));
        var today = Today;
        var rows = await database.BillingRates.AsNoTracking().Where(x => (before == 0 || x.Sequence < before) &&
                (!pendingOnly || x.Approved == null))
            .OrderByDescending(x => x.Sequence).Take(limit + 1).ToListAsync(ct);
        var ids = rows.Take(limit).Select(x => x.Id).ToArray();
        var hashes = await database.BillingRateResolutions.AsNoTracking().Where(x => ids.Contains(x.RateId))
            .Select(x => new { x.RateId, x.Sha256 }).ToDictionaryAsync(x => x.RateId, x => x.Sha256, ct);
        var items = rows.Take(limit).Select(x => Describe(x, today, canApprove, hashes.GetValueOrDefault(x.Id))).ToList();
        return new BillingRatePage(today, new AdministrationPage<BillingRateItem>(items,
            rows.Count > limit ? rows[limit - 1].Sequence : null));
    }

    public async Task<BillingRateItem> ProposeAsync(ProposeBillingRateRequest request, CancellationToken ct)
    {
        var target = Parse<BillingRateTarget>(request.Target);
        var basis = Parse<BillingRateBasis>(request.Basis);
        var rateClass = UnitAccessAdministration.NormalizeRateClass(request.RateClass);
        if ((basis == BillingRateBasis.PerClass && rateClass is null) ||
            (basis == BillingRateBasis.PerShare && target != BillingRateTarget.Unit))
        {
            throw new AdministrationException("billing.invalid_basis");
        }
        if (request.AmountCentavos is < 0 or > BillingRate.MaxCentavos) { throw new AdministrationException("billing.invalid_amount"); }
        if (request.EffectiveFrom < Today || request.EffectiveFrom == DateOnly.MaxValue)
        {
            throw new AdministrationException("billing.invalid_effective_date");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireAsync(RolePermissions.BillingRatesPropose, ct);
        if (await database.BillingRates.AnyAsync(x => x.Target == target && x.RateClass == rateClass &&
            x.EffectiveFrom == request.EffectiveFrom && x.Approved != false, ct))
        {
            throw new AdministrationException("billing.rate_exists", AdministrationError.Conflict);
        }
        var rate = new BillingRate(database.CurrentTenantId!.Value, target, basis, rateClass, request.AmountCentavos,
            request.EffectiveFrom, actor.UserId!.Value, clock.GetUtcNow());
        database.BillingRates.Add(rate);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Describe(rate, Today, false, null);
    }

    public async Task<BillingRateItem> DecideAsync(Guid id, byte[]? pdf, CancellationToken ct)
    {
        if (pdf is not null)
        {
            if (pdf.Length > SettingResolution.MaxBytes) { throw new AdministrationException("settings.resolution_too_large"); }
            if (pdf.Length <= 5 || !pdf.AsSpan().StartsWith("%PDF-"u8)) { throw new AdministrationException("settings.resolution_invalid"); }
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireAsync(RolePermissions.SettingsApprove, ct);
        var rate = await database.BillingRates.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new AdministrationException("billing.rate_not_found", AdministrationError.NotFound);
        if (rate.Approved.HasValue) { throw new AdministrationException("billing.rate_already_decided", AdministrationError.Conflict); }
        if (rate.ProposedBy == actor.UserId)
        {
            throw new AdministrationException("settings.independent_approval_required", AdministrationError.Forbidden);
        }
        var today = Today;
        if (pdf is not null && rate.EffectiveFrom < today) { throw new AdministrationException("billing.rate_date_passed", AdministrationError.Conflict); }
        rate.Decide(actor.UserId!.Value, clock.GetUtcNow(), approved: pdf is not null);
        await database.SaveChangesAsync(ct);
        string? hash = null;
        if (pdf is not null)
        {
            var evidence = new BillingRateResolution(rate, pdf);
            database.BillingRateResolutions.Add(evidence);
            await database.SaveChangesAsync(ct);
            hash = evidence.Sha256;
        }
        await transaction.CommitAsync(ct);
        return Describe(rate, today, false, hash);
    }

    public async Task<byte[]> ReadResolutionAsync(Guid id, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await RequireAsync(RolePermissions.BillingRatesRead, ct);
        return await database.BillingRateResolutions.AsNoTracking().Where(x => x.RateId == id)
            .Select(x => x.Content).SingleOrDefaultAsync(ct)
            ?? throw new AdministrationException("settings.resolution_not_found", AdministrationError.NotFound);
    }

    public async Task<DuesPreview> PreviewAsync(DateOnly asOf, long after, int limit, CancellationToken ct)
    {
        if (asOf == DateOnly.MinValue || asOf == DateOnly.MaxValue) { throw new AdministrationException("billing.invalid_preview_date"); }
        AdministrationGuard.ValidateCursor(after, limit);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await RequireAsync(RolePermissions.BillingRatesRead, ct);
        return await ReadDuesAsync(asOf, after, limit, ct);
    }

    private async Task<DuesPreview> ReadDuesAsync(DateOnly asOf, long after, int limit, CancellationToken ct)
    {
        var units = await database.Units.AsNoTracking().Where(x => x.Sequence > after)
            .OrderBy(x => x.Sequence).Take(limit + 1).ToListAsync(ct);
        var ids = units.Take(limit).Select(x => x.Id).ToArray();
        var developerUnits = await database.DeveloperInventoryUnits.AsNoTracking().Where(row =>
            ids.Contains(row.UnitId) && row.StartsOn <= asOf && (row.SoldOn == null || row.SoldOn > asOf))
            .Select(row => row.UnitId).ToHashSetAsync(ct);
        var spaces = (await database.BillableSpaces.AsNoTracking().Where(x => x.Active && ids.Contains(x.UnitId))
            .OrderBy(x => x.Sequence).ToListAsync(ct)).ToLookup(x => x.UnitId);
        var eligible = database.BillingRates.AsNoTracking().Where(x => x.Approved == true && x.EffectiveFrom <= asOf);
        var current = await eligible.Where(x => !eligible.Any(newer =>
            newer.Target == x.Target && newer.RateClass == x.RateClass && newer.EffectiveFrom > x.EffectiveFrom)).ToListAsync(ct);
        var rates = current.ToDictionary(x => (x.Target, x.RateClass));
        var items = units.Take(limit).Select(unit =>
        {
            var lines = new List<DuesPreviewLine> {
                Calculate(rates, BillingRateTarget.Unit, unit.DuesClass, null, unit.Code, unit.AreaSqm, unit.ShareWeight)
            };
            lines.AddRange(spaces[unit.Id].Select(space => Calculate(rates, Enum.Parse<BillingRateTarget>(space.Kind.ToString()),
                space.RateClass, space.Id, space.Code, space.AreaSqm, null)));
            var total = lines.All(x => x.AmountCentavos.HasValue) ? lines.Sum(x => (decimal)x.AmountCentavos!.Value) : (decimal?)null;
            var issue = total > BillingRate.MaxCentavos ? "billing.amount_out_of_range" : null;
            return new DuesPreviewUnit(unit.Id, unit.Sequence, unit.Code, lines, issue is null ? (long?)total : null, issue,
                developerUnits.Contains(unit.Id));
        }).ToList();
        return new DuesPreview(asOf, new AdministrationPage<DuesPreviewUnit>(items, units.Count > limit ? units[limit - 1].Sequence : null));
    }

    private static DuesPreviewLine Calculate(Dictionary<(BillingRateTarget, string?), BillingRate> rates, BillingRateTarget target,
        string? rateClass, Guid? spaceId, string code, decimal? area, decimal? share)
    {
        var rate = rates.GetValueOrDefault((target, rateClass)) ?? rates.GetValueOrDefault((target, null));
        if (rate is null)
        {
            return new DuesPreviewLine(spaceId, code, target.ToString(), rateClass, null, null, null, null, null, "billing.missing_rate");
        }
        var quantity = rate.Basis switch
        {
            BillingRateBasis.PerSqm => area,
            BillingRateBasis.PerShare => share,
            _ => 1m,
        };
        var amount = quantity.HasValue ? decimal.Round(quantity.Value * rate.AmountCentavos, 0, MidpointRounding.AwayFromZero) : (decimal?)null;
        var issue = quantity is null ? rate.Basis == BillingRateBasis.PerSqm ? "billing.missing_area" : "billing.missing_share"
            : amount > BillingRate.MaxCentavos ? "billing.amount_out_of_range" : null;
        return new DuesPreviewLine(spaceId, code, target.ToString(), rateClass, rate.Id, rate.Basis.ToString(),
            rate.AmountCentavos, quantity, issue is null ? (long?)amount : null, issue);
    }

    private async Task<List<AssociationRole>> RequireAsync(string permission, CancellationToken ct)
    {
        if (!actor.CompletedMfa || actor.UserId is not { } user)
        {
            throw new AdministrationException("billing.access_denied", AdministrationError.Forbidden);
        }
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, clock.GetUtcNow(), ct);
        if (!roles.Any(role => RolePermissions.Grants(role, permission)))
        {
            throw new AdministrationException("billing.access_denied", AdministrationError.Forbidden);
        }
        return roles;
    }

    private BillingRateItem Describe(BillingRate rate, DateOnly today, bool canApprove, string? hash) =>
        new(rate.Id, rate.Sequence, rate.Target.ToString(), rate.Basis.ToString(), rate.RateClass, rate.AmountCentavos, rate.EffectiveFrom,
            rate.Approved is null ? "pending" : rate.Approved == false ? "declined" : rate.EffectiveFrom > today ? "scheduled" : "approved",
            canApprove && rate.Approved is null && rate.ProposedBy != actor.UserId, hash);

    private static T Parse<T>(string? value) where T : struct, Enum =>
        Enum.TryParse<T>(value, out var parsed) && Enum.IsDefined(parsed) && value == parsed.ToString()
            ? parsed : throw new AdministrationException("billing.invalid_basis");
}
