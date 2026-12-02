using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Komunidad.Api;
using Komunidad.Api.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Komunidad.IntegrationTests;

[Collection("PostgreSQL")]
public sealed class HostingTests(PostgresFixture database)
{
    [Fact]
    public async Task ReadinessRequiresTheRuntimeDatabaseAndLivenessDoesNot()
    {
        await using var configured = new AuthApplication(database);
        using var browser = configured.Browser();
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/health/ready")).StatusCode);

        await using var unconfigured = new ProxyApplication(new Dictionary<string, string?>());
        using var noDatabase = unconfigured.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.OK, (await noDatabase.GetAsync("/health/live")).StatusCode);
        using var readiness = await noDatabase.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readiness.StatusCode);
        Assert.Equal("Unhealthy", await readiness.Content.ReadAsStringAsync());

        var wrongRole = await new DatabaseReadiness(database.MigratorConnectionString).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Unhealthy, wrongRole.Status);
    }

    [Fact]
    public async Task ProxyHeadersAreAcceptedOnlyFromKnownPeersAndCannotOverrideHost()
    {
        await using var app = new ProxyApplication(new Dictionary<string, string?>
        {
            ["AllowedHosts"] = "app.example.test",
            ["ReverseProxy:KnownProxies:0"] = "192.0.2.10",
        });
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://app.example.test"), AllowAutoRedirect = false
        });

        using var trusted = await SendProbeAsync(client, "192.0.2.10", "app.example.test");
        Assert.Equal(HttpStatusCode.OK, trusted.StatusCode);
        Assert.Equal("203.0.113.24", Assert.Single(trusted.Headers.GetValues("Test-Remote-IP")));
        Assert.Equal("app.example.test", Assert.Single(trusted.Headers.GetValues("Test-Host")));
        using var untrusted = await SendProbeAsync(client, "192.0.2.11", "app.example.test");
        Assert.Equal(HttpStatusCode.TemporaryRedirect, untrusted.StatusCode);
        Assert.Equal("https://app.example.test/health/live", untrusted.Headers.Location?.ToString());
        using var invalidHost = await SendProbeAsync(client, "192.0.2.10", "other.example.test");
        Assert.Equal(HttpStatusCode.BadRequest, invalidHost.StatusCode);
    }

    [Fact]
    public async Task ProductionKeyRingIsEncryptedAndCanBeReopenedByAnotherHost()
    {
        var temporary = Directory.CreateTempSubdirectory("komunidad-key-test-");
        var keyDir = temporary.CreateSubdirectory("keys");
        var certificatePath = Path.Combine(temporary.FullName, "encryption.pfx");
        const string certificatePassword = "Synthetic-pfx-password";
        try
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=Komunidad Test Key Encryption", rsa, HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
            File.WriteAllBytes(certificatePath, certificate.Export(X509ContentType.Pfx, certificatePassword));

            WebApplicationBuilder Configuration()
            {
                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    EnvironmentName = Environments.Production,
                    Args = []
                });
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["DataProtection:KeyPath"] = keyDir.FullName,
                    ["DataProtection:CertificatePath"] = certificatePath,
                    ["DataProtection:CertificatePassword"] = certificatePassword
                });
                builder.AddKomunidadKeyProtection();
                return builder;
            }

            string protectedValue;
            await using (var first = Configuration().Build())
            {
                protectedValue = first.Services.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("test").Protect("synthetic secret");
            }

            var keyFile = Assert.Single(keyDir.GetFiles("key-*.xml"));
            Assert.Contains(XDocument.Load(keyFile.FullName).Descendants(), x => x.Name.LocalName == "encryptedSecret");
            await using var second = Configuration().Build();
            Assert.Equal("synthetic secret", second.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("test").Unprotect(protectedValue));
        }
        finally
        {
            foreach (var file in keyDir.GetFiles()) { file.Delete(); }
            keyDir.Delete();
            File.Delete(certificatePath);
            temporary.Delete();
        }
    }

    private static async Task<HttpResponseMessage> SendProbeAsync(HttpClient client, string peer, string host)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Host = host;
        request.Headers.Add("Test-Peer", peer);
        request.Headers.Add("X-Forwarded-For", "203.0.113.24");
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-Host", "injected.example.test");
        return await client.SendAsync(request);
    }

    private sealed class ProxyApplication(Dictionary<string, string?> values) : WebApplicationFactory<Program>
    {
        protected override IHost CreateHost(IHostBuilder builder)
        {
            values["ConnectionStrings:Komunidad"] = "";
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(values));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, TestPeer>());
        }
    }

    private sealed class TestPeer : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, handler) =>
            {
                if (IPAddress.TryParse(context.Request.Headers["Test-Peer"], out var peer))
                {
                    context.Connection.RemoteIpAddress = peer;
                    context.Response.OnStarting(() =>
                    {
                        context.Response.Headers["Test-Remote-IP"] = context.Connection.RemoteIpAddress?.ToString();
                        context.Response.Headers["Test-Host"] = context.Request.Host.Host;
                        return Task.CompletedTask;
                    });
                }
                await handler(context);
            });
            next(app);
        };
    }
}
