# Audit alert delivery

The worker and the independent `--audit-status` command can send JSON events to a deployment-owned webhook. The receiver should route actionable events to on-call and watch for missing status reports. Configure the receiver separately from the Hangfire worker so a stopped worker can still be detected.

## Configuration

Use the same webhook settings on the worker and the independent status runner. Keep the existing database, checkpoint, and target settings for each process.

| Setting | Purpose |
| --- | --- |
| `AuditAlerts__WebhookUrl` | Receiver URL. Use HTTPS for remote receivers. Loopback HTTP is supported for local receivers and tests. Leaving the URL unset keeps console-only reporting. |
| `AuditAlerts__Source` | Stable deployment identifier, such as `komunidad-staging`. Required when the URL is set. |
| `AuditAlerts__BearerToken` | Optional receiver token supplied through the deployment secret store. |

The sender makes a JSON `POST` with a five-second timeout and accepts HTTP `2xx` as receipt. It leaves HTTP redirects unfollowed. A receiver error makes the status command exit `2`. Critical integrity failures still emit worker log event `4101` in the `Komunidad.Worker.AuditVerificationJob` category. Hangfire retries the batch on delivery failure, so the receiver can receive a repeated event.

## Receiver routing

Each event includes `type`, `source`, `state`, and `observedAt` in UTC. The following fields and routes apply to each type.

| Event | Routing |
| --- | --- |
| `audit.status` | Run `--audit-status` every 15 minutes. Record each report as a heartbeat. Open or update an incident for `unhealthy` or `check_failed` and close it on `healthy`. Alert if no report arrives for 30 minutes. The payload contains the underlying check `exitCode` and, when available, target counts grouped by their statuses. |
| `audit.integrity_failure` | Notify on-call promptly. The payload includes `target` and a failing `sequence` when known. Group repeats by deployment source and target. Keep the incident open until an operator verifies the affected chain. |
| `audit.test` | Route to a test notification path with an explicit test label. Keep it separate from the status heartbeat and incident state. |

Status events carry aggregate counts. Integrity events identify the target as an association UUID or `security`. Audit payloads and credentials are excluded. Keep platform monitoring of failed or missed probe executions enabled so receiver outages are visible.

## Verify the deployed route

```powershell
dotnet run --project src/Komunidad.Worker -- --test-audit-alert
```

For a published worker, run `dotnet Komunidad.Worker.dll --test-audit-alert`. The command needs only the webhook settings. Confirm the test notification reaches the intended recipients, then run `--audit-status` once and confirm the receiver records the deployment heartbeat. Check that the receiver can raise a missed-heartbeat alert using a test deployment identifier.
