using Hangfire;
using Komunidad.Infrastructure.Audit;

namespace Komunidad.Worker;

public sealed class AuditVerificationJob(AuditTargets targets, AuditIntegrityCheck verifier, AuditVerificationHistory history,
    ILogger<AuditVerificationJob> logger, AuditCheckpointStore? checkpoints = null, AuditAlertPublisher? alerts = null)
{
    public const string QueueName = "audit-verification";

    [Queue(QueueName)]
    [DisableConcurrentExecution(3600)]
    [AutomaticRetry(Attempts = 2, DelaysInSeconds = [60, 300])]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        Guid[] associationsAndSecurity;
        try { associationsAndSecurity = await targets.ResolveAsync(history, checkpoints, cancellationToken); }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Could not load audit targets ({ErrorType})", error.GetType().Name);
            throw new InvalidOperationException("Could not load audit targets.");
        }
        var failed = false;
        foreach (var target in associationsAndSecurity)
        {
            var label = AuditTargets.Label(target);
            string outcome;
            long? count = null;
            long? invalidSequence = null;
            try
            {
                var result = await verifier.VerifyAsync(target, publish: true, cancellationToken);
                outcome = result.IsValid ? "valid" : "invalid";
                count = target != Guid.Empty || checkpoints is not null ? result.EventsChecked : null;
                invalidSequence = result.InvalidSequence;
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError("Audit verification could not complete for {Target} ({ErrorType})", label, error.GetType().Name);
                outcome = "error";
                failed = true;
            }

            if (outcome == "invalid")
            {
                logger.LogCritical(new EventId(4101, "AuditIntegrityViolation"),
                    "Audit integrity verification failed for {Target} at sequence {Sequence}", label, invalidSequence);
            }
            try
            {
                await history.RecordAsync(target, outcome, count, invalidSequence, cancellationToken);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError("Could not record audit verification for {Target} ({ErrorType})", label, error.GetType().Name);
                failed = true;
            }
            if (outcome == "invalid" && alerts is not null &&
                !await alerts.PublishIntegrityFailureAsync(label, invalidSequence, cancellationToken))
            {
                logger.LogError("Could not deliver the audit integrity webhook for {Target}", label);
                failed = true;
            }
        }

        if (failed) { throw new InvalidOperationException("One or more audit checks, records, or alerts could not complete."); }
    }
}
