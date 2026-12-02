using Komunidad.Application.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Komunidad.Api.Security;

public sealed class AdministrationErrorFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try { return await next(context); }
        catch (AdministrationException error)
        {
            var status = error.Kind switch
            {
                AdministrationError.Forbidden => 403,
                AdministrationError.Conflict => 409,
                AdministrationError.NotFound => 404,
                AdministrationError.Unavailable => 503,
                _ => 400
            };
            return ApiErrors.Problem(status, error.Code);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return ApiErrors.Problem(409, "membership.conflict");
        }
    }
}
