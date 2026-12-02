using Komunidad.Api.Endpoints;
using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Infrastructure.Audit;
using Komunidad.Infrastructure.Identity;
using Komunidad.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Api;

public sealed class ComplianceReminderDelivery(DbContextOptions<KomunidadDbContext> options, TimeProvider clock,
    IConfiguration configuration, AssociationHosts hosts, IDataProtectionProvider protection, IInvitationMailTransport transport)
{
    public async Task<int> RunTenantAsync(Guid tenant, CancellationToken ct)
    {
        if (!InvitationEmail.TryRelaySettings(configuration, out var origin, out var from) || hosts.Find(origin!.IdnHost) is not null)
        {
            return 0;
        }
        await using var context = new KomunidadDbContext(options, new TenantScope(tenant));
        var reminders = new ComplianceReminderAdministration(context, clock);
        var claims = await reminders.ClaimAsync(ct);
        var link = new UriBuilder(new Uri(origin!, "/onboarding/")) { Query = $"association={tenant:D}" }.Uri;
        var protector = BillingEmail.ContactProtector(protection, tenant);
        foreach (var claim in claims)
        {
            ct.ThrowIfCancellationRequested();
            var email = await reminders.ReadRecipientAsync(claim, ct);
            var submitted = email is not null && await BillingEmail.SendNoticeAsync(protector, email, from!,
                "A KomunidadPH compliance deadline is approaching",
                $"Sign in to KomunidadPH and open Compliance calendar to review your association’s deadlines.\n\n{link}",
                transport, ct);
            using var completionLimit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await reminders.CompleteAsync(claim, submitted, completionLimit.Token);
        }
        return claims.Count;
    }
}

internal sealed class ComplianceReminderScheduler(IServiceScopeFactory scopes, AuditVerificationHistory directory,
    IConfiguration configuration, AssociationHosts hosts, TimeProvider clock, ILogger<ComplianceReminderScheduler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!InvitationEmail.TryRelaySettings(configuration, out var origin, out _) || hosts.Find(origin!.IdnHost) is not null)
        {
            logger.LogWarning("Compliance reminders require SMTP settings and a shared HTTPS public origin.");
            return;
        }
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15), clock);
        try
        {
            do
            {
                try
                {
                    var tenants = await directory.ListAssociationIdsAsync(stoppingToken);
                    await using var scope = scopes.CreateAsyncScope();
                    var delivery = scope.ServiceProvider.GetRequiredService<ComplianceReminderDelivery>();
                    foreach (var tenant in tenants)
                    {
                        try { await delivery.RunTenantAsync(tenant, stoppingToken); }
                        catch (Exception error) when (error is not OperationCanceledException)
                        {
                            logger.LogError("Compliance reminders could not complete for {TenantId} ({ErrorType}).", tenant, error.GetType().Name);
                        }
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogError("Compliance reminder sweep could not complete ({ErrorType}).", error.GetType().Name);
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
