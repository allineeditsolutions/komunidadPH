using Microsoft.AspNetCore.Http.Features;

namespace Komunidad.Api.Endpoints;

internal static class FinanceDocumentUpload
{
    internal static async Task<IFormCollection?> ReadFormAsync(HttpRequest request, long bodyLimit, CancellationToken ct)
    {
        if (!request.HasFormContentType || request.ContentLength > bodyLimit) { return null; }
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = bodyLimit;
        }
        try { return await request.ReadFormAsync(ct); }
        catch (InvalidDataException) { return null; }
        catch (BadHttpRequestException) { return null; }
    }

    internal static async Task<byte[]> ReadFileAsync(IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        var bytes = new byte[checked((int)file.Length)];
        await stream.ReadExactlyAsync(bytes, ct);
        return bytes;
    }
}
