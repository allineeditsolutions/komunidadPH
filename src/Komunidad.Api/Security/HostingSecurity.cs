using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

namespace Komunidad.Api.Security;

public static class HostingSecurity
{
    public static bool AddTrustedProxy(this WebApplicationBuilder builder, bool requireHostAllowlist)
    {
        var config = builder.Configuration;
        if (config.GetValue<bool>("FORWARDEDHEADERS_ENABLED") ||
            string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED"), "true",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Use ReverseProxy:KnownProxies in place of automatic forwarded headers.");
        }

        if (requireHostAllowlist)
        {
            var hosts = (config["AllowedHosts"] ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (hosts.Length == 0 || hosts.Any(host => Uri.CheckHostName(host) == UriHostNameType.Unknown))
            {
                throw new InvalidOperationException("Production requires explicit host names in AllowedHosts.");
            }
        }

        var proxies = config.GetSection("ReverseProxy:KnownProxies").GetChildren().Select(entry =>
        {
            if (!IPAddress.TryParse(entry.Value, out var address) || address.Equals(IPAddress.Any) ||
                address.Equals(IPAddress.IPv6Any))
            {
                throw new InvalidOperationException("ReverseProxy:KnownProxies must contain exact proxy IP addresses.");
            }
            return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        }).Distinct().ToArray();

        if (proxies.Length == 0) { return false; }

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var proxy in proxies) { options.KnownProxies.Add(proxy); }
            options.ForwardLimit = 1;
            options.RequireHeaderSymmetry = true;
        });
        var httpsPort = config.GetValue("ReverseProxy:HttpsPort", 443);
        if (httpsPort is < 1 or > 65535) { throw new InvalidOperationException("ReverseProxy:HttpsPort is invalid."); }
        builder.Services.AddHttpsRedirection(options => options.HttpsPort = httpsPort);
        return true;
    }

    public static void AddKomunidadKeyProtection(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        var requireProtectedStorage = builder.Environment.IsProduction();
        var keyPath = config["DataProtection:KeyPath"];
        var certificatePath = config["DataProtection:CertificatePath"];
        var protection = builder.Services.AddDataProtection().SetApplicationName("KomunidadPH");
        if (requireProtectedStorage && (string.IsNullOrWhiteSpace(keyPath) || !Path.IsPathFullyQualified(keyPath) ||
            !Directory.Exists(keyPath) || string.IsNullOrWhiteSpace(certificatePath)))
        {
            throw new InvalidOperationException("Production requires an existing absolute Data Protection key directory and a key encryption certificate.");
        }
        if (!string.IsNullOrWhiteSpace(keyPath))
        {
            protection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
        }
        if (!string.IsNullOrWhiteSpace(certificatePath))
        {
            X509Certificate2 certificate;
            try
            {
                certificate = X509CertificateLoader.LoadPkcs12FromFile(certificatePath,
                    config["DataProtection:CertificatePassword"], X509KeyStorageFlags.EphemeralKeySet);
            }
            catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException("The Data Protection key encryption certificate could not be loaded.");
            }
            using var rsa = certificate.GetRSAPrivateKey();
            if (rsa is null)
            {
                certificate.Dispose();
                throw new InvalidOperationException("The Data Protection certificate requires an RSA private key.");
            }
            protection.ProtectKeysWithCertificate(certificate);
        }
    }
}
