using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Komunidad.Infrastructure.Identity;

public static class ResidentMobileProtection
{
    internal static IDataProtector Create(IDataProtectionProvider protection, Guid tenant, Guid user, string purpose) =>
        protection.CreateProtector("KomunidadPH.ResidentMobile.v1").CreateProtector(tenant.ToString("D"))
            .CreateProtector(user.ToString("D")).CreateProtector(purpose);

    public static string? ReadNumber(IDataProtectionProvider protection, Guid tenant, Guid user, string ciphertext)
    {
        try { return Create(protection, tenant, user, "number").Unprotect(ciphertext); }
        catch (CryptographicException) { return null; }
    }
}
