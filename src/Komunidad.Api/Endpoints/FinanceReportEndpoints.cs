using System.Text;
using Komunidad.Api.Security;
using Komunidad.Api.Reports;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class FinanceReportEndpoints
{
    internal static void MapFinanceReportEndpoints(this WebApplication app)
    {
        var reports = app.MapGroup("/api/v1/associations/{tenantId:guid}/finance-reports")
            .RequireAuthorization().WithMetadata(new TenantPermission(RolePermissions.FinanceReportsRead))
            .AddEndpointFilter<AdministrationErrorFilter>();
        reports.MapCertifiedMemberRosters();
        reports.MapGet("/delinquency", async (HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ReadDelinquencyAsync(ct));
        }).WithMetadata(new TenantPermission(RolePermissions.UnitStandingReportsRead));
        reports.MapGet("/good-standing", async (HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ReadGoodStandingAsync(ct));
        }).WithMetadata(new TenantPermission(RolePermissions.UnitStandingReportsRead));
        reports.MapGet("/annual", async (int? year, HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ReadAnnualActivityAsync(year, ct));
        });
        var reconciliation = reports.MapGroup("/annual/{year:int}/reconciliation");
        reconciliation.MapAnnualStatementPackages();
        reconciliation.MapGet("", async (int year, long? before, HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ReadAnnualReconciliationAsync(year, before, ct));
        });
        reconciliation.MapPost("", async (int year, SubmitAnnualReconciliation request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.SubmitAnnualReconciliationAsync(year, request, ct);
            return Results.NoContent();
        }).WithMetadata(new TenantPermission(RolePermissions.AnnualReconciliationSubmit));
        reconciliation.MapPost("/{id:guid}/decision", async (int year, Guid id, DecideAnnualReconciliation request,
            UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.DecideAnnualReconciliationAsync(year, id, request, ct);
            return Results.NoContent();
        }).WithMetadata(new TenantPermission(RolePermissions.AnnualReconciliationDecide));
        reconciliation.MapPost("/{id:guid}/statement.csv", async (int year, Guid id, HttpContext context,
            UnitAccessAdministration service, CancellationToken ct) =>
        {
            var report = await service.DownloadAnnualReconciliationAsync(year, id, ct);
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(Encoding.UTF8.GetBytes("\uFEFF" + report.Csv), "text/csv; charset=utf-8", $"annual-reconciliation-{year}-{id:N}.csv");
        });
        reports.MapPost("/board-pack.pdf", async (DateOnly? month, HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            var report = await service.ReadMonthlyBoardPackAsync(month, ct);
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(BoardPackPdf.Render(report), "application/pdf", $"board-pack-{report.Month:yyyy-MM}.pdf");
        });
        reports.MapGet("/exceptions", async (string? category, DateOnly? from, DateOnly? to, long? before,
            long? through, int? limit, HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.ReadFinanceExceptionsAsync(category, from, to, before, through, limit ?? 50, ct));
        });
        reports.MapPost("/collections.csv", async (int? year, HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            var report = await service.ExportCollectionsAsync(year, ct);
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(Encoding.UTF8.GetBytes(report.Csv), "text/csv; charset=utf-8", $"collections-{report.Year:D4}.csv");
        });
        reports.MapPost("/members.csv", async (HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            var report = await service.ExportMemberRosterAsync(ct);
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(Encoding.UTF8.GetBytes("\uFEFF" + report.Csv), "text/csv; charset=utf-8",
                $"dhsud-member-list-draft-{report.AsOf:yyyy-MM-dd}.csv");
        }).WithMetadata(new TenantPermission(RolePermissions.MemberRosterExport));
    }
}
