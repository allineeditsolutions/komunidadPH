using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AnnualStatementReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "annual_reconciliations",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    year = table.Column<int>(type: "integer", nullable: false),
                    funds = table.Column<string>(type: "jsonb", nullable: false),
                    ledger = table.Column<string>(type: "jsonb", nullable: false),
                    ledger_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_reference = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_annual_reconciliations", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_annual_reconciliation_decision", "(outcome IS NULL AND decided_by IS NULL AND decided_at IS NULL AND decision_reference IS NULL)\nOR (outcome IS NOT NULL AND outcome IN ('Signed', 'Returned') AND decided_by IS NOT NULL AND decided_by <> submitted_by\n    AND decided_at IS NOT NULL AND decided_at >= submitted_at AND decision_reference IS NOT NULL\n    AND length(btrim(decision_reference)) > 0)");
                    table.CheckConstraint("ck_annual_reconciliation_shape", "year BETWEEN 2000 AND 9999 AND year < extract(year FROM submitted_at AT TIME ZONE 'Asia/Manila')\nAND jsonb_typeof(funds) = 'array' AND jsonb_array_length(funds) = 2\nAND jsonb_typeof(ledger) = 'object' AND ledger_sha256 ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_annual_reconciliations_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_annual_reconciliations_tenant_id_year",
                schema: "komunidad",
                table: "annual_reconciliations",
                columns: new[] { "tenant_id", "year" },
                unique: true,
                filter: "outcome IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_annual_reconciliations_tenant_id_year_sequence",
                schema: "komunidad",
                table: "annual_reconciliations",
                columns: new[] { "tenant_id", "year", "sequence" },
                unique: true);
            migrationBuilder.Sql("""
                ALTER TABLE komunidad.annual_reconciliations ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.annual_reconciliations FORCE ROW LEVEL SECURITY;
                CREATE POLICY finance_reviewers ON komunidad.annual_reconciliations
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND EXISTS (
                        SELECT 1 FROM komunidad.memberships m
                        WHERE m.tenant_id = annual_reconciliations.tenant_id
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                            AND m.role IN ('Treasurer', 'BoardMember', 'AuditCommittee') AND NOT m.is_revoked
                            AND m.starts_at <= statement_timestamp() AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                    ));
                GRANT SELECT, INSERT ON komunidad.annual_reconciliations TO komunidad_app;
                GRANT UPDATE (outcome, decided_by, decided_at, decision_reference) ON komunidad.annual_reconciliations TO komunidad_app;
                ALTER TABLE komunidad.annual_reconciliations ADD CONSTRAINT fk_annual_reconciliation_submitter
                    FOREIGN KEY (submitted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.annual_reconciliations ADD CONSTRAINT fk_annual_reconciliation_reviewer
                    FOREIGN KEY (decided_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_annual_reconciliations BEFORE DELETE OR TRUNCATE ON komunidad.annual_reconciliations
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_annual_reconciliation() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    event_actor uuid;
                    event_at timestamptz;
                    required_role text;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        event_actor := NEW.submitted_by;
                        event_at := NEW.submitted_at;
                        required_role := 'Treasurer';
                        IF NEW.outcome IS NOT NULL OR EXISTS (
                            SELECT 1 FROM jsonb_to_recordset(NEW.funds) AS f(fund text, "openingCentavos" numeric,
                                "collectionsCentavos" numeric, "otherMovementCentavos" numeric, "verifiedClosingCentavos" numeric,
                                "sourceReference" text, "adjustmentNote" text)
                            WHERE f.fund IS NULL OR f.fund NOT IN ('Operating', 'Reserve')
                                OR f."sourceReference" IS NULL OR length(btrim(f."sourceReference")) NOT BETWEEN 1 AND 240
                                OR length(f."adjustmentNote") > 240
                                OR (f."otherMovementCentavos" <> 0 AND coalesce(length(btrim(f."adjustmentNote")), 0) = 0)
                                OR EXISTS (SELECT 1 FROM unnest(ARRAY[f."openingCentavos", f."collectionsCentavos",
                                    f."otherMovementCentavos", f."verifiedClosingCentavos"]) AS amounts(amount)
                                    WHERE amount IS NULL OR abs(amount) > 9000000000000000 OR trunc(amount) <> amount)
                                OR f."openingCentavos" + f."collectionsCentavos" + f."otherMovementCentavos" - coalesce((
                                    SELECT sum(e."amountCentavos") FROM jsonb_to_recordset(NEW.ledger->'expenses')
                                        AS e(fund text, "amountCentavos" numeric) WHERE e.fund = f.fund
                                ), 0) <> f."verifiedClosingCentavos"
                        ) OR (SELECT count(DISTINCT f->>'fund') FROM jsonb_array_elements(NEW.funds) f) <> 2
                            OR (SELECT sum((f->>'collectionsCentavos')::numeric) FROM jsonb_array_elements(NEW.funds) f)
                                IS DISTINCT FROM (NEW.ledger->>'netCollectionsCentavos')::numeric THEN
                            RAISE EXCEPTION 'Annual reconciliation must start balanced and awaiting review' USING ERRCODE = '23514';
                        END IF;
                    ELSE
                        event_actor := NEW.decided_by;
                        event_at := NEW.decided_at;
                        required_role := 'BoardMember';
                        IF OLD.outcome IS NOT NULL OR NEW.outcome IS NULL OR NEW.submitted_by = event_actor OR
                            (to_jsonb(OLD) - ARRAY['outcome', 'decided_by', 'decided_at', 'decision_reference']) IS DISTINCT FROM
                            (to_jsonb(NEW) - ARRAY['outcome', 'decided_by', 'decided_at', 'decision_reference']) THEN
                            RAISE EXCEPTION 'Annual reconciliation revisions and completed decisions are immutable' USING ERRCODE = '23514';
                        END IF;
                    END IF;
                    IF actor_id IS NULL OR actor_id IS DISTINCT FROM event_actor OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = NEW.tenant_id AND m.user_id = actor_id
                            AND m.role = required_role AND NOT m.is_revoked AND m.starts_at <= event_at
                            AND (m.ends_at IS NULL OR m.ends_at > event_at)
                    ) THEN RAISE EXCEPTION 'Annual reconciliation requires the active officer' USING ERRCODE = '42501'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'annual_reconciliation.submitted' ELSE 'annual_reconciliation.decided' END,
                        'annual_reconciliation', NEW.id::text, NULL,
                        jsonb_build_object('year', NEW.year, 'outcome', NEW.outcome, 'ledgerSha256', NEW.ledger_sha256));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_annual_reconciliation() FROM PUBLIC;
                CREATE TRIGGER audit_annual_reconciliation AFTER INSERT OR UPDATE ON komunidad.annual_reconciliations
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_annual_reconciliation();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain annual reconciliation and sign-off history with a forward migration.");
    }
}
