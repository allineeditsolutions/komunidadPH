using Microsoft.AspNetCore.DataProtection;

namespace Komunidad.Infrastructure.Identity;

public static class BillingContactProtection
{
    public static IDataProtector CreateProtector(IDataProtectionProvider protection, Guid tenant)
        => protection.CreateProtector("KomunidadPH.BillingContact.v1").CreateProtector(tenant.ToString("D"));
}
