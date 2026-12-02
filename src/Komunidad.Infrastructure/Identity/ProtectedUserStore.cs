using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed class ProtectedUserStore(
    IdentityStoreDbContext context, IdentityErrorDescriber errors, IDataProtectionProvider protection)
    : UserOnlyStore<ApplicationUser, IdentityStoreDbContext, Guid>(context, errors)
{
    private readonly IDataProtector protector = protection.CreateProtector("KomunidadPH.Identity.AuthenticatorKey.v1");

    public override Task SetAuthenticatorKeyAsync(ApplicationUser user, string key, CancellationToken cancellationToken = default)
        => base.SetAuthenticatorKeyAsync(user, protector.Protect(key), cancellationToken);

    public override async Task<string?> GetAuthenticatorKeyAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        var protectedKey = await base.GetAuthenticatorKeyAsync(user, cancellationToken);
        return protectedKey is null ? null : protector.Unprotect(protectedKey);
    }
}
