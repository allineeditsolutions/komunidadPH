using System.Globalization;
using System.Text.Json;
using Komunidad.Application.Identity;
using Komunidad.Domain.Tenancy;
using Komunidad.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Komunidad.Api;

internal static class AssociationBootstrapCommand
{
    internal static async Task<int> RunAsync(IServiceProvider services, string[] args, bool databaseConfigured)
    {
        if (args.Length != 6 ||
            !Guid.TryParse(args[1], out var tenantId) || tenantId == Guid.Empty ||
            !Enum.TryParse<AssociationType>(args[3], out var type) || type.ToString() != args[3] ||
            !DateTimeOffset.TryParseExact(args[5], "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var termEnd))
        {
            Console.Error.WriteLine("Usage: bootstrap-association <tenant-uuid> <name> <Hoa|Condominium> <recipient-username> <term-end-UTC yyyy-MM-ddTHH:mm:ssZ>");
            return 1;
        }
        if (!databaseConfigured)
        {
            Console.Error.WriteLine("Set ConnectionStrings__Komunidad to the runtime database connection.");
            return 1;
        }
        try
        {
            await using var scope = services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<InvitationService>();
            var result = await service.BootstrapAsync(tenantId, args[2], type, args[4], termEnd, CancellationToken.None);
            Console.WriteLine(JsonSerializer.Serialize(result, JsonSerializerOptions.Web));
            return 0;
        }
        catch (AdministrationException error)
        {
            Console.Error.WriteLine(error.Code);
            return 1;
        }
        catch (Exception error) when (error is NpgsqlException or DbUpdateException)
        {
            Console.Error.WriteLine("Association provisioning could not be confirmed. Check the runtime database and migrations before retrying the same association ID.");
            return 1;
        }
    }
}
