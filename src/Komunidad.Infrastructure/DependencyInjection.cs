using Komunidad.Application.Tenancy;
using Komunidad.Infrastructure.Persistence;
using Komunidad.Infrastructure.Identity;
using Komunidad.Application.Audit;
using Komunidad.Infrastructure.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Komunidad.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddKomunidadPersistence(
        this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        // API replaces these defaults with server-verified request context; jobs set their own context.
        services.TryAddScoped<TenantScope>();
        services.TryAddScoped<AuditContext>();
        services.AddScoped<IAuditReader, AuditReader>();
        services.AddScoped<IAuditVerifier, AuditVerifier>();
        services.AddScoped<ISecurityEventWriter, SecurityEventWriter>();
        services.AddScoped<ITenantAccessRecorder, TenantAccessRecorder>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ITenantAccessService, TenantAccessService>();
        services.AddDbContext<KomunidadDbContext>(options => options.UseNpgsql(connectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "komunidad")));
        services.AddDbContext<IdentityStoreDbContext>(options => options.UseNpgsql(connectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "identity")));
        return services;
    }
}
