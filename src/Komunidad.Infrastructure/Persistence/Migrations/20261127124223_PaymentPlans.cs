using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PaymentPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "payment_plans",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_grant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    total_centavos = table.Column<long>(type: "bigint", nullable: false),
                    months = table.Column<int>(type: "integer", nullable: false),
                    first_due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    offered_by = table.Column<Guid>(type: "uuid", nullable: false),
                    offered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    withdrawn_by = table.Column<Guid>(type: "uuid", nullable: true),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_plans", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_payment_plan_response", "(accepted_at IS NULL OR (withdrawn_at IS NULL AND accepted_at >= offered_at))\nAND ((withdrawn_at IS NULL AND withdrawn_by IS NULL) OR (withdrawn_at >= offered_at AND withdrawn_by IS NOT NULL AND withdrawn_at IS NOT NULL))");
                    table.CheckConstraint("ck_payment_plan_terms", "months IN (3, 6, 12) AND total_centavos BETWEEN months AND 9000000000000000 AND isfinite(first_due_on)");
                    table.ForeignKey(
                        name: "FK_payment_plans_unit_grants_tenant_id_unit_id_owner_grant_id",
                        columns: x => new { x.tenant_id, x.unit_id, x.owner_grant_id },
                        principalSchema: "komunidad",
                        principalTable: "unit_grants",
                        principalColumns: new[] { "tenant_id", "unit_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_payment_plans_tenant_id_sequence",
                schema: "komunidad",
                table: "payment_plans",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_plans_tenant_id_unit_id",
                schema: "komunidad",
                table: "payment_plans",
                columns: new[] { "tenant_id", "unit_id" },
                unique: true,
                filter: "withdrawn_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_payment_plans_tenant_id_unit_id_owner_grant_id",
                schema: "komunidad",
                table: "payment_plans",
                columns: new[] { "tenant_id", "unit_id", "owner_grant_id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.payment_plans ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.payment_plans FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.payment_plans
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.payment_plans TO komunidad_app;
                GRANT UPDATE (accepted_at, withdrawn_by, withdrawn_at) ON komunidad.payment_plans TO komunidad_app;
                ALTER TABLE komunidad.payment_plans ADD CONSTRAINT fk_payment_plan_officer
                    FOREIGN KEY (offered_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.payment_plans ADD CONSTRAINT fk_payment_plan_owner
                    FOREIGN KEY (owner_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.payment_plans ADD CONSTRAINT fk_payment_plan_withdrawer
                    FOREIGN KEY (withdrawn_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER preserve_payment_plan BEFORE DELETE OR TRUNCATE ON komunidad.payment_plans
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_payment_plan_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    action text;
                    action_at timestamptz;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        action := 'payment_plan.offered';
                        action_at := NEW.offered_at;
                        IF NEW.offered_by IS DISTINCT FROM actor_id OR NEW.offered_by = NEW.owner_id
                            OR NEW.accepted_at IS NOT NULL OR NEW.withdrawn_at IS NOT NULL OR NEW.first_due_on <>
                                (date_trunc('month', NEW.offered_at AT TIME ZONE 'Asia/Manila') + interval '1 month')::date THEN
                            RAISE EXCEPTION 'Invalid payment plan offer' USING ERRCODE = '23514';
                        END IF;
                    ELSIF OLD.accepted_at IS NOT NULL OR OLD.withdrawn_at IS NOT NULL THEN
                        RAISE EXCEPTION 'Payment plan response is final' USING ERRCODE = '23514';
                    ELSIF NEW.accepted_at IS NOT NULL THEN
                        action := 'payment_plan.accepted';
                        action_at := NEW.accepted_at;
                        IF NEW.owner_id IS DISTINCT FROM actor_id OR (NEW.accepted_at AT TIME ZONE 'Asia/Manila')::date >= NEW.first_due_on THEN
                            RAISE EXCEPTION 'Payment plan acceptance requires its assigned owner and open offer' USING ERRCODE = '42501';
                        END IF;
                    ELSE
                        action := 'payment_plan.withdrawn';
                        action_at := NEW.withdrawn_at;
                        IF NEW.withdrawn_at IS NULL OR NEW.withdrawn_by IS DISTINCT FROM actor_id THEN
                            RAISE EXCEPTION 'Payment plan withdrawal requires the identified officer' USING ERRCODE = '42501';
                        END IF;
                    END IF;

                    IF action <> 'payment_plan.accepted' AND NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships
                        WHERE tenant_id = NEW.tenant_id AND user_id = actor_id AND role IN ('Treasurer', 'PropertyManager')
                            AND NOT is_revoked AND starts_at <= action_at AND (ends_at IS NULL OR ends_at > action_at)
                    ) THEN
                        RAISE EXCEPTION 'Payment plan requires an active officer' USING ERRCODE = '42501';
                    END IF;
                    IF action <> 'payment_plan.withdrawn' AND NOT EXISTS (
                        SELECT 1 FROM komunidad.unit_grants AS grant_record
                        JOIN komunidad.memberships AS member ON member.tenant_id = grant_record.tenant_id
                            AND member.user_id = grant_record.user_id AND member.role = grant_record.role
                        WHERE grant_record.tenant_id = NEW.tenant_id AND grant_record.unit_id = NEW.unit_id
                            AND grant_record.id = NEW.owner_grant_id AND grant_record.user_id = NEW.owner_id
                            AND grant_record.role = 'Owner' AND grant_record.revoked_at IS NULL
                            AND grant_record.starts_at <= action_at AND (grant_record.ends_at IS NULL OR grant_record.ends_at > action_at)
                            AND NOT member.is_revoked AND member.starts_at <= action_at AND (member.ends_at IS NULL OR member.ends_at > action_at)
                    ) THEN
                        RAISE EXCEPTION 'Payment plan requires an active owner grant' USING ERRCODE = '42501';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, action, 'payment_plan', NEW.id::text, NULL,
                        jsonb_build_object('unitId', NEW.unit_id, 'totalCentavos', NEW.total_centavos,
                            'months', NEW.months, 'firstDueOn', NEW.first_due_on));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_payment_plan_audit() FROM PUBLIC;
                CREATE TRIGGER payment_plan_audit AFTER INSERT OR UPDATE ON komunidad.payment_plans
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_payment_plan_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain payment plan offers and decisions with a forward migration.");
    }
}
