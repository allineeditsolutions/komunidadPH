namespace Komunidad.Api.Security;

public static class ApiErrors
{
    public static IResult Problem(int status, string code) => Results.Problem(
        statusCode: status,
        extensions: new Dictionary<string, object?> { ["code"] = code });
}
