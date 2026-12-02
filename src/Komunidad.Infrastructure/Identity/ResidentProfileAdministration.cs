using System.Data;
using System.Security.Cryptography;
using System.Text;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class PrivacyRequestAdministration
{
    public async Task<ResidentProfile> ReadProfileAsync(CancellationToken ct)
    {
        await using var snapshot = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var (user, roles) = await RequireAccessAsync(review: false, now, ct);
        var account = await database.Database.SqlQuery<ProfileAccount>($"""
            SELECT "UserName" AS "AccountName", CASE WHEN "PhoneNumberConfirmed" THEN "PhoneNumber" END AS "Mobile"
            FROM identity."AspNetUsers" WHERE "Id" = {user}
            """).SingleOrDefaultAsync(ct) ?? throw Denied();
        var unitRoles = await new SettingsResolver(database).GrantingRolesAsync(roles, RolePermissions.UnitRead, now, ct);
        var ownerIds = UnitBillingAccess.OwnerGrants(database, user, now).Select(grant => grant.UnitId);
        var residentIds = UnitBillingAccess.LinkedTenantTerms(database, user, now).Select(term => term.UnitId);
        var owner = unitRoles.Contains(AssociationRole.Owner);
        var resident = unitRoles.Contains(AssociationRole.Resident);
        var codes = await database.Units.AsNoTracking().Where(unit =>
                (owner && ownerIds.Contains(unit.Id)) || (resident && residentIds.Contains(unit.Id)))
            .OrderBy(unit => unit.Code).Select(unit => unit.Code).ToListAsync(ct);
        var email = await database.BillingContacts.AsNoTracking().Where(contact => contact.UserId == user)
            .Select(contact => contact.VerifiedEmail).SingleOrDefaultAsync(ct);
        var digits = string.Concat((account.Mobile ?? "").Where(char.IsAsciiDigit));
        return new ResidentProfile(account.AccountName, codes, digits.Length > 4 ? $"••• {digits[^4..]}" : null,
            MaskEmail(email), await ReadConsentAsync(user, ct), await ReadMobileAsync(user, now, ct));
    }

    public async Task SaveConsentAsync(SaveResidentConsent request, CancellationToken ct)
    {
        if (request.CommunityUpdates is not { } enabled) { throw new AdministrationException("resident_profile.invalid_consent"); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var user = await RequireAsync(review: false, clock.GetUtcNow(), ct);
        var consent = await database.ResidentConsents.SingleOrDefaultAsync(row => row.UserId == user, ct);
        if (consent is null)
        {
            if (!enabled) { return; }
            database.ResidentConsents.Add(new ResidentConsent(database.CurrentTenantId!.Value, user));
        }
        else
        {
            if (consent.CommunityUpdates == enabled) { return; }
            consent.SetCommunityUpdates(enabled);
        }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private Task<bool> ReadConsentAsync(Guid user, CancellationToken ct) => database.ResidentConsents.AsNoTracking()
        .AnyAsync(row => row.UserId == user && row.CommunityUpdates, ct);

    private string? MaskEmail(string? encryptedEmail)
    {
        if (encryptedEmail is null) { return null; }
        try
        {
            var email = BillingContactProtection.CreateProtector(protection, database.CurrentTenantId!.Value).Unprotect(encryptedEmail);
            var at = email.LastIndexOf('@');
            if (at <= 0) { return null; }
            var initial = email.EnumerateRunes().First();
            return $"{(at > initial.Utf16SequenceLength ? initial.ToString() : "")}•••{email[at..]}";
        }
        catch (CryptographicException) { return null; }
    }

    private sealed record ProfileAccount(string AccountName, string? Mobile);
}
