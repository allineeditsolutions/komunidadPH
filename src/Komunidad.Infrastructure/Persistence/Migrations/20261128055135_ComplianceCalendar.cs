using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ComplianceCalendar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "compliance_deadlines",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    responsible = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    reminder_days = table.Column<int>(type: "integer", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_compliance_deadlines", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_compliance_deadline_details", "length(btrim(title)) > 0 AND length(btrim(responsible)) > 0\nAND source IN ('Regulatory', 'Bylaws', 'Contract', 'Vendor', 'Internal')\nAND due_on BETWEEN '1900-01-01' AND '2100-12-31' AND reminder_days BETWEEN 0 AND 90\nAND revision >= 1 AND (completed_at IS NULL OR completed_at <= updated_at)");
                    table.ForeignKey(
                        name: "FK_compliance_deadlines_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_compliance_deadlines_tenant_id_due_on_id",
                schema: "komunidad",
                table: "compliance_deadlines",
                columns: new[] { "tenant_id", "due_on", "id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.compliance_deadlines ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.compliance_deadlines FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.compliance_deadlines
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.compliance_deadlines TO komunidad_app;
                GRANT UPDATE (title, source, responsible, due_on, reminder_days, completed_at, updated_at, revision)
                    ON komunidad.compliance_deadlines TO komunidad_app;
                CREATE TRIGGER preserve_compliance_deadlines BEFORE DELETE OR TRUNCATE ON komunidad.compliance_deadlines
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_compliance_deadline() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    action text;
                    previous jsonb;
                BEGIN
                    IF actor_id IS NULL OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships WHERE tenant_id = NEW.tenant_id AND user_id = actor_id
                            AND role IN ('AssociationAdmin', 'BoardMember', 'PropertyManager') AND NOT is_revoked
                            AND starts_at <= NEW.updated_at AND (ends_at IS NULL OR ends_at > NEW.updated_at)
                    ) THEN RAISE EXCEPTION 'Compliance updates require an active managing officer' USING ERRCODE = '42501'; END IF;

                    IF TG_OP = 'INSERT' THEN
                        IF NEW.revision <> 1 OR NEW.completed_at IS NOT NULL THEN
                            RAISE EXCEPTION 'Compliance deadlines begin open at revision 1' USING ERRCODE = '23514';
                        END IF;
                        action := 'compliance_deadline.created';
                    ELSE
                        IF NEW.tenant_id <> OLD.tenant_id OR NEW.id <> OLD.id OR NEW.revision <> OLD.revision + 1
                            OR NEW.updated_at < OLD.updated_at OR
                            (NEW.completed_at IS DISTINCT FROM OLD.completed_at AND NEW.completed_at IS NOT NULL
                                AND (OLD.completed_at IS NOT NULL OR NEW.completed_at IS DISTINCT FROM NEW.updated_at)) THEN
                            RAISE EXCEPTION 'Invalid compliance deadline revision or completion date' USING ERRCODE = '23514';
                        END IF;
                        action := CASE WHEN OLD.completed_at IS NULL AND NEW.completed_at IS NOT NULL
                            THEN 'compliance_deadline.completed'
                            WHEN OLD.completed_at IS NOT NULL AND NEW.completed_at IS NULL THEN 'compliance_deadline.reopened'
                            ELSE 'compliance_deadline.updated' END;
                        previous := jsonb_build_object('source', OLD.source, 'dueOn', OLD.due_on,
                            'reminderDays', OLD.reminder_days, 'completed', OLD.completed_at IS NOT NULL, 'revision', OLD.revision);
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, action, 'compliance_deadline', NEW.id::text, previous,
                        jsonb_build_object('source', NEW.source, 'dueOn', NEW.due_on,
                            'reminderDays', NEW.reminder_days, 'completed', NEW.completed_at IS NOT NULL, 'revision', NEW.revision));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_compliance_deadline() FROM PUBLIC;
                CREATE TRIGGER audit_compliance_deadline AFTER INSERT OR UPDATE ON komunidad.compliance_deadlines
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_compliance_deadline();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "compliance_deadlines",
                schema: "komunidad");
            migrationBuilder.Sql("DROP FUNCTION komunidad.capture_compliance_deadline()");
        }
    }
}
