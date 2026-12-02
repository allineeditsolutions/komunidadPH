using System.Security.Claims;
using Komunidad.Application.Audit;

namespace Komunidad.Api.Security;

public sealed class AuditRequestMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        Guid? actorId = Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        // Neither actor nor correlation identifiers are accepted from request headers.
        context.Features.Set(new AuditContext(actorId, Guid.NewGuid()));
        await next(context);
    }
}
