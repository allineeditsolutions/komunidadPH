using System.Security.Cryptography;
using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<(bool Verified, bool Pending)> ReadBillingContactAsync(CancellationToken ct)
    {
        var user = actor.UserId ?? throw Denied();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var contact = await database.BillingContacts.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == user, ct);
        return (contact?.VerifiedEmail != null, contact?.ExpiresAt > clock.GetUtcNow());
    }

    public async Task SaveBillingChallengeAsync(string encryptedEmail, string hash, CancellationToken ct)
    {
        var user = actor.UserId ?? throw Denied();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var contact = await database.BillingContacts.SingleOrDefaultAsync(x => x.UserId == user, ct);
        if (contact is null)
        {
            contact = new BillingContact(database.CurrentTenantId!.Value, user);
            database.BillingContacts.Add(contact);
        }
        contact.RequestVerification(encryptedEmail, hash, clock.GetUtcNow().AddMinutes(15));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task UpdateBillingContactAsync(byte[]? codeHash, CancellationToken ct)
    {
        var user = actor.UserId ?? throw Denied();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var contact = await database.BillingContacts.SingleOrDefaultAsync(x => x.UserId == user, ct);
        if (codeHash is not null)
        {
            if (contact?.CodeHash is not { } saved || contact.ExpiresAt <= clock.GetUtcNow() ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(saved), codeHash))
            {
                throw new AdministrationException("billing_contact.invalid_code");
            }
            contact.Confirm();
        }
        else
        {
            contact?.Remove();
        }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<(string Status, string? EncryptedEmail)> ClaimDepositEmailAsync(Guid depositId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        if (!actor.CompletedMfa || actor.UserId is not { } reviewer ||
            !(await AdministrationGuard.ActiveRolesAsync(database, reviewer, now, ct))
                .Any(role => RolePermissions.Grants(role, RolePermissions.BankDepositsReview))) { throw Denied(); }
        var existing = await database.DepositDecisionEmails.AsNoTracking().SingleOrDefaultAsync(x => x.DepositId == depositId, ct);
        if (existing is not null) { return (existing.Submitted == true ? "Submitted" : "Unconfirmed", null); }
        if (!await database.BankDepositDecisions.AnyAsync(x => x.DepositId == depositId, ct))
        {
            throw new AdministrationException("deposit.decision_required", AdministrationError.Conflict);
        }
        var deposit = await database.BankDeposits.Where(x => x.Id == depositId)
            .Select(x => new { x.SubmittedBy, x.UnitId }).SingleAsync(ct);
        var roles = await AdministrationGuard.ActiveRolesAsync(database, deposit.SubmittedBy, now, ct);
        var allowed = await settings.GrantingRolesAsync(roles, RolePermissions.UnitRead, now, ct);
        var eligible = (allowed.Contains(AssociationRole.Owner) &&
                await UnitBillingAccess.OwnerGrants(database, deposit.SubmittedBy, now).AnyAsync(x => x.UnitId == deposit.UnitId, ct)) ||
            (allowed.Contains(AssociationRole.Resident) &&
                await UnitBillingAccess.BillToTerms(database, deposit.SubmittedBy, now).AnyAsync(x => x.UnitId == deposit.UnitId, ct));
        if (!eligible) { return ("NoRecipient", null); }
        var email = await database.BillingContacts.Where(x => x.UserId == deposit.SubmittedBy).Select(x => x.VerifiedEmail).SingleOrDefaultAsync(ct);
        if (email is null) { return ("NoRecipient", null); }
        database.DepositDecisionEmails.Add(new DepositDecisionEmail(database.CurrentTenantId!.Value, depositId, reviewer, now));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ("Claimed", email);
    }

    public async Task CompleteDepositEmailAsync(Guid depositId, bool submitted, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var attempt = await database.DepositDecisionEmails.SingleAsync(x => x.DepositId == depositId && x.RequestedBy == actor.UserId, ct);
        attempt.Complete(submitted);
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
