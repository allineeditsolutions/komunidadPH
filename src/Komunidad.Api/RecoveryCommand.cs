using System.Text.Json;
using Komunidad.Api.Security;

namespace Komunidad.Api;

internal static class RecoveryCommand
{
    internal static async Task<int> RunAsync(IServiceProvider services, string[] args, bool databaseConfigured)
    {
        if (args.Length != 3 || args[1] is not ("password" or "mfa") || !databaseConfigured)
        {
            Console.Error.WriteLine("Usage: issue-recovery <password|mfa> <username>. Set ConnectionStrings__Komunidad to the runtime database.");
            return 1;
        }
        await using var scope = services.CreateAsyncScope();
        var recovery = scope.ServiceProvider.GetRequiredService<AccountRecovery>();
        var issued = await recovery.IssueAsync(args[2], args[1] == "mfa", CancellationToken.None);
        if (issued is null)
        {
            Console.Error.WriteLine("No recovery code was issued for this account and recovery type.");
            return 1;
        }
        Console.WriteLine(JsonSerializer.Serialize(issued, JsonSerializerOptions.Web));
        return 0;
    }
}
