using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class CertifiedMemberRosterEndpoints
{
    internal static void MapCertifiedMemberRosters(this RouteGroupBuilder reports)
    {
        var rosters = reports.MapGroup("/member-rosters").WithMetadata(new TenantPermission(RolePermissions.MemberRosterExport));
        rosters.MapGet("", async (long? before, UnitAccessAdministration service, CancellationToken ct) =>
            Results.Ok(await service.ListCertifiedMemberRostersAsync(before, ct)));
        rosters.MapPost("", async (CaptureMemberRoster request, UnitAccessAdministration service, CancellationToken ct) =>
        {
            await service.CaptureMemberRosterAsync(request.Id, ct);
            return Results.NoContent();
        });
        rosters.MapPost("/{id:guid}/certify", RecordAsync);
        rosters.MapPost("/{id:guid}/reference.csv", async (Guid id, HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            var file = await service.ReadCapturedRosterAsync(id, certified: false, ct);
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(file.Content, "text/csv; charset=utf-8", $"hoa-roster-reference-{file.AsOf:yyyy-MM-dd}-{id:N}.csv");
        });
        rosters.MapPost("/{id:guid}/certified.pdf", async (Guid id, HttpContext context, UnitAccessAdministration service, CancellationToken ct) =>
        {
            var file = await service.ReadCapturedRosterAsync(id, certified: true, ct);
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(file.Content, "application/pdf", $"hoa-certified-roster-{file.AsOf:yyyy-MM-dd}-{id:N}.pdf");
        });
    }

    private static async Task<IResult> RecordAsync(Guid id, HttpRequest request, UnitAccessAdministration service, CancellationToken ct)
    {
        var form = await FinanceDocumentUpload.ReadFormAsync(request, CertifiedMemberRoster.MaxFileBytes + 16 * 1024, ct);
        if (form is null || form["secretary"].Count != 1 || form["president"].Count != 1 || form.Files.Count != 1 ||
            form.Files.GetFile("roster") is not { Length: > 5 and <= CertifiedMemberRoster.MaxFileBytes } file)
        {
            return ApiErrors.Problem(400, "member_roster.invalid_certification");
        }
        var pdf = await FinanceDocumentUpload.ReadFileAsync(file, ct);
        await service.RecordCertifiedMemberRosterAsync(id, form["secretary"], form["president"], pdf, ct);
        return Results.NoContent();
    }
}
