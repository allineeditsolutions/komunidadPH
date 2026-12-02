using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Komunidad.Infrastructure.Persistence.Migrations;

[DbContext(typeof(KomunidadDbContext))]
[Migration("20261125231000_AuditVerificationRuns")]
public sealed class AuditVerificationRuns : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE komunidad.audit_verification_runs (
            id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            target uuid NOT NULL,
            finished_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            outcome text NOT NULL CHECK (outcome IN ('valid', 'invalid', 'error')),
            events_checked bigint CHECK (events_checked >= 0),
            invalid_sequence bigint CHECK (invalid_sequence > 0)
        );
        CREATE INDEX ix_audit_verification_runs_latest
            ON komunidad.audit_verification_runs (target, finished_at DESC, id DESC);
        GRANT SELECT, INSERT ON komunidad.audit_verification_runs TO komunidad_app;
        """);

    protected override void Down(MigrationBuilder migrationBuilder)
        => throw new NotSupportedException("Retain audit verification history with a forward migration.");
}
