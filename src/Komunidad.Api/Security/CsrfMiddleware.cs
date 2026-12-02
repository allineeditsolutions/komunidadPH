using Microsoft.AspNetCore.Antiforgery;
using Komunidad.Application.Audit;

namespace Komunidad.Api.Security;

public sealed class CsrfMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (context.Request.Path.StartsWithSegments("/api/v1"))
        {
            context.Response.Headers.CacheControl = "no-cache, no-store";
            context.Response.Headers.Pragma = "no-cache";
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)
                && !HttpMethods.IsOptions(context.Request.Method))
            {
                try { await antiforgery.ValidateRequestAsync(context); }
                catch (AntiforgeryValidationException)
                {
                    await context.RequestServices.GetRequiredService<ISecurityEventWriter>()
                        .RecordAsync("auth.csrf_failed", context.Features.Get<AuditContext>()?.ActorId,
                            null, context.RequestAborted);
                    await ApiErrors.Problem(400, "auth.csrf_invalid").ExecuteAsync(context);
                    return;
                }
            }
        }
        await next(context);
    }
}
