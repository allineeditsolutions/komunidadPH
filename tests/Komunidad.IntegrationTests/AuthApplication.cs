using Komunidad.Infrastructure.Identity;
using Komunidad.Api.Endpoints;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Komunidad.IntegrationTests;

public sealed class MutableClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class AuthApplication(PostgresFixture database) : WebApplicationFactory<Program>
{
    public MutableClock Clock { get; } = new();
    public IInvitationMailTransport? MailTransport { get; init; }
    public IResidentSmsTransport? SmsTransport { get; set; }
    public HttpMessageHandler? PayMongoHandler { get; set; }
    public IReadOnlyDictionary<string, string?> HostConfiguration { get; init; } = new Dictionary<string, string?>();

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Minimal hosting reads this value before Build, so provide it in host bootstrap
        // configuration rather than the later ConfigureAppConfiguration callback.
        builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(
            new Dictionary<string, string?>(HostConfiguration) { ["ConnectionStrings:Komunidad"] = database.AppConnectionString }));
        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Logging:LogLevel:Default"] = "Warning",
                ["Privacy:NoticeVersion"] = "synthetic-v1",
                ["Privacy:NoticeText"] = "Synthetic privacy notice for integration tests only."
            }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            if (MailTransport is not null)
            {
                services.RemoveAll<IInvitationMailTransport>();
                services.AddSingleton(MailTransport);
            }
            if (SmsTransport is not null)
            {
                services.RemoveAll<IResidentSmsTransport>();
                services.AddSingleton(SmsTransport);
            }
            if (PayMongoHandler is not null)
            {
                services.AddHttpClient("PayMongoSandboxClient").ConfigurePrimaryHttpMessageHandler(() => PayMongoHandler);
            }
        });
    }

    public HttpClient Browser(string host = "localhost") => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://" + host),
        AllowAutoRedirect = false,
        HandleCookies = true
    });
}
