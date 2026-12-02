using System.Text.Json;
using Komunidad.Api.Security;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;

namespace Komunidad.Api.Endpoints;

internal static class BankDepositUpload
{
    private const int MaxRequestBytes = ((BankDeposit.MaxProofBytes + 2) / 3 * 4) + 8 * 1024;

    internal static async Task<IResult> SubmitAsync(Guid unitId, HttpRequest request, UnitAccessAdministration service, CancellationToken ct)
    {
        if (!request.HasJsonContentType()) { return ApiErrors.Problem(415, "deposit.invalid_details"); }
        if (request.ContentLength > MaxRequestBytes) { return ApiErrors.Problem(413, "deposit.invalid_proof"); }
        var buffer = new byte[MaxRequestBytes + 1];
        var count = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, false, ct);
        if (count > MaxRequestBytes) { return ApiErrors.Problem(413, "deposit.invalid_proof"); }
        SubmitBankDepositRequest? submission;
        try { submission = JsonSerializer.Deserialize<SubmitBankDepositRequest>(buffer.AsSpan(0, count), JsonSerializerOptions.Web); }
        catch (JsonException) { return ApiErrors.Problem(400, "deposit.invalid_details"); }
        return submission is null ? ApiErrors.Problem(400, "deposit.invalid_details") :
            Results.Ok(await service.SubmitBankDepositAsync(unitId, submission, ct));
    }
}
