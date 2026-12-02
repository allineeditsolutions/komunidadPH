using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AnnualStatementPackages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "annual_statement_packages",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reconciliation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    association_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    prepared_by = table.Column<Guid>(type: "uuid", nullable: false),
                    prepared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    statement = table.Column<byte[]>(type: "bytea", nullable: false),
                    statement_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    certification = table.Column<byte[]>(type: "bytea", nullable: true),
                    certification_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    audit_report = table.Column<byte[]>(type: "bytea", nullable: true),
                    audit_report_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_annual_statement_packages", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_annual_package_audit_report", "(audit_report IS NULL AND audit_report_sha256 IS NULL) OR (audit_report IS NOT NULL AND audit_report_sha256 IS NOT NULL\n    AND octet_length(audit_report) BETWEEN 6 AND 5242880 AND audit_report_sha256 = encode(sha256(audit_report), 'hex'))");
                    table.CheckConstraint("ck_annual_package_certification", "(certification IS NULL AND certification_sha256 IS NULL) OR (certification IS NOT NULL AND certification_sha256 IS NOT NULL\n    AND octet_length(certification) BETWEEN 6 AND 5242880 AND certification_sha256 = encode(sha256(certification), 'hex'))");
                    table.CheckConstraint("ck_annual_package_statement", "octet_length(statement) BETWEEN 6 AND 5242880 AND statement_sha256 = encode(sha256(statement), 'hex')");
                    table.ForeignKey(
                        name: "FK_annual_statement_packages_annual_reconciliations_tenant_id_~",
                        columns: x => new { x.tenant_id, x.reconciliation_id },
                        principalSchema: "komunidad",
                        principalTable: "annual_reconciliations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_annual_statement_packages_tenant_id_reconciliation_id_seque~",
                schema: "komunidad",
                table: "annual_statement_packages",
                columns: new[] { "tenant_id", "reconciliation_id", "sequence" },
                unique: true);
            migrationBuilder.Sql("""
                ALTER TABLE komunidad.annual_statement_packages ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.annual_statement_packages FORCE ROW LEVEL SECURITY;
                CREATE POLICY annual_package_readers ON komunidad.annual_statement_packages
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = annual_statement_packages.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid AND NOT m.is_revoked
                            AND m.role IN ('Treasurer', 'BoardMember', 'AuditCommittee') AND m.starts_at <= statement_timestamp()
                            AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                    ));
                GRANT SELECT, INSERT ON komunidad.annual_statement_packages TO komunidad_app;
                ALTER TABLE komunidad.annual_statement_packages ADD CONSTRAINT fk_annual_statement_preparer
                    FOREIGN KEY (prepared_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_annual_statement_packages BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.annual_statement_packages
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_annual_statement_package() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF NEW.prepared_by IS DISTINCT FROM actor_id OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = NEW.tenant_id AND m.user_id = actor_id
                            AND m.role = 'Treasurer' AND NOT m.is_revoked AND m.starts_at <= NEW.prepared_at
                            AND (m.ends_at IS NULL OR m.ends_at > NEW.prepared_at)
                    ) THEN RAISE EXCEPTION 'Annual package requires the active treasurer' USING ERRCODE = '42501'; END IF;
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.annual_reconciliations r
                        JOIN komunidad.associations a ON a.tenant_id = r.tenant_id
                        WHERE r.tenant_id = NEW.tenant_id AND r.id = NEW.reconciliation_id AND r.outcome = 'Signed'
                            AND r.decided_at <= NEW.prepared_at AND a.name = NEW.association_name
                            AND NOT EXISTS (
                                SELECT 1 FROM komunidad.annual_reconciliations later WHERE later.tenant_id = r.tenant_id
                                    AND later.year = r.year AND later.sequence > r.sequence AND later.outcome = 'Signed'
                            )
                    ) THEN RAISE EXCEPTION 'Annual package requires the latest signed reconciliation' USING ERRCODE = '23514'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'annual_statement.package_prepared', 'annual_statement_package', NEW.id::text,
                        NULL, jsonb_build_object('reconciliationId', NEW.reconciliation_id, 'statementSha256', NEW.statement_sha256,
                            'certificationSha256', NEW.certification_sha256, 'auditReportSha256', NEW.audit_report_sha256));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_annual_statement_package() FROM PUBLIC;
                CREATE TRIGGER audit_annual_statement_package AFTER INSERT ON komunidad.annual_statement_packages
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_annual_statement_package();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain annual statement packages with a forward migration.");
    }
}
