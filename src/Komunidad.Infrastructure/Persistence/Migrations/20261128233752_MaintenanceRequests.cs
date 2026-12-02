using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MaintenanceRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "maintenance_requests",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    protected_title = table.Column<string>(type: "text", nullable: false),
                    protected_details = table.Column<string>(type: "text", nullable: true),
                    protected_photo = table.Column<byte[]>(type: "bytea", nullable: true),
                    photo_type = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    photo_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    assignee_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_maintenance_requests", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_maintenance_category", "category IN ('Streetlights', 'Drainage', 'Roads', 'Grounds', 'Security')");
                    table.CheckConstraint("ck_maintenance_photo", "(protected_photo IS NULL AND photo_type IS NULL AND photo_sha256 IS NULL) OR\n(protected_photo IS NOT NULL AND octet_length(protected_photo) BETWEEN 1 AND 2098176\n    AND photo_type IS NOT NULL AND photo_type IN ('image/jpeg', 'image/png')\n    AND photo_sha256 IS NOT NULL AND photo_sha256 ~ '^[a-f0-9]{64}$')");
                    table.CheckConstraint("ck_maintenance_status", "status IN ('New', 'InProgress', 'Resolved') AND\n((revision = 0 AND updated_at IS NULL AND status = 'New' AND assignee_id IS NULL)\n    OR (revision > 0 AND updated_at IS NOT NULL AND updated_at >= requested_at))");
                    table.CheckConstraint("ck_maintenance_text", "length(protected_title) BETWEEN 1 AND 2048\nAND (protected_details IS NULL OR length(protected_details) BETWEEN 1 AND 16384)");
                    table.ForeignKey(
                        name: "FK_maintenance_requests_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_requests_tenant_id_requested_by_sequence",
                schema: "komunidad",
                table: "maintenance_requests",
                columns: new[] { "tenant_id", "requested_by", "sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_requests_tenant_id_sequence",
                schema: "komunidad",
                table: "maintenance_requests",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_requests_tenant_id_unit_id",
                schema: "komunidad",
                table: "maintenance_requests",
                columns: new[] { "tenant_id", "unit_id" });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.maintenance_requests ADD CONSTRAINT fk_maintenance_requester
                    FOREIGN KEY (requested_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.maintenance_requests ADD CONSTRAINT fk_maintenance_assignee
                    FOREIGN KEY (assignee_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;

                CREATE FUNCTION komunidad.maintenance_role(tenant uuid, account uuid, review boolean) RETURNS boolean
                LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp AS $$
                    SELECT EXISTS (
                        SELECT 1 FROM komunidad.memberships m
                        WHERE m.tenant_id = tenant AND m.user_id = account AND NOT m.is_revoked
                            AND m.starts_at <= statement_timestamp() AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                            AND CASE WHEN review THEN m.role IN ('AssociationAdmin', 'PropertyManager', 'BuildingAdministrator', 'AdminStaff')
                                ELSE m.role IN ('Owner', 'Resident') END
                    );
                $$;
                REVOKE ALL ON FUNCTION komunidad.maintenance_role(uuid, uuid, boolean) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.maintenance_role(uuid, uuid, boolean) TO komunidad_app;

                ALTER TABLE komunidad.maintenance_requests ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.maintenance_requests FORCE ROW LEVEL SECURITY;
                CREATE POLICY maintenance_reader ON komunidad.maintenance_requests FOR SELECT
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid AND
                        (komunidad.maintenance_role(tenant_id, nullif(current_setting('app.actor_id', true), '')::uuid, true) OR
                            (requested_by = nullif(current_setting('app.actor_id', true), '')::uuid AND
                                komunidad.maintenance_role(tenant_id, requested_by, false))));
                CREATE POLICY maintenance_requester ON komunidad.maintenance_requests FOR INSERT
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND requested_by = nullif(current_setting('app.actor_id', true), '')::uuid
                        AND komunidad.maintenance_role(tenant_id, requested_by, false) AND revision = 0);
                CREATE POLICY maintenance_reviewer ON komunidad.maintenance_requests FOR UPDATE
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.maintenance_role(tenant_id, nullif(current_setting('app.actor_id', true), '')::uuid, true));
                GRANT SELECT, INSERT ON komunidad.maintenance_requests TO komunidad_app;
                GRANT UPDATE (status, assignee_id, updated_at, revision) ON komunidad.maintenance_requests TO komunidad_app;
                CREATE TRIGGER preserve_maintenance_requests BEFORE DELETE OR TRUNCATE ON komunidad.maintenance_requests
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_maintenance_request() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    action text;
                    submitted_on date := (NEW.requested_at AT TIME ZONE 'Asia/Manila')::date;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NOT EXISTS (
                            SELECT 1 FROM komunidad.unit_grants g
                            JOIN komunidad.memberships m ON m.tenant_id = g.tenant_id AND m.user_id = g.user_id AND m.role = g.role
                            WHERE g.tenant_id = NEW.tenant_id AND g.unit_id = NEW.unit_id AND g.user_id = NEW.requested_by
                                AND g.revoked_at IS NULL AND g.starts_at <= NEW.requested_at
                                AND (g.ends_at IS NULL OR g.ends_at > NEW.requested_at)
                                AND NOT m.is_revoked AND m.starts_at <= NEW.requested_at
                                AND (m.ends_at IS NULL OR m.ends_at > NEW.requested_at)
                                AND (g.role = 'Owner' OR (g.role = 'Resident' AND EXISTS (
                                    SELECT 1 FROM komunidad.unit_occupancies o
                                    WHERE o.tenant_id = g.tenant_id AND o.unit_id = g.unit_id AND o.resident_grant_id = g.id
                                        AND o.relation = 'Tenant' AND o.starts_on <= submitted_on AND o.ends_on > submitted_on
                                )))
                        ) THEN RAISE EXCEPTION 'An eligible unit assignment is required' USING ERRCODE = '42501'; END IF;
                        action := 'maintenance_request.submitted';
                    ELSE
                        IF NEW.revision <> OLD.revision + 1 OR NEW.updated_at < coalesce(OLD.updated_at, OLD.requested_at)
                            OR OLD.status = 'Resolved' OR (NEW.status <> OLD.status AND
                                NOT ((OLD.status = 'New' AND NEW.status = 'InProgress') OR
                                     (OLD.status = 'InProgress' AND NEW.status = 'Resolved'))) THEN
                            RAISE EXCEPTION 'Invalid maintenance request change' USING ERRCODE = '23514';
                        END IF;
                        IF NEW.assignee_id IS NOT NULL AND NEW.assignee_id IS DISTINCT FROM OLD.assignee_id AND
                            NOT komunidad.maintenance_role(NEW.tenant_id, NEW.assignee_id, true) THEN
                            RAISE EXCEPTION 'An active staff account is required' USING ERRCODE = '23514';
                        END IF;
                        action := 'maintenance_request.updated';
                    END IF;

                    PERFORM komunidad.append_audit(NEW.tenant_id, action, 'maintenance_request', NEW.id::text,
                        CASE WHEN TG_OP = 'UPDATE' THEN jsonb_build_object('status', OLD.status, 'assigneeId', OLD.assignee_id) END,
                        jsonb_build_object('status', NEW.status, 'assigneeId', NEW.assignee_id, 'hasPhoto', NEW.photo_type IS NOT NULL));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_maintenance_request() FROM PUBLIC;
                CREATE TRIGGER audit_maintenance_request AFTER INSERT OR UPDATE ON komunidad.maintenance_requests
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_maintenance_request();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain maintenance requests and their audit history with a forward migration.");
    }
}
