using System.Text;
using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

public static class UnitEndpoints
{
    public static void MapUnitEndpoints(this WebApplication app)
    {
        var units = app.MapGroup("/api/v1/associations/{tenantId:guid}/units")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var read = new TenantPermission(RolePermissions.UnitRead);
        var manage = new TenantPermission(RolePermissions.TenantManage);
        var statements = new TenantPermission(RolePermissions.UnitStatementsRead);
        var planManagement = new TenantPermission(RolePermissions.PaymentPlansManage);
        units.MapGet("/payment-plans", async (long? before, int? limit, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListPaymentPlansAsync(before, limit ?? 50, ct))).WithMetadata(planManagement);
        units.MapGet("/{unitId:guid}/payment-plan/terms", async (Guid unitId, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadPaymentPlanTermsAsync(unitId, ct))).WithMetadata(planManagement);
        units.MapPost("/{unitId:guid}/payment-plan", async (Guid unitId, OfferPaymentPlanRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.OfferPaymentPlanAsync(unitId, request, ct))).WithMetadata(planManagement);
        units.MapPost("/payment-plans/{id:guid}/withdraw", async (Guid id, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.WithdrawPaymentPlanAsync(id, ct);
            return Results.NoContent();
        }).WithMetadata(planManagement);
        units.MapGet("/{unitId:guid}/payment-plan", async (Guid unitId, UnitAccessAdministration service, CancellationToken ct) =>
        {
            var plan = await service.ReadOwnerPaymentPlanAsync(unitId, ct);
            return plan is null ? Results.NoContent() : Results.Ok(plan);
        }).WithMetadata(statements);
        units.MapPost("/{unitId:guid}/payment-plan/{id:guid}/accept", async (Guid unitId, Guid id,
            UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.AcceptPaymentPlanAsync(unitId, id, ct);
            return Results.NoContent();
        }).WithMetadata(statements);
        var disputeReview = new TenantPermission(RolePermissions.ChargeDisputesReview);
        units.MapGet("/charge-disputes", async (long? before, int? limit, bool? openOnly, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListChargeDisputesAsync(before, limit ?? 50, openOnly ?? false, ct))).WithMetadata(disputeReview);
        units.MapPost("/charge-disputes/{chargeId:guid}/decision", async (Guid chargeId, DecideChargeDisputeRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.DecideChargeDisputeAsync(chargeId, request, ct);
            return Results.NoContent();
        }).WithMetadata(disputeReview);
        units.MapPost("/{unitId:guid}/statement/charges/{chargeId:guid}/dispute", async (Guid unitId, Guid chargeId,
            FileChargeDisputeRequest request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.FileChargeDisputeAsync(unitId, chargeId, request, ct);
            return Results.NoContent();
        }).WithMetadata(statements);
        var depositReview = new TenantPermission(RolePermissions.BankDepositsReview);
        units.MapGet("/billing-contact", async (UnitAccessAdministration service, CancellationToken ct) =>
        {
            var contact = await service.ReadBillingContactAsync(ct);
            return Results.Ok(new { contact.Verified, contact.Pending });
        }).WithMetadata(statements);
        units.MapPost("/billing-contact/verify", BillingEmail.RequestAsync)
            .WithMetadata(statements).RequireRateLimiting("billing-email");
        units.MapPost("/billing-contact/confirm", BillingEmail.ConfirmAsync)
            .WithMetadata(statements).RequireRateLimiting("billing-email");
        units.MapDelete("/billing-contact", async (UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.UpdateBillingContactAsync(null, ct);
            return Results.NoContent();
        }).WithMetadata(statements);
        units.MapPost("/bank-deposits/{id:guid}/decision-email", BillingEmail.SendDecisionAsync)
            .WithMetadata(depositReview).RequireRateLimiting("billing-email");
        var depositReconciliation = new TenantPermission(RolePermissions.BankDepositsReconcile);
        units.MapPost("/bank-deposits/{id:guid}/reconcile", async (Guid id, ReconcileBankDepositRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReconcileBankDepositAsync(id, request, ct))).WithMetadata(depositReconciliation);
        units.MapPost("/bank-deposits/{id:guid}/correct", async (Guid id, CorrectBankDepositRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.CorrectBankDepositAsync(id, request, ct))).WithMetadata(depositReconciliation);
        units.MapGet("/bank-deposits", async (long? before, int? limit, bool? pendingOnly, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListBankDepositsAsync(null, before, limit ?? 50, pendingOnly ?? false, ct))).WithMetadata(depositReview);
        units.MapPost("/bank-deposits/{id:guid}/decision", async (Guid id, ReviewBankDepositRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReviewBankDepositAsync(id, request, ct))).WithMetadata(depositReview);
        units.MapGet("/bank-deposits/{id:guid}/proof", async (Guid id, HttpContext http, UnitAccessAdministration service, CancellationToken ct) =>
        {
            var proof = await service.ReadBankDepositProofAsync(id, ct);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(proof.Content, proof.ContentType);
        }).WithMetadata(depositReview);
        units.MapGet("/{unitId:guid}/bank-deposits", async (Guid unitId, long? before, int? limit, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListBankDepositsAsync(unitId, before, limit ?? 50, false, ct))).WithMetadata(statements);
        units.MapPost("/{unitId:guid}/bank-deposits", BankDepositUpload.SubmitAsync).WithMetadata(statements);
        units.MapGet("", async (long? after, int? limit, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(after ?? 0, limit ?? 50, ct))).WithMetadata(read);
        units.MapGet("/{unitId:guid}", async (Guid unitId, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadAsync(unitId, ct))).WithMetadata(read);
        units.MapGet("/statements", async (long? after, int? limit, string? search, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListStatementUnitsAsync(after ?? 0, limit ?? 50, search, ct))).WithMetadata(statements);
        var residentHome = new TenantPermission(RolePermissions.PrivacyRequestsSelf);
        units.MapGet("/{unitId:guid}/checkout/review", CheckoutReviewEndpoint.ReadAsync).WithMetadata(residentHome);
        units.MapPost("/{unitId:guid}/checkout/sandbox", CheckoutReviewEndpoint.StartAsync).WithMetadata(residentHome);
        units.MapGet("/{unitId:guid}/checkout/sandbox/{id:guid}", CheckoutReviewEndpoint.StatusAsync).WithMetadata(residentHome);
        units.MapGet("/resident-home", async (long? after, UnitAccessAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ListResidentHomeUnitsAsync(after ?? 0, ct));
        }).WithMetadata(residentHome);
        units.MapGet("/{unitId:guid}/resident-home", async (Guid unitId, UnitAccessAdministration service, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ReadResidentHomeAsync(unitId, ct));
        }).WithMetadata(residentHome);
        units.MapGet("/{unitId:guid}/statement/year-end.csv", async (Guid unitId, int? year, UnitAccessAdministration service,
            HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            var file = await service.ExportResidentYearEndAsync(unitId, year, ct);
            return Results.File(Encoding.UTF8.GetBytes("\uFEFF" + file.Csv), "text/csv; charset=utf-8", $"year-end-statement-{file.Year:D4}.csv");
        }).WithMetadata(residentHome);
        units.MapGet("/statement-deliveries", async (UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadReceivedStatementsAsync(ct))).WithMetadata(statements);
        units.MapGet("/{unitId:guid}/statement", async (Guid unitId, DateOnly? asOf, int? after, int? limit, DateTimeOffset? through,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadStatementAsync(unitId, asOf, after ?? 0, limit ?? 50, through, ct))).WithMetadata(statements);
        units.MapGet("/{unitId:guid}/penalty-preview", async (Guid unitId, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadPenaltyPreviewAsync(unitId, ct))).WithMetadata(statements);
        units.MapPost("/{unitId:guid}/statement/charges/{chargeId:guid}/reverse", async (Guid unitId, Guid chargeId,
            ReverseDuesChargeRequest request, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReverseDuesChargeAsync(unitId, chargeId, request, ct)))
            .WithMetadata(new TenantPermission(RolePermissions.DuesChargesReverse));
        units.MapPost("/{unitId:guid}/payments", async (Guid unitId, PostOfficePaymentRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.PostOfficePaymentAsync(unitId, request, ct)))
            .WithMetadata(new TenantPermission(RolePermissions.OfficePaymentsPost));
        units.MapPost("/{unitId:guid}/payments/{paymentId:guid}/reverse", async (Guid unitId, Guid paymentId,
            ReverseOfficePaymentRequest request, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReverseOfficePaymentAsync(unitId, paymentId, request, ct)))
            .WithMetadata(new TenantPermission(RolePermissions.OfficePaymentsReverse));
        units.MapPost("", async (CreateUnitRequest request, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Json(await service.CreateAsync(request, ct), statusCode: 201)).WithMetadata(manage);
        units.MapPost("/imports", (string? reviewHash, HttpRequest request, UnitAccessAdministration service, CancellationToken ct) =>
            WorkbookUpload.ReadAsync(request, async bytes => Results.Ok(await service.ImportPropertyWorkbookAsync(bytes, reviewHash, ct)), ct))
            .WithMetadata(manage);
        units.MapGet("/property-nodes", async (long? after, int? limit, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListPropertyNodesAsync(after ?? 0, limit ?? 50, ct))).WithMetadata(manage);
        units.MapPost("/property-nodes", async (CreatePropertyNodeRequest request, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Json(await service.CreatePropertyNodeAsync(request, ct), statusCode: 201)).WithMetadata(manage);
        units.MapGet("/{unitId:guid}/property", async (Guid unitId, long? after, int? limit,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadPropertyAsync(unitId, after ?? 0, limit ?? 50, ct))).WithMetadata(manage);
        units.MapPut("/{unitId:guid}/property", async (Guid unitId, SetUnitPropertyRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.SetPropertyAsync(unitId, request, ct);
            return Results.NoContent();
        }).WithMetadata(manage);
        units.MapPost("/{unitId:guid}/occupancies", async (Guid unitId, CreateOccupancyRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Json(await service.CreateOccupancyAsync(unitId, request, ct), statusCode: 201)).WithMetadata(manage);
        units.MapPut("/{unitId:guid}/occupancies/{occupancyId:guid}/end", async (Guid unitId, Guid occupancyId,
            EndOccupancyRequest request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.EndOccupancyAsync(unitId, occupancyId, request, ct);
            return Results.NoContent();
        }).WithMetadata(manage);
        units.MapPut("/{unitId:guid}/bill-to", async (Guid unitId, SetUnitBillToRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.SetBillToAsync(unitId, request, ct);
            return Results.NoContent();
        }).WithMetadata(manage);
        units.MapPut("/{unitId:guid}/occupancies/{occupancyId:guid}/resident-access", async (Guid unitId, Guid occupancyId,
            LinkResidentGrantRequest request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.LinkResidentGrantAsync(unitId, occupancyId, request, ct);
            return Results.NoContent();
        }).WithMetadata(manage);
        units.MapGet("/{unitId:guid}/billing-inputs", async (Guid unitId, long? after, int? limit,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ReadRateInputsAsync(unitId, after ?? 0, limit ?? 50, ct))).WithMetadata(manage);
        units.MapPut("/{unitId:guid}/billing-inputs", async (Guid unitId, SetUnitRateInputsRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.SetRateInputsAsync(unitId, request, ct);
            return Results.NoContent();
        }).WithMetadata(manage);
        units.MapPost("/{unitId:guid}/spaces", async (Guid unitId, CreateBillableSpaceRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Json(await service.CreateBillableSpaceAsync(unitId, request, ct), statusCode: 201)).WithMetadata(manage);
        units.MapPut("/{unitId:guid}/spaces/{spaceId:guid}", async (Guid unitId, Guid spaceId, UpdateBillableSpaceRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.UpdateBillableSpaceAsync(unitId, spaceId, request, ct))).WithMetadata(manage);
        units.MapGet("/{unitId:guid}/grants", async (Guid unitId, long? after, int? limit,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListGrantsAsync(unitId, after ?? 0, limit ?? 50, ct))).WithMetadata(manage);
        units.MapPost("/{unitId:guid}/grants", async (Guid unitId, CreateUnitGrantRequest request,
            UnitAccessAdministration service, CancellationToken ct) =>
            Results.Json(await service.GrantAsync(unitId, request, ct), statusCode: 201)).WithMetadata(manage);
        units.MapPost("/{unitId:guid}/grants/{grantId:guid}/revoke", async (Guid unitId, Guid grantId,
            UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.RevokeAsync(unitId, grantId, ct);
            return Results.NoContent();
        }).WithMetadata(manage);
    }
}
