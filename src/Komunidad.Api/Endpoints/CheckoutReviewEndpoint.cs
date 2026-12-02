using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class CheckoutReviewEndpoint
{
    private static readonly string[] MethodOrder = ["qrph", "gcash", "paymaya", "card"];

    internal static async Task<IResult> ReadAsync(Guid unitId, long? amountCentavos, HttpContext context,
        UnitAccessAdministration service, IConfiguration configuration, AssociationHosts hosts, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var balance = await service.ReadCheckoutBalanceAsync(unitId, ct);
        var amount = amountCentavos ?? balance.BalanceCentavos;
        if (amountCentavos is not null && (amount <= 0 || amount > balance.BalanceCentavos))
        {
            return ApiErrors.Problem(400, "checkout.invalid_amount");
        }
        var tenantId = context.Features.Get<VerifiedTenant>()!.Scope.TenantId!.Value;
        var policy = configuration.GetSection($"CheckoutReview:Associations:{tenantId:D}");
        return Results.Ok(BuildReview(balance, amount, policy) with
        {
            SandboxAvailable = PayMongoSandboxSettings.Load(configuration, hosts, tenantId) is not null
        });
    }

    internal static async Task<IResult> StartAsync(Guid unitId, StartSandboxCheckout request, HttpContext context,
        UnitAccessAdministration service, IConfiguration configuration, AssociationHosts hosts, PayMongoSandboxClient provider,
        CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (request.Id == Guid.Empty || request.Method != "qrph" || request.AmountCentavos <= 0 ||
            request.FeeCentavos < 0 || request.AmountCentavos > BillingRun.MaxTotalCentavos - request.FeeCentavos ||
            request.FeeScheduleVersion?.Length > 120)
        {
            return ApiErrors.Problem(400, "checkout.invalid_quote");
        }
        if (request.AmountCentavos + request.FeeCentavos < 100)
        {
            return ApiErrors.Problem(400, "checkout.qrph_minimum");
        }
        var tenant = context.Features.Get<VerifiedTenant>()!.Scope.TenantId!.Value;
        var settings = PayMongoSandboxSettings.Load(configuration, hosts, tenant);
        if (settings is null) { return ApiErrors.Problem(409, "checkout.sandbox_unavailable"); }
        var policy = configuration.GetSection($"CheckoutReview:Associations:{tenant:D}");
        var (existing, created) = await service.PrepareSandboxCheckoutAsync(unitId, request, balance =>
        {
            var review = BuildReview(balance, request.AmountCentavos, policy);
            return review.FeeScheduleVersion == request.FeeScheduleVersion
                ? review.Methods.SingleOrDefault(method => method.Method == "qrph")
                : null;
        }, ct);
        if (!created) { return Results.Ok(existing); }

        // The accepted attempt is committed before making the external request.
        using var providerTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(13));
        var session = await provider.CreateAsync(settings, tenant, unitId, request, providerTimeout.Token);
        using var writeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        return Results.Ok(await service.RecordSandboxSessionAsync(unitId, request.Id, session?.Id, session?.Url, writeTimeout.Token));
    }

    internal static async Task<IResult> StatusAsync(Guid unitId, Guid id, HttpContext context,
        UnitAccessAdministration service, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(await service.ReadSandboxCheckoutAsync(unitId, id, ct));
    }

    private static CheckoutReview BuildReview(CheckoutReviewBalance balance, long amount, IConfiguration policy)
    {
        var version = policy["FeeScheduleVersion"];
        var methods = new List<CheckoutMethodQuote>();
        if (amount > 0)
        {
            foreach (var method in MethodOrder)
            {
                var rule = policy.GetSection("Methods:" + method);
                if (!bool.TryParse(rule["Enabled"], out var enabled) || !enabled) { continue; }
                if (!balance.PayerFeesEnabled)
                {
                    methods.Add(new CheckoutMethodQuote(method, 0, amount));
                }
                else if (method != "card" && !string.IsNullOrWhiteSpace(version) &&
                    ReadFee(rule.GetSection("FeeBands"), amount) is { } fee)
                {
                    methods.Add(new CheckoutMethodQuote(method, fee, amount + fee));
                }
            }
        }
        return new CheckoutReview(balance.Association, balance.UnitCode, balance.AsOf, balance.BalanceCentavos, amount,
            balance.PayerFeesEnabled ? version : null, methods);
    }

    private static long? ReadFee(IConfiguration bands, long amount)
    {
        long? match = null;
        foreach (var band in bands.GetChildren())
        {
            if (!long.TryParse(band["MinCentavos"], out var min) || !long.TryParse(band["MaxCentavos"], out var max) ||
                !long.TryParse(band["FeeCentavos"], out var fee) || min <= 0 || max < min || max > BillingRun.MaxTotalCentavos ||
                fee < 0 || fee > BillingRun.MaxTotalCentavos - max) { return null; }
            if (amount < min || amount > max) { continue; }
            if (match is not null) { return null; }
            match = fee;
        }
        return match;
    }
}
