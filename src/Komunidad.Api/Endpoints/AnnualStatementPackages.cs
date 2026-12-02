using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class AnnualStatementPackages
{
    internal static void MapAnnualStatementPackages(this RouteGroupBuilder reconciliation)
    {
        var packages = reconciliation.MapGroup("/{id:guid}/packages");
        packages.MapGet("", async (int year, Guid id, long? before, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListAnnualStatementPackagesAsync(year, id, before, ct)));
        packages.MapPost("", SaveAsync).WithMetadata(new TenantPermission(RolePermissions.AnnualReconciliationSubmit));
        packages.MapPost("/{packageId:guid}/download", async (int year, Guid id, Guid packageId, HttpContext context,
            UnitAccessAdministration service, CancellationToken ct) =>
        {
            var file = await service.DownloadAnnualStatementPackageAsync(year, id, packageId, ct);
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(Reports.AnnualStatementArchive.Build(file), "application/zip", $"annual-statement-{year}-{packageId:N}.zip");
        });
    }

    private static async Task<IResult> SaveAsync(int year, Guid id, HttpRequest request, UnitAccessAdministration service, CancellationToken ct)
    {
        const long bodyLimit = 3 * AnnualStatementPackage.MaxDocumentBytes + 16 * 1024;
        var form = await FinanceDocumentUpload.ReadFormAsync(request, bodyLimit, ct);
        if (form is null || !Guid.TryParse(form["packageId"], out var packageId) || packageId == Guid.Empty ||
            form.Files.Any(file => file.Name is not ("statement" or "certification" or "auditReport") ||
                file.Length is <= 5 or > AnnualStatementPackage.MaxDocumentBytes) ||
            form.Files.Select(file => file.Name).Distinct().Count() != form.Files.Count || form.Files.GetFile("statement") is not { } statement)
        {
            return Invalid();
        }
        await service.SaveAnnualStatementPackageAsync(year, id, new SaveAnnualStatementPackage(packageId,
            await FinanceDocumentUpload.ReadFileAsync(statement, ct),
            form.Files.GetFile("certification") is { } certification ? await FinanceDocumentUpload.ReadFileAsync(certification, ct) : null,
            form.Files.GetFile("auditReport") is { } report ? await FinanceDocumentUpload.ReadFileAsync(report, ct) : null), ct);
        return Results.NoContent();
    }

    private static IResult Invalid() => ApiErrors.Problem(400, "annual_package.invalid_pdf");
}
