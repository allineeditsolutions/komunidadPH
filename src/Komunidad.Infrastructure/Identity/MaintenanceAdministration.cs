using System.Data;
using System.Security.Cryptography;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Komunidad.Infrastructure.Identity;

public sealed class MaintenanceAdministration(KomunidadDbContext database, AdministrationActor actor,
    TimeProvider clock, IDataProtectionProvider protection)
{
    public async Task<MaintenancePage> ListAsync(bool review, bool openOnly, long? before, CancellationToken ct)
    {
        if (before is <= 0) { throw new AdministrationException("membership.invalid_cursor"); }
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var (user, roles) = await RequireAsync(review, now, ct);
        const int limit = 25;
        var rows = await (from request in database.MaintenanceRequests.AsNoTracking()
                          join unit in database.Units.AsNoTracking()
                              on new { request.TenantId, Id = request.UnitId } equals new { unit.TenantId, unit.Id }
                          where (review || request.RequestedBy == user) &&
                              (!openOnly || request.Status != MaintenanceStatus.Resolved) &&
                              (before == null || request.Sequence < before)
                          orderby request.Sequence descending
                          select new { request.Id, request.Sequence, unit.Code, request.Category, request.ProtectedTitle,
                              request.ProtectedDetails, request.RequestedAt, request.Status, request.AssigneeId, request.VendorId,
                              request.AssignedVendorName,
                              HasPhoto = request.PhotoType != null, request.Revision })
            .Take(limit + 1).ToListAsync(ct);
        var units = review ? [] : await EligibleUnits(user, roles, now).OrderBy(x => x.Code)
            .Select(x => new MaintenanceChoice(x.Id, x.Code)).ToListAsync(ct);
        var activeStaff = review ? await ActiveStaff(now).Select(x => x.UserId).Distinct().ToListAsync(ct) : [];
        var assignedStaff = rows.Take(limit).Where(x => x.AssigneeId.HasValue).Select(x => x.AssigneeId!.Value);
        var visibleStaff = review ? activeStaff.Concat(assignedStaff).Distinct().ToArray() : [];
        var accounts = visibleStaff.Length == 0 ? [] : await database.Database.SqlQuery<MaintenanceChoice>($"""
            SELECT "Id", coalesce("UserName", "Id"::text) AS "Label"
            FROM identity."AspNetUsers" WHERE "Id" = ANY({visibleStaff})
            """).ToListAsync(ct);
        var names = accounts.ToDictionary(x => x.Id, x => x.Label);
        var activeStaffIds = activeStaff.ToHashSet();
        var staff = accounts.Where(x => activeStaffIds.Contains(x.Id))
            .OrderBy(x => x.Label, StringComparer.OrdinalIgnoreCase).ToList();
        var vendors = review ? await database.Database.SqlQuery<MaintenanceChoice>($"""
            SELECT v.id AS "Id", v.name AS "Label" FROM komunidad.service_vendors v
            WHERE v.tenant_id = {database.CurrentTenantId} AND komunidad.vendor_eligible(v.active, v.documents)
            ORDER BY v.name, v.id
            """).ToListAsync(ct) : [];
        var items = rows.Take(limit).Select(x =>
        {
            var label = x.AssigneeId is { } id
                ? review ? names.GetValueOrDefault(id, "Staff account") : "Association staff"
                : x.AssignedVendorName;
            return new MaintenanceItem(x.Id, x.Code, x.Category, Open(x.Id, "title", x.ProtectedTitle),
                x.ProtectedDetails is null ? null : Open(x.Id, "details", x.ProtectedDetails),
                x.RequestedAt, x.Status.ToString(), review ? x.AssigneeId : null, label, x.HasPhoto, x.Revision,
                review ? x.VendorId : null);
        }).ToList();
        return new MaintenancePage(items, rows.Count > limit ? rows[limit - 1].Sequence : null, units, staff, vendors);
    }

    public async Task SubmitAsync(SubmitMaintenanceRequest request, CancellationToken ct)
    {
        var title = request.Title?.Trim();
        var details = request.Details?.ReplaceLineEndings("\n").Trim();
        if (request.Id == Guid.Empty || request.UnitId == Guid.Empty || request.Category is null ||
            !MaintenanceRequest.Categories.Contains(request.Category) ||
            title is not { Length: > 0 and <= 140 } || title.Any(char.IsControl) ||
            (details is not null && (details.Length > 1000 || details.Any(ch => char.IsControl(ch) && ch is not ('\n' or '\t')))))
        {
            throw new AdministrationException("maintenance.invalid");
        }
        if (details?.Length == 0) { details = null; }
        var photoType = request.Photo is null ? null : ReadPhotoType(request.Photo);
        var digest = request.Photo is null ? null : Convert.ToHexStringLower(SHA256.HashData(request.Photo));
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var (user, roles) = await RequireAsync(false, now, ct);
        var existing = await database.MaintenanceRequests.AsNoTracking().Where(x => x.Id == request.Id && x.RequestedBy == user)
            .Select(x => new { x.UnitId, x.Category, x.ProtectedTitle, x.ProtectedDetails, x.PhotoSha256 }).SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            if (existing.UnitId == request.UnitId && existing.Category == request.Category && existing.PhotoSha256 == digest &&
                title == Open(request.Id, "title", existing.ProtectedTitle) &&
                details == (existing.ProtectedDetails is null ? null : Open(request.Id, "details", existing.ProtectedDetails))) { return; }
            throw Conflict();
        }
        if (!await EligibleUnits(user, roles, now).AnyAsync(x => x.Id == request.UnitId, ct))
        {
            throw new AdministrationException("maintenance.unit_access_required", AdministrationError.Forbidden);
        }

        database.MaintenanceRequests.Add(new MaintenanceRequest(database.CurrentTenantId!.Value, request.Id, request.UnitId,
            user, now, request.Category, Protect(request.Id, "title").Protect(title),
            details is null ? null : Protect(request.Id, "details").Protect(details),
            request.Photo is null ? null : Protect(request.Id, "photo").Protect(request.Photo), photoType, digest));
        try
        {
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is Npgsql.PostgresException
            { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation }) { throw Conflict(); }
    }

    public async Task UpdateAsync(Guid id, UpdateMaintenanceRequest request, CancellationToken ct)
    {
        if (request.Revision is not >= 0 || request.AssigneeId == Guid.Empty || request.VendorId == Guid.Empty ||
            (request.AssigneeId.HasValue && request.VendorId.HasValue) ||
            !Enum.TryParse<MaintenanceStatus>(request.Status, out var status) || request.Status != status.ToString())
        {
            throw new AdministrationException("maintenance.invalid");
        }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        await RequireAsync(true, now, ct);
        var query = database.MaintenanceRequests.Where(x => x.Id == id);
        var current = await query.Select(x => new { x.Status, x.AssigneeId, x.VendorId, x.AssignedVendorName, x.Revision })
            .SingleOrDefaultAsync(ct) ?? throw Missing();
        if (current.Revision != request.Revision && current.Revision - 1 != request.Revision) { throw Conflict(); }
        if (current.Status == status && current.AssigneeId == request.AssigneeId && current.VendorId == request.VendorId) { return; }
        if (current.Revision != request.Revision || current.Status == MaintenanceStatus.Resolved ||
            (status != current.Status && (int)status != (int)current.Status + 1)) { throw Conflict(); }
        if (request.AssigneeId is { } assignee && assignee != current.AssigneeId &&
            !await ActiveStaff(now).AnyAsync(x => x.UserId == assignee, ct))
        {
            throw new AdministrationException("maintenance.invalid_assignee");
        }
        var vendorName = current.AssignedVendorName;
        if (current.VendorId != request.VendorId)
        {
            vendorName = request.VendorId is { } vendor ? await database.Database.SqlQuery<string>($"""
                SELECT v.name AS "Value" FROM komunidad.service_vendors v
                WHERE v.tenant_id = {database.CurrentTenantId} AND v.id = {vendor}
                    AND komunidad.vendor_eligible(v.active, v.documents)
                """).SingleOrDefaultAsync(ct) : null;
            if (request.VendorId.HasValue && vendorName is null)
            {
                throw IneligibleVendor();
            }
        }
        int changed;
        try
        {
            changed = await query.Where(x => x.Revision == current.Revision)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, status)
                    .SetProperty(x => x.AssigneeId, request.AssigneeId).SetProperty(x => x.UpdatedAt, now)
                    .SetProperty(x => x.VendorId, request.VendorId).SetProperty(x => x.AssignedVendorName, vendorName)
                    .SetProperty(x => x.Revision, x => x.Revision + 1), ct);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.CheckViolation &&
            error.ConstraintName == "ck_maintenance_vendor_eligible") { throw IneligibleVendor(); }
        if (changed == 0) { throw Conflict(); }
        await transaction.CommitAsync(ct);
    }

    public async Task<MaintenancePhoto> ReadPhotoAsync(Guid id, bool review, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var (user, _) = await RequireAsync(review, clock.GetUtcNow(), ct);
        var photo = await database.MaintenanceRequests.AsNoTracking()
            .Where(x => x.Id == id && (review || x.RequestedBy == user) && x.PhotoType != null)
            .Select(x => new { x.ProtectedPhoto, x.PhotoType }).SingleOrDefaultAsync(ct) ?? throw Missing();
        try { return new MaintenancePhoto(Protect(id, "photo").Unprotect(photo.ProtectedPhoto!), photo.PhotoType!); }
        catch (CryptographicException) { throw Unavailable(); }
    }

    private IQueryable<Unit> EligibleUnits(Guid user, List<AssociationRole> roles, DateTimeOffset now)
    {
        var owners = UnitBillingAccess.OwnerGrants(database, user, now).Select(x => x.UnitId);
        var residents = UnitBillingAccess.LinkedTenantTerms(database, user, now).Select(x => x.UnitId);
        var owner = roles.Contains(AssociationRole.Owner);
        var resident = roles.Contains(AssociationRole.Resident);
        return database.Units.AsNoTracking().Where(x => (owner && owners.Contains(x.Id)) || (resident && residents.Contains(x.Id)));
    }

    private IQueryable<Membership> ActiveStaff(DateTimeOffset now) => database.Memberships.AsNoTracking()
        .Where(x => !x.IsRevoked && x.StartsAt <= now && (x.EndsAt == null || x.EndsAt > now) &&
            (x.Role == AssociationRole.AssociationAdmin || x.Role == AssociationRole.PropertyManager ||
             x.Role == AssociationRole.BuildingAdministrator || x.Role == AssociationRole.AdminStaff));

    private async Task<(Guid User, List<AssociationRole> Roles)> RequireAsync(bool review, DateTimeOffset now, CancellationToken ct)
    {
        var user = actor.UserId ?? throw Denied();
        var roles = await AdministrationGuard.ActiveRolesAsync(database, user, now, ct);
        if ((!actor.CompletedMfa && roles.Any(RolePermissions.RequiresMfa)) ||
            !roles.Any(role => RolePermissions.Grants(role, review ? RolePermissions.MaintenanceReview : RolePermissions.MaintenanceSelf)))
        {
            throw Denied();
        }
        return (user, roles);
    }

    private static string ReadPhotoType(byte[] photo)
    {
        var bytes = photo.AsSpan();
        if (bytes.Length <= MaintenanceRequest.MaxPhotoBytes)
        {
            if (bytes.Length >= 24 && bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) { return "image/png"; }
            if (bytes.Length >= 4 && bytes.StartsWith(new byte[] { 255, 216, 255 }) &&
                bytes.EndsWith(new byte[] { 255, 217 })) { return "image/jpeg"; }
        }
        throw new AdministrationException("maintenance.invalid_photo");
    }

    private IDataProtector Protect(Guid id, string purpose) => protection.CreateProtector("KomunidadPH.Maintenance.v1")
        .CreateProtector(database.CurrentTenantId!.Value.ToString("D")).CreateProtector(id.ToString("D")).CreateProtector(purpose);

    private string Open(Guid id, string purpose, string ciphertext)
    {
        try { return Protect(id, purpose).Unprotect(ciphertext); }
        catch (CryptographicException) { throw Unavailable(); }
    }

    private static AdministrationException Missing() => new("maintenance.not_found", AdministrationError.NotFound);
    private static AdministrationException Conflict() => new("maintenance.conflict", AdministrationError.Conflict);
    private static AdministrationException IneligibleVendor() => new("maintenance.vendor_ineligible", AdministrationError.Conflict);
    private static AdministrationException Denied() => new("tenant.access_denied", AdministrationError.Forbidden);
    private static AdministrationException Unavailable() => new("maintenance.unavailable", AdministrationError.Unavailable);
}
