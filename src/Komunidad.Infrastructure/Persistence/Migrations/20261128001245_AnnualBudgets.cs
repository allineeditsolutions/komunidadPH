using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AnnualBudgets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "annual_budgets",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    year = table.Column<int>(type: "integer", nullable: false),
                    lines = table.Column<string>(type: "jsonb", nullable: false),
                    proposed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    proposed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved = table.Column<bool>(type: "boolean", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolution = table.Column<byte[]>(type: "bytea", nullable: true),
                    resolution_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    decline_reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_annual_budgets", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_annual_budget_decision", "(approved IS NULL AND decided_by IS NULL AND decided_at IS NULL\n    AND resolution IS NULL AND resolution_sha256 IS NULL AND decline_reason IS NULL)\nOR (approved IS NOT NULL AND decided_by IS NOT NULL AND decided_by <> proposed_by\n    AND decided_at IS NOT NULL AND decided_at >= proposed_at AND (\n        (approved AND resolution IS NOT NULL AND octet_length(resolution) BETWEEN 1 AND 5242880\n            AND resolution_sha256 IS NOT NULL AND resolution_sha256 ~ '^[0-9a-f]{64}$' AND decline_reason IS NULL)\n        OR (NOT approved AND resolution IS NULL AND resolution_sha256 IS NULL\n            AND decline_reason IS NOT NULL AND length(btrim(decline_reason)) > 0)))");
                    table.CheckConstraint("ck_annual_budget_shape", "year BETWEEN 2000 AND 2100 AND jsonb_typeof(lines) = 'array' AND jsonb_array_length(lines) BETWEEN 1 AND 14");
                });

            migrationBuilder.CreateIndex(
                name: "IX_annual_budgets_tenant_id_year",
                schema: "komunidad",
                table: "annual_budgets",
                columns: new[] { "tenant_id", "year" },
                unique: true,
                filter: "approved IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_annual_budgets_tenant_id_year_sequence",
                schema: "komunidad",
                table: "annual_budgets",
                columns: new[] { "tenant_id", "year", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.annual_budgets ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.annual_budgets FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.annual_budgets
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.annual_budgets TO komunidad_app;
                GRANT UPDATE (approved, decided_by, decided_at, resolution, resolution_sha256, decline_reason)
                    ON komunidad.annual_budgets TO komunidad_app;
                ALTER TABLE komunidad.annual_budgets ADD CONSTRAINT fk_annual_budget_proposer
                    FOREIGN KEY (proposed_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.annual_budgets ADD CONSTRAINT fk_annual_budget_reviewer
                    FOREIGN KEY (decided_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_annual_budget BEFORE DELETE OR TRUNCATE ON komunidad.annual_budgets
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_budget_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    required_role text;
                    event_at timestamptz;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        required_role := 'Treasurer';
                        event_at := NEW.proposed_at;
                        IF NEW.proposed_by IS DISTINCT FROM actor_id OR NEW.approved IS NOT NULL THEN
                            RAISE EXCEPTION 'Budget must be proposed by its treasurer' USING ERRCODE = '42501';
                        END IF;
                        IF EXISTS (
                            SELECT 1 FROM jsonb_to_recordset(NEW.lines) AS l(fund text, category text, "amountCentavos" numeric)
                            WHERE fund IS NULL OR fund NOT IN ('Operating', 'Reserve')
                                OR category IS NULL OR category NOT IN ('Security', 'Garbage collection', 'Streetlights and power',
                                    'Admin and office', 'Repairs and maintenance', 'Reserve contribution', 'Capital project')
                                OR l."amountCentavos" IS NULL OR l."amountCentavos" NOT BETWEEN 0 AND 10000000000
                                OR trunc(l."amountCentavos") <> l."amountCentavos"
                        ) OR EXISTS (
                            SELECT 1 FROM jsonb_to_recordset(NEW.lines) AS l(fund text, category text)
                            GROUP BY fund, category HAVING count(*) > 1
                        ) THEN RAISE EXCEPTION 'Budget amounts require valid, distinct categories and funds' USING ERRCODE = '23514'; END IF;
                    ELSE
                        required_role := 'BoardMember';
                        event_at := NEW.decided_at;
                        IF NEW.decided_by IS DISTINCT FROM actor_id OR NEW.proposed_by = actor_id THEN
                            RAISE EXCEPTION 'Budget decision requires a different board member' USING ERRCODE = '42501';
                        END IF;
                        IF OLD.approved IS NOT NULL OR NEW.approved IS NULL OR
                            ROW(NEW.tenant_id, NEW.id, NEW.sequence, NEW.year, NEW.lines, NEW.proposed_by, NEW.proposed_at)
                            IS DISTINCT FROM ROW(OLD.tenant_id, OLD.id, OLD.sequence, OLD.year, OLD.lines, OLD.proposed_by, OLD.proposed_at) OR
                            (NEW.approved AND NEW.resolution_sha256 IS DISTINCT FROM encode(sha256(NEW.resolution), 'hex')) THEN
                            RAISE EXCEPTION 'Budget proposals and completed decisions are immutable' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships
                        WHERE tenant_id = NEW.tenant_id AND user_id = actor_id AND role = required_role AND NOT is_revoked
                            AND starts_at <= event_at AND (ends_at IS NULL OR ends_at > event_at)
                    ) THEN RAISE EXCEPTION 'Budget requires an active officer' USING ERRCODE = '42501'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'budget.proposed' ELSE 'budget.decided' END, 'annual_budget', NEW.id::text,
                        NULL, jsonb_build_object('year', NEW.year, 'lines', NEW.lines, 'approved', NEW.approved,
                            'resolutionSha256', NEW.resolution_sha256));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_budget_audit() FROM PUBLIC;
                CREATE TRIGGER capture_budget_audit AFTER INSERT OR UPDATE ON komunidad.annual_budgets
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_budget_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain budget resolutions and decisions with a forward migration.");
    }
}
