using Komunidad.Application.Identity;
using Komunidad.Domain.Identity;
using Komunidad.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Komunidad.Infrastructure.Identity;

public sealed partial class BillingRateAdministration
{
    public async Task<(IReadOnlyList<SmsRecipient> Recipients, int PreviouslyAttempted, int Remaining)>
        ClaimStatementSmsAsync(Guid runId, CancellationToken ct)
    {
        const int batchSize = 4;
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireAsync(RolePermissions.BillingRunsPost, ct);
        var run = await ReadStatementSmsRunAsync(runId, ct);
        var now = clock.GetUtcNow();
        var eligible = await EligibleStatementRecipientsAsync(run, now, ct);
        var attempts = database.StatementSmsAttempts.Where(row => row.RunId == runId);
        var ready = StatementSmsTargets(runId, now).Where(contact =>
            eligible.Contains(contact.UserId) && !attempts.Any(attempt => attempt.RecipientId == contact.UserId));
        var readyCount = await ready.CountAsync(ct);
        var priorCount = await attempts.CountAsync(ct);
        var recipients = await ready.OrderBy(row => row.UserId).Take(batchSize).ToListAsync(ct);
        database.StatementSmsAttempts.AddRange(recipients.Select(row =>
            new StatementSmsAttempt(run.TenantId, runId, row.UserId, actor.UserId!.Value, now)));
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (recipients, priorCount, readyCount - recipients.Count);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> RecheckStatementSmsAsync(Guid runId, Guid[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) { return new Dictionary<Guid, string>(); }
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        await AdministrationGuard.LockTenantAsync(database, ct);
        await RequireAsync(RolePermissions.BillingRunsPost, ct);
        var run = await ReadStatementSmsRunAsync(runId, ct);
        var now = clock.GetUtcNow();
        var eligible = await EligibleStatementRecipientsAsync(run, now, ct);
        return await StatementSmsTargets(runId, now).Where(row => ids.Contains(row.UserId) && eligible.Contains(row.UserId) &&
                database.StatementSmsAttempts.Any(attempt => attempt.RunId == runId && attempt.RecipientId == row.UserId &&
                    attempt.RequestedBy == actor.UserId && attempt.Outcome == null))
            .ToDictionaryAsync(row => row.UserId, row => row.EncryptedNumber, ct);
    }

    public async Task CompleteStatementSmsAsync(Guid runId, IReadOnlyDictionary<Guid, bool?> outcomes, CancellationToken ct)
    {
        if (outcomes.Count == 0) { return; }
        var ids = outcomes.Keys.ToArray();
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var attempts = await database.StatementSmsAttempts.Where(attempt => attempt.RunId == runId &&
            attempt.RequestedBy == actor.UserId && attempt.Outcome == null && ids.Contains(attempt.RecipientId)).ToListAsync(ct);
        foreach (var attempt in attempts) { attempt.Complete(outcomes[attempt.RecipientId]); }
        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<BillingRun> ReadStatementSmsRunAsync(Guid runId, CancellationToken ct) =>
        await database.BillingRuns.AsNoTracking().SingleOrDefaultAsync(row => row.Id == runId, ct)
            ?? throw new AdministrationException("billing.run_not_found", AdministrationError.NotFound);

    private IQueryable<SmsRecipient> StatementSmsTargets(Guid runId, DateTimeOffset now) =>
        database.Database.SqlQuery<SmsRecipient>($"""
            SELECT recipient_id AS "UserId", verified_number AS "EncryptedNumber"
            FROM komunidad.statement_sms_targets({runId}, {now})
            """);
}

public sealed record SmsRecipient(Guid UserId, string EncryptedNumber);
