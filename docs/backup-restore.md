# PostgreSQL backup and restore drill

The automated drill creates two real PostgreSQL archives and restores each into a fresh database. Between backups it appends one association audit event and one global security event, then publishes checkpoints to a separate database. The production verifier accepts the current restore and rejects both chains in the older restore. The current restore also preserves row-level security for the runtime role.

## Run the synthetic drill

```powershell
dotnet build KomunidadPH.sln -c Release
./scripts/Test-LocalPostgres.ps1 -Configuration Release -Filter 'Operation=BackupRestore'
```

The Windows runner creates its own PostgreSQL cluster and passes its binary directory to the test. With Docker running, the integration fixture can run `pg_dump` and `pg_restore` inside its disposable PostgreSQL container.

```powershell
dotnet test tests/Komunidad.IntegrationTests -c Release --no-build --filter 'Operation=BackupRestore'
```

## Verify a deployment backup

Use an isolated PostgreSQL instance and an empty restore database created from `template0`. Provision the role names referenced by the archive on that instance before restoring. The archive carries object ownership and grants. Cluster-level roles are managed separately. Set up the `komunidad_restore_drill` libpq service to point to the empty database with restore credentials, and confirm the destination before running the restore. Use a trusted custom-format application archive and compatible PostgreSQL client tools. [PostgreSQL backup and restore tools](https://www.postgresql.org/docs/18/app-pgrestore.html)

```powershell
pg_restore --single-transaction --dbname='service=komunidad_restore_drill' application.dump
```

Set `ConnectionStrings__Komunidad` to the restored database using the restricted `komunidad_app` role. Keep `ConnectionStrings__AuditCheckpoints` pointed at the independently retained checkpoint store and set `Audit__RequireCheckpoints=true`. Read the association inventory from the checkpoint database so the drill covers associations that are absent from the restore.

```sql
SELECT DISTINCT target AS association_id
FROM audit_checkpoint.anchors
WHERE target <> '00000000-0000-0000-0000-000000000000'::uuid
ORDER BY association_id;
```

Run one-shot verification for each UUID. The command also verifies the global security chain and leaves checkpoint records intact.

```powershell
dotnet run --project src/Komunidad.Worker -- --verify-audit <association-uuid>
```

Record the backup identity, the restore duration, and the verifier results. An exit code of `0` means both chains passed. Treat `1` as a restore failure when a chain is invalid and inspect whether the backup predates the retained checkpoint. Exit code `2` signals an operational error that must be resolved before accepting the restore. Keep restored user data isolated and follow deployment retention rules for the archive and restore database.
