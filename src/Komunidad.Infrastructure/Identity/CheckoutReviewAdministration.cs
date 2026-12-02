using System.Data;
using Komunidad.Application.Identity;
using Komunidad.Application.Tenancy;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class UnitAccessAdministration
{
    public async Task<CheckoutReviewBalance> ReadCheckoutBalanceAsync(Guid unitId, CancellationToken ct)
    {
        await using var snapshot = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var now = clock.GetUtcNow();
        var access = await ResolveStatementAccessAsync(now, ct, residentOnly: true);
        return await ReadCheckoutBalanceCoreAsync(unitId, now, access, ct);
    }

    private async Task<CheckoutReviewBalance> ReadCheckoutBalanceCoreAsync(Guid unitId, DateTimeOffset now, StatementAccess access, CancellationToken ct)
    {
        var statement = await ReadStatementCoreAsync(unitId, PlanToday(now), 0, 0, now, now, ct, access);
        var association = await database.Associations.AsNoTracking().Select(row => new { row.Name, row.Type }).SingleAsync(ct);
        var effective = await settings.ResolveAsync(association.Type, now, ct);
        var chargePayer = effective.Single(row => row.Key == "payments.convenience_fee_enabled").Value.GetBoolean() &&
            !effective.Single(row => row.Key == "payments.association_absorbs_fee").Value.GetBoolean();
        return new CheckoutReviewBalance(association.Name, statement.UnitCode, statement.AsOf,
            Math.Max(0, statement.BalanceCentavos), chargePayer);
    }

    public async Task<(SandboxCheckoutStatus? Existing, bool Created)> PrepareSandboxCheckoutAsync(Guid unitId, StartSandboxCheckout request,
        Func<CheckoutReviewBalance, CheckoutMethodQuote?> resolveQuote, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        var now = clock.GetUtcNow();
        var access = await ResolveStatementAccessAsync(now, ct, residentOnly: true);
        await ResolveStatementUnitAsync(access, unitId, ct);
        var user = actor.UserId!.Value;
        var existing = await database.SandboxCheckouts.AsNoTracking().SingleOrDefaultAsync(row =>
            row.Id == request.Id && row.PayerId == user, ct);
        if (existing is not null)
        {
            if (existing.UnitId != unitId || existing.AmountCentavos != request.AmountCentavos ||
                existing.FeeCentavos != request.FeeCentavos || existing.FeeScheduleVersion != request.FeeScheduleVersion)
            {
                throw new AdministrationException("checkout.changed_quote", AdministrationError.Conflict);
            }
            return (await StatusAsync(existing, ct), false);
        }

        var balance = await ReadCheckoutBalanceCoreAsync(unitId, now, access, ct);
        var quote = resolveQuote(balance);
        if (request.AmountCentavos > balance.BalanceCentavos || quote is null || quote.FeeCentavos != request.FeeCentavos)
        {
            throw new AdministrationException("checkout.changed_quote", AdministrationError.Conflict);
        }
        var checkout = new SandboxCheckout(database.CurrentTenantId!.Value, request.Id, unitId, user,
            request.AmountCentavos, quote.FeeCentavos, request.FeeScheduleVersion, now);
        database.SandboxCheckouts.Add(checkout);
        try
        {
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException error) when (error.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            throw new AdministrationException("checkout.changed_quote", AdministrationError.Conflict);
        }
        return (null, true);
    }

    public async Task<SandboxCheckoutStatus> ReadSandboxCheckoutAsync(Guid unitId, Guid id, CancellationToken ct)
    {
        await using var snapshot = await database.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var access = await ResolveStatementAccessAsync(clock.GetUtcNow(), ct, residentOnly: true);
        await ResolveStatementUnitAsync(access, unitId, ct);
        return await StatusAsync(await FindSandboxCheckoutAsync(unitId, id, ct), ct);
    }

    public async Task<SandboxCheckoutStatus> RecordSandboxSessionAsync(Guid unitId, Guid id, string? providerId, string? url, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var checkout = await FindSandboxCheckoutAsync(unitId, id, ct);
        if (checkout.Status == "Opening")
        {
            checkout.RecordSession(providerId, url);
            await database.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        return Status(checkout);
    }

    private async Task<SandboxCheckout> FindSandboxCheckoutAsync(Guid unitId, Guid id, CancellationToken ct)
        => await database.SandboxCheckouts.SingleOrDefaultAsync(row => row.Id == id && row.UnitId == unitId && row.PayerId == actor.UserId, ct)
            ?? throw new AdministrationException("checkout.not_found", AdministrationError.NotFound);

    private static SandboxCheckoutStatus Status(SandboxCheckout checkout) => new(checkout.Id, checkout.Status, checkout.CheckoutUrl);

    private async Task<SandboxCheckoutStatus> StatusAsync(SandboxCheckout checkout, CancellationToken ct)
    {
        if (checkout.Status == "Ready")
        {
            var acknowledgment = await database.Database.SqlQuery<SandboxPaymentAcknowledgment>($"""
                SELECT checkout_id AS "Reference", principal_centavos AS "AmountCentavos",
                    fee_centavos AS "FeeCentavos", recorded_at AS "RecordedAt"
                FROM komunidad.sandbox_payment_ledger WHERE tenant_id = {checkout.TenantId} AND checkout_id = {checkout.Id}
                """).SingleOrDefaultAsync(ct);
            if (acknowledgment is not null)
            {
                return new SandboxCheckoutStatus(checkout.Id, "Verified", null, acknowledgment);
            }
        }
        return Status(checkout);
    }
}
