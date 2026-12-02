using System.Text.Json;
using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class ExpenseEndpoints
{
    private const int MaxRequestBytes = ((AssociationExpense.MaxEvidenceBytes + 2) / 3 * 4) + 2048;

    internal static void MapExpenseEndpoints(this WebApplication app)
    {
        var expenses = app.MapGroup("/api/v1/associations/{tenantId:guid}/expenses")
            .RequireAuthorization().AddEndpointFilter<AdministrationErrorFilter>();
        var read = new TenantPermission(RolePermissions.ExpensesRead);
        expenses.MapGet("", async (long? before, int? limit, bool? boardQueue, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListExpensesAsync(before, limit ?? 50, boardQueue ?? false, ct))).WithMetadata(read);
        expenses.MapPost("", SubmitAsync).WithMetadata(new TenantPermission(RolePermissions.ExpensesSubmit));
        expenses.MapPost("/{id:guid}/decision", async (Guid id, DecideExpenseRequest request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.DecideExpenseAsync(id, request, ct);
            return Results.NoContent();
        }).WithMetadata(read);
        expenses.MapGet("/{id:guid}/evidence", async (Guid id, HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            var evidence = await service.ReadExpenseEvidenceAsync(id, ct);
            var extension = evidence.ContentType switch { "image/png" => "png", "image/jpeg" => "jpg", _ => "pdf" };
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(evidence.Content, evidence.ContentType, "expense-evidence." + extension);
        }).WithMetadata(read);
    }

    private static async Task<IResult> SubmitAsync(HttpRequest request, UnitAccessAdministration service, CancellationToken ct)
    {
        if (!request.HasJsonContentType()) { return ApiErrors.Problem(415, "expense.invalid_details"); }
        if (request.ContentLength > MaxRequestBytes) { return ApiErrors.Problem(413, "expense.invalid_evidence"); }
        var buffer = new byte[MaxRequestBytes + 1];
        var count = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, false, ct);
        if (count > MaxRequestBytes) { return ApiErrors.Problem(413, "expense.invalid_evidence"); }
        SubmitExpenseRequest? submission;
        try { submission = JsonSerializer.Deserialize<SubmitExpenseRequest>(buffer.AsSpan(0, count), JsonSerializerOptions.Web); }
        catch (JsonException) { return ApiErrors.Problem(400, "expense.invalid_details"); }
        if (submission is null) { return ApiErrors.Problem(400, "expense.invalid_details"); }
        await service.SubmitExpenseAsync(submission, ct);
        return Results.NoContent();
    }
}
