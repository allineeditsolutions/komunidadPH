using Komunidad.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Api.Security;

public sealed class AuthenticationTransactionFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (HttpMethods.IsGet(context.HttpContext.Request.Method)) { return await next(context); }
        var database = context.HttpContext.RequestServices.GetRequiredService<IdentityStoreDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(context.HttpContext.RequestAborted);
        try
        {
            var result = await next(context);
            await transaction.CommitAsync(context.HttpContext.RequestAborted);
            return result;
        }
        catch
        {
            // A session must not survive failure to commit its security event.
            context.HttpContext.Response.Headers.Remove("Set-Cookie");
            await context.HttpContext.RequestServices.GetRequiredService<SignInManager<ApplicationUser>>().SignOutAsync();
            throw;
        }
    }
}
