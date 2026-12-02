using System.Net;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using Komunidad.Application.Audit;
using Komunidad.Domain.Audit;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Komunidad.IntegrationTests;

[Collection("PostgreSQL")]
public sealed class AuthenticationTests(PostgresFixture database) : IAsyncLifetime
{
    private const string Password = "Synthetic-Password-29!";
    private readonly AuthApplication app = new(database);

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await app.DisposeAsync();

    private async Task<ApplicationUser> CreateUserAsync()
    {
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "synthetic-" + Guid.NewGuid().ToString("N") };
        var result = await users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(x => x.Code)));
        return user;
    }

    private async Task<Guid> GrantAsync(ApplicationUser user, AssociationRole role,
        DateTimeOffset? startsAt = null, DateTimeOffset? endsAt = null)
    {
        var tenant = Guid.NewGuid();
        await using var context = database.CreateContext(tenant);
        await using var transaction = await context.Database.BeginTransactionAsync();
        context.Associations.Add(new Association(tenant, "Synthetic association", AssociationType.Hoa));
        context.Memberships.Add(new Membership(tenant, user.Id, role,
            startsAt ?? app.Clock.Now.AddDays(-1), endsAt ?? app.Clock.Now.AddDays(30)));
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        return tenant;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body)
    {
        using var csrf = await client.GetAsync("/api/v1/auth/csrf");
        csrf.EnsureSuccessStatusCode();
        var token = (await csrf.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, ApplicationUser user, string password = Password)
        => PostAsync(client, "/api/v1/auth/login", new { username = user.UserName, password });

    [Fact]
    public async Task PasswordRecoveryReplacesCodesAndInvalidatesSessionsAndPendingMfa()
    {
        var user = await CreateUserAsync();
        using var original = app.Browser();
        var key = await EnrollMfaAsync(original, user);
        using var staleChallenge = app.Browser();
        Assert.Equal(HttpStatusCode.Accepted, (await LoginAsync(staleChallenge, user)).StatusCode);
        var replaced = await IssueRecoveryAsync(user, "password");
        var code = await IssueRecoveryAsync(user, "password");
        using var recipient = app.Browser();
        const string newPassword = "New-Synthetic-Password-74!";
        const string path = "/api/v1/auth/recovery/password";
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(recipient, path,
            new { username = user.UserName, code = replaced, password = newPassword })).StatusCode);
        using var weak = await PostAsync(recipient, path, new { username = user.UserName, code, password = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.Equal("recovery.password_policy", (await weak.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(recipient, path,
            new { username = user.UserName, code, password = newPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await original.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(staleChallenge, "/api/v1/auth/mfa/verify",
            new { code = Totp(key) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(recipient, path,
            new { username = user.UserName, code, password = newPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await LoginAsync(recipient, user, newPassword)).StatusCode);
    }

    [Fact]
    public async Task MfaRecoveryRequiresCurrentPasswordAndBlocksOfficerUntilReenrollment()
    {
        var user = await CreateUserAsync();
        var tenant = await GrantAsync(user, AssociationRole.AssociationAdmin);
        using var original = app.Browser();
        await EnrollMfaAsync(original, user);
        var code = await IssueRecoveryAsync(user, "mfa");
        using var recipient = app.Browser();
        const string path = "/api/v1/auth/recovery/mfa";
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(recipient, "/api/v1/auth/recovery/password",
            new { username = user.UserName, code, password = "Other-Synthetic-Password-74!" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(recipient, path,
            new { username = user.UserName, code, password = "Wrong-Password-74!" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(recipient, path,
            new { username = user.UserName, code, password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await original.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await recipient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(recipient, user)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recipient.GetAsync($"/api/v1/associations/{tenant}/settings")).StatusCode);
        using var setup = await PostAsync(recipient, "/api/v1/auth/mfa/setup", new { password = Password });
        setup.EnsureSuccessStatusCode();
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sharedKey").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(recipient, "/api/v1/auth/mfa/enable",
            new { code = Totp(key) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recipient.GetAsync($"/api/v1/associations/{tenant}/settings")).StatusCode);
        await using var owner = new NpgsqlConnection(database.MigratorConnectionString);
        await owner.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT payload FROM identity.security_events
            WHERE payload::jsonb->>'action' = 'recovery.mfa_completed' AND payload::jsonb->>'subjectId' = @subject
            """, owner);
        command.Parameters.AddWithValue("subject", user.Id.ToString());
        var payload = Assert.IsType<string>(await command.ExecuteScalarAsync());
        Assert.DoesNotContain(code, payload);
        Assert.DoesNotContain(Password, payload);
    }

    private static async Task<string> EnrollMfaAsync(HttpClient client, ApplicationUser user)
    {
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(client, user)).StatusCode);
        using var setup = await PostAsync(client, "/api/v1/auth/mfa/setup", new { password = Password });
        setup.EnsureSuccessStatusCode();
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sharedKey").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(client, "/api/v1/auth/mfa/enable",
            new { code = Totp(key) })).StatusCode);
        return key;
    }

    private async Task<string> IssueRecoveryAsync(ApplicationUser user, string purpose)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { typeof(Program).Assembly.Location, "issue-recovery", purpose, user.UserName! })
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment["ConnectionStrings__Komunidad"] = database.AppConnectionString;
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var error = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            Assert.True(process.ExitCode == 0, await error);
            using var response = JsonDocument.Parse(await output);
            return response.RootElement.GetProperty("code").GetString()!;
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); }
        }
    }

    [Fact]
    public async Task AnonymousRequestsAreNotRedirectedAndMutationsRequireCsrf()
    {
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync($"/api/v1/associations/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/v1/auth/login", new { username = "unknown", password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/v1/auth/logout", new { })).StatusCode);
    }

    [Fact]
    public async Task OwnerCanReadOnlyAssignedAssociationsAndCannotManageSettings()
    {
        var user = await CreateUserAsync();
        var tenantA = await GrantAsync(user, AssociationRole.Owner);
        var tenantB = await GrantAsync(user, AssociationRole.Owner);
        var stranger = await CreateUserAsync();
        var otherTenant = await GrantAsync(stranger, AssociationRole.Owner);
        using var client = app.Browser();
        using var login = await LoginAsync(client, user);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var sessionCookie = Assert.Single(login.Headers.GetValues("Set-Cookie"),
            x => x.StartsWith("__Host-Komunidad.Session=", StringComparison.Ordinal) && !x.Contains("expires=Thu, 01 Jan 1970"));
        Assert.Contains("secure", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", sessionCookie, StringComparison.OrdinalIgnoreCase);
        foreach (var tenant in new[] { tenantA, tenantB, tenantA })
        {
            using var response = await client.GetAsync($"/api/v1/associations/{tenant}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(tenant, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("tenantId").GetGuid());
        }
        using var forbidden = await client.GetAsync($"/api/v1/associations/{otherTenant}");
        using var nonexistent = await client.GetAsync($"/api/v1/associations/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, nonexistent.StatusCode);
        Assert.Equal("tenant.access_denied", (await forbidden.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync($"/api/v1/associations/{tenantA}/settings")).StatusCode);
    }

    [Fact]
    public async Task MembershipRevocationTakesEffectOnExistingSession()
    {
        var user = await CreateUserAsync();
        var tenant = await GrantAsync(user, AssociationRole.Owner);
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(client, user)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/associations/{tenant}")).StatusCode);
        await using (var context = database.CreateContext(tenant))
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            (await context.Memberships.SingleAsync()).Revoke();
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/associations/{tenant}")).StatusCode);
    }

    [Fact]
    public async Task FutureMembershipAndExactTermEndAreDenied()
    {
        var user = await CreateUserAsync();
        var now = app.Clock.Now;
        var tenant = await GrantAsync(user, AssociationRole.Owner, now.AddMinutes(1), now.AddMinutes(2));
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(client, user)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/associations/{tenant}")).StatusCode);
        app.Clock.Now = now.AddMinutes(1);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/associations/{tenant}")).StatusCode);
        app.Clock.Now = now.AddMinutes(2);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/associations/{tenant}")).StatusCode);
    }

    [Fact]
    public async Task OfficerMustEnrollAndCompleteMfaBeforeAssociationAccess()
    {
        var user = await CreateUserAsync();
        var termEnd = app.Clock.Now.AddMinutes(2);
        var tenant = await GrantAsync(user, AssociationRole.AssociationAdmin, endsAt: termEnd);
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(client, user)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/associations/{tenant}")).StatusCode);
        using var setup = await PostAsync(client, "/api/v1/auth/mfa/setup", new { password = Password });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var sharedKey = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sharedKey").GetString()!;
        await AssertProtectedKeyAsync(user, sharedKey);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await PostAsync(client, "/api/v1/auth/mfa/enable", new { code = "invalid" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await PostAsync(client, "/api/v1/auth/mfa/enable", new { code = Totp(sharedKey) })).StatusCode);
        // A second request forces security-stamp principal refresh, which must preserve completed MFA.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/associations/{tenant}/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/associations/{tenant}/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await PostAsync(client, "/api/v1/auth/mfa/setup", new { password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(client, "/api/v1/auth/logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await LoginAsync(client, user)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await PostAsync(client, "/api/v1/auth/mfa/verify", new { code = "invalid" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await PostAsync(client, "/api/v1/auth/mfa/verify", new { code = Totp(sharedKey) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/associations/{tenant}/settings")).StatusCode);
        app.Clock.Now = termEnd;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/associations/{tenant}/settings")).StatusCode);
    }

    [Fact]
    public async Task PasswordFailuresLockAccountWithoutRevealingIt()
    {
        var user = await CreateUserAsync();
        using var client = app.Browser();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, user, "Wrong-password-29!")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, user)).StatusCode);
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True(await users.IsLockedOutAsync((await users.FindByIdAsync(user.Id.ToString()))!));
    }

    [Fact]
    public async Task AuthEndpointsAreRateLimited()
    {
        using var client = app.Browser();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await PostAsync(client, "/api/v1/auth/login", new { username = "not-an-account", password = Password })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await PostAsync(client, "/api/v1/auth/login", new { username = "not-an-account", password = Password })).StatusCode);
    }

    [Fact]
    public async Task SecurityStampChangeInvalidatesExistingSession()
    {
        var user = await CreateUserAsync();
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(client, user)).StatusCode);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await users.UpdateSecurityStampAsync((await users.FindByIdAsync(user.Id.ToString()))!);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task SessionLifetimeIsAbsoluteDespiteRepeatedStampValidation()
    {
        var user = await CreateUserAsync();
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(client, user)).StatusCode);
        app.Clock.Now = app.Clock.Now.AddMinutes(20);
        using var response = await client.GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies) &&
            cookies.Any(x => x.StartsWith("__Host-Komunidad.Session=", StringComparison.Ordinal)));
        app.Clock.Now = app.Clock.Now.AddMinutes(11);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task MembershipTableEnforcesRlsEvenWithRawSql()
    {
        var user = await CreateUserAsync();
        var tenant = await GrantAsync(user, AssociationRole.Owner);
        await using var context = database.CreateContext(Guid.NewGuid());
        await using var transaction = await context.Database.BeginTransactionAsync();
        Assert.Empty(await context.Memberships.IgnoreQueryFilters().ToListAsync());
        Assert.Equal(0, await context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE komunidad.memberships SET tenant_id = {context.CurrentTenantId!.Value} WHERE tenant_id = {tenant}
            """));
        var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO komunidad.memberships (tenant_id, user_id, role, starts_at, ends_at, is_revoked)
            VALUES ({tenant}, {user.Id}, 'Guard', {app.Clock.Now}, NULL, false)
            """));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task AuditCommitteeCanReadOnlyItsAuditWithStableCursorAndCannotManageSettings()
    {
        var user = await CreateUserAsync();
        var tenant = await GrantAsync(user, AssociationRole.AuditCommittee);
        using var client = app.Browser();
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(client, user)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync($"/api/v1/associations/{tenant}/audit-events")).StatusCode);
        using var setup = await PostAsync(client, "/api/v1/auth/mfa/setup", new { password = Password });
        var key = (await setup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("sharedKey").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent,
            (await PostAsync(client, "/api/v1/auth/mfa/enable", new { code = Totp(key) })).StatusCode);
        using var response = await client.GetAsync($"/api/v1/associations/{tenant}/audit-events?limit=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var first = (await response.Content.ReadFromJsonAsync<AuditPage>())!;
        Assert.Equal(1, Assert.Single(first.Items).Sequence);
        Assert.Equal(first.Items[0].Hash, AuditHash.Compute(first.Items[0].PreviousHash, first.Items[0].CanonicalPayload));
        Assert.Equal(tenant, first.Items[0].Event.GetProperty("tenantId").GetGuid());
        Assert.Equal(1, first.NextCursor);
        var cursor = first.NextCursor;
        var seen = new List<long> { 1 };
        while (cursor is not null)
        {
            var page = (await client.GetFromJsonAsync<AuditPage>(
                $"/api/v1/associations/{tenant}/audit-events?after={cursor}&through={first.Through}&limit=1"))!;
            seen.AddRange(page.Items.Select(x => x.Sequence));
            cursor = page.NextCursor;
            Assert.True(seen.Count <= first.Through);
        }
        Assert.Equal(first.Through, seen.Count);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync($"/api/v1/associations/{Guid.NewGuid()}/audit-events")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync($"/api/v1/associations/{tenant}/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.GetAsync($"/api/v1/associations/{tenant}/audit-events?limit=101")).StatusCode);
        using var owner = app.Browser();
        var ownerUser = await CreateUserAsync();
        var ownerTenant = await GrantAsync(ownerUser, AssociationRole.Owner);
        Assert.Equal(HttpStatusCode.NoContent, (await LoginAsync(owner, ownerUser)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await owner.GetAsync($"/api/v1/associations/{ownerTenant}/audit-events")).StatusCode);
    }

    private sealed class FailingSecurityWriter : ISecurityEventWriter
    {
        public Task RecordAsync(string action, Guid? actorId, Guid? candidateTenantId, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Synthetic audit persistence failure.");
    }

    [Fact]
    public async Task AuditFailureRollsBackIdentityChangesAndDoesNotExposeUsableSessionCookie()
    {
        var user = await CreateUserAsync();
        await using var failing = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISecurityEventWriter>();
            services.AddScoped<ISecurityEventWriter, FailingSecurityWriter>();
            services.AddLogging(logging => logging.AddFilter("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", LogLevel.None));
        }));
        using var client = failing.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false
        });
        Assert.Equal(HttpStatusCode.InternalServerError, (await LoginAsync(client, user, "Wrong-password-29!")).StatusCode);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Equal(0, (await users.FindByIdAsync(user.Id.ToString()))!.AccessFailedCount);
        }
        using var login = await LoginAsync(client, user);
        Assert.Equal(HttpStatusCode.InternalServerError, login.StatusCode);
        Assert.DoesNotContain(login.Headers.TryGetValues("Set-Cookie", out var failureCookies) ? failureCookies : [],
            x => x.StartsWith("__Host-Komunidad.Session=", StringComparison.Ordinal) && !x.Contains("expires=Thu, 01 Jan 1970"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public void OfficersRequireFiniteTermsAndUnknownRolesGrantNothing()
    {
        Assert.Throws<ArgumentException>(() => new Membership(Guid.NewGuid(), Guid.NewGuid(),
            AssociationRole.Treasurer, DateTimeOffset.UtcNow, null));
        Assert.False(RolePermissions.Grants(AssociationRole.Guard, RolePermissions.TenantManage));
        Assert.False(RolePermissions.Grants(AssociationRole.Owner, "undefined.permission"));
        Assert.False(RolePermissions.Grants((AssociationRole)999, RolePermissions.AssociationRead));
    }

    private async Task AssertProtectedKeyAsync(ApplicationUser user, string expectedKey)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IdentityStoreDbContext>();
        var saved = await store.UserTokens.SingleAsync(x => x.UserId == user.Id && x.Name == "AuthenticatorKey");
        Assert.NotEqual(expectedKey, saved.Value);
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Equal(expectedKey, await manager.GetAuthenticatorKeyAsync((await manager.FindByIdAsync(user.Id.ToString()))!));
    }

    // Independent RFC 6238 test implementation, never used by the application.
    private static string Totp(string base32)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var buffer = 0;
        var bits = 0;
        var key = new List<byte>();
        foreach (var letter in base32)
        {
            buffer = (buffer << 5) | alphabet.IndexOf(letter);
            bits += 5;
            if (bits >= 8) { bits -= 8; key.Add((byte)(buffer >> bits)); }
        }
        var counter = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        if (BitConverter.IsLittleEndian) { Array.Reverse(counter); }
        var hash = HMACSHA1.HashData(key.ToArray(), counter);
        var offset = hash[^1] & 15;
        var value = ((hash[offset] & 127) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (value % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }
}
