using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExpenseApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions");

            migrationBuilder.CreateTable(
                name: "association_expenses",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    expense_on = table.Column<DateOnly>(type: "date", nullable: false),
                    category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    fund = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    payee = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    approval_limit_centavos = table.Column<long>(type: "bigint", nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    evidence = table.Column<byte[]>(type: "bytea", nullable: false),
                    evidence_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    evidence_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    approved = table.Column<bool>(type: "boolean", nullable: true),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decision_reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_association_expenses", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_expense_amount", "amount_centavos BETWEEN 1 AND 10000000000 AND approval_limit_centavos BETWEEN 0 AND 10000000000");
                    table.CheckConstraint("ck_expense_decision", "(approved IS NULL AND decided_by IS NULL AND decided_at IS NULL AND decision_reason IS NULL)\nOR (approved IS NOT NULL AND decided_by IS NOT NULL AND decided_at IS NOT NULL AND decided_at >= submitted_at\n    AND ((approved AND decision_reason IS NULL) OR (NOT approved AND decision_reason IS NOT NULL AND length(btrim(decision_reason)) > 0)))");
                    table.CheckConstraint("ck_expense_details", "isfinite(expense_on) AND length(btrim(payee)) > 0 AND fund IN ('Operating', 'Reserve')\nAND category IN ('Security', 'Garbage collection', 'Streetlights and power', 'Admin and office',\n    'Repairs and maintenance', 'Reserve contribution', 'Capital project')");
                    table.CheckConstraint("ck_expense_evidence", "octet_length(evidence) BETWEEN 1 AND 2097152 AND\nevidence_type IN ('image/png', 'image/jpeg', 'application/pdf') AND evidence_sha256 ~ '^[a-f0-9]{64}$'");
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions",
                sql: "(key = 'association.unit_label' AND layer = 2 AND value IN ('\"Lot\"'::jsonb, '\"Unit\"'::jsonb)) OR\n(key = 'billing.grace_days' AND layer = 2 AND value::text ~ '^[0-9]+$' AND value <= '60'::jsonb) OR\n(key = 'expenses.treasurer_limit_pesos' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100000000'::jsonb) OR\n(key = 'billing.monthly_penalty_percent' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100'::jsonb) OR\n(key = 'billing.scheduled_day' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '28'::jsonb) OR\n(key = 'payments.association_absorbs_fee' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR\n(key = 'payments.convenience_fee_enabled' AND layer = 3 AND jsonb_typeof(value) = 'boolean') OR\n(layer = 3 AND jsonb_typeof(value) = 'boolean' AND key IN (\n    'role_permissions.board_member.audit.read', 'role_permissions.treasurer.audit.read',\n    'role_permissions.owner.unit.read', 'role_permissions.resident.unit.read',\n    'role_permissions.authorized_representative.unit.read'))");

            migrationBuilder.CreateIndex(
                name: "IX_association_expenses_tenant_id_sequence",
                schema: "komunidad",
                table: "association_expenses",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.association_expenses ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.association_expenses FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.association_expenses
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.association_expenses TO komunidad_app;
                GRANT UPDATE (approved, decided_by, decided_at, decision_reason) ON komunidad.association_expenses TO komunidad_app;
                ALTER TABLE komunidad.association_expenses ADD CONSTRAINT fk_expense_submitter
                    FOREIGN KEY (submitted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.association_expenses ADD CONSTRAINT fk_expense_reviewer
                    FOREIGN KEY (decided_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_expense BEFORE DELETE OR TRUNCATE ON komunidad.association_expenses
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_expense_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    required_role text := 'Treasurer';
                    event_at timestamptz;
                    expected_limit bigint;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        event_at := NEW.submitted_at;
                        IF NEW.submitted_by IS DISTINCT FROM actor_id OR NEW.approved IS NOT NULL THEN
                            RAISE EXCEPTION 'Expense requires an identified treasurer and a pending decision' USING ERRCODE = '42501';
                        END IF;
                        SELECT 100 * (v.value::text)::bigint INTO expected_limit
                            FROM komunidad.setting_versions v JOIN komunidad.setting_decisions d
                                ON d.tenant_id = v.tenant_id AND d.version_id = v.id
                            WHERE v.tenant_id = NEW.tenant_id AND v.key = 'expenses.treasurer_limit_pesos'
                                AND d.approved AND greatest(v.requested_effective_at, d.decided_at) <= event_at
                            ORDER BY greatest(v.requested_effective_at, d.decided_at) DESC, v.sequence DESC LIMIT 1;
                        IF NEW.expense_on > (event_at AT TIME ZONE 'Asia/Manila')::date OR
                            NEW.approval_limit_centavos <> coalesce(expected_limit, 2000000) OR
                            NEW.evidence_sha256 <> encode(sha256(NEW.evidence), 'hex') THEN
                            RAISE EXCEPTION 'Expense requires its receipt and applicable approval limit' USING ERRCODE = '23514';
                        END IF;
                    ELSE
                        IF OLD.approved IS NOT NULL OR NEW.approved IS NULL OR
                            (to_jsonb(OLD) - ARRAY['approved', 'decided_by', 'decided_at', 'decision_reason'])
                            IS DISTINCT FROM (to_jsonb(NEW) - ARRAY['approved', 'decided_by', 'decided_at', 'decision_reason']) THEN
                            RAISE EXCEPTION 'Expense submissions and completed decisions are immutable' USING ERRCODE = '23514';
                        END IF;
                        event_at := NEW.decided_at;
                        IF NEW.amount_centavos > NEW.approval_limit_centavos THEN required_role := 'BoardMember'; END IF;
                        IF NEW.decided_by IS DISTINCT FROM actor_id OR (required_role = 'BoardMember' AND NEW.submitted_by = actor_id) THEN
                            RAISE EXCEPTION 'Expense decision requires the assigned approval role' USING ERRCODE = '42501';
                        END IF;
                    END IF;
                    IF NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships
                        WHERE tenant_id = NEW.tenant_id AND user_id = actor_id AND role = required_role
                            AND NOT is_revoked AND starts_at <= event_at AND (ends_at IS NULL OR ends_at > event_at)
                    ) THEN RAISE EXCEPTION 'Expense requires an active officer' USING ERRCODE = '42501'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN TG_OP = 'INSERT' THEN 'expense.recorded' ELSE 'expense.decided' END,
                        'association_expense', NEW.id::text, NULL,
                        jsonb_build_object('expenseOn', NEW.expense_on, 'category', NEW.category, 'fund', NEW.fund,
                            'amountCentavos', NEW.amount_centavos, 'approvalLimitCentavos', NEW.approval_limit_centavos,
                            'evidenceSha256', NEW.evidence_sha256, 'approved', NEW.approved));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_expense_audit() FROM PUBLIC;
                CREATE TRIGGER capture_expense_audit AFTER INSERT OR UPDATE ON komunidad.association_expenses
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_expense_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain expense evidence and decisions with a forward migration.");
    }
}
