using Komunidad.Api.Security;

namespace Komunidad.Api.Endpoints;

internal static class WorkbookUpload
{
    private const string WorkbookType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const int MaxBytes = 2 * 1024 * 1024;

    internal static async Task<IResult> ReadAsync(HttpRequest request, Func<byte[], Task<IResult>> handle, CancellationToken ct)
    {
        if (!string.Equals(request.ContentType, WorkbookType, StringComparison.OrdinalIgnoreCase))
        {
            return ApiErrors.Problem(400, "import.invalid_workbook");
        }
        if (request.ContentLength > MaxBytes) { return ApiErrors.Problem(413, "import.file_too_large"); }

        var buffer = new byte[MaxBytes + 1];
        var count = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, false, ct);
        if (count > MaxBytes) { return ApiErrors.Problem(413, "import.file_too_large"); }
        return await handle(buffer[..count]);
    }
}
