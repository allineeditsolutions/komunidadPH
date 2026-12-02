using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VettedServiceVendors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_maintenance_status",
                schema: "komunidad",
                table: "maintenance_requests");

            migrationBuilder.AddColumn<string>(
                name: "assigned_vendor_name",
                schema: "komunidad",
                table: "maintenance_requests",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "vendor_id",
                schema: "komunidad",
                table: "maintenance_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "service_vendors",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    service = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    rating = table.Column<decimal>(type: "numeric(2,1)", precision: 2, scale: 1, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    documents = table.Column<string>(type: "jsonb", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_vendors", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_vendor_documents", "jsonb_typeof(documents) = 'array' AND jsonb_array_length(documents) BETWEEN 1 AND 12");
                    table.CheckConstraint("ck_vendor_profile", "length(btrim(name)) BETWEEN 1 AND 160 AND length(btrim(service)) BETWEEN 1 AND 120\nAND (rating IS NULL OR rating BETWEEN 1 AND 5) AND revision >= 0");
                    table.ForeignKey(
                        name: "FK_service_vendors_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_maintenance_requests_tenant_id_vendor_id",
                schema: "komunidad",
                table: "maintenance_requests",
                columns: new[] { "tenant_id", "vendor_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_maintenance_assignment",
                schema: "komunidad",
                table: "maintenance_requests",
                sql: "(vendor_id IS NULL AND assigned_vendor_name IS NULL)\nOR (vendor_id IS NOT NULL AND assignee_id IS NULL AND assigned_vendor_name IS NOT NULL\n    AND length(btrim(assigned_vendor_name)) > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_maintenance_status",
                schema: "komunidad",
                table: "maintenance_requests",
                sql: "status IN ('New', 'InProgress', 'Resolved') AND\n((revision = 0 AND updated_at IS NULL AND status = 'New' AND assignee_id IS NULL AND vendor_id IS NULL)\n    OR (revision > 0 AND updated_at IS NOT NULL AND updated_at >= requested_at))");

            migrationBuilder.CreateIndex(
                name: "IX_service_vendors_tenant_id_sequence",
                schema: "komunidad",
                table: "service_vendors",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_maintenance_requests_service_vendors_tenant_id_vendor_id",
                schema: "komunidad",
                table: "maintenance_requests",
                columns: new[] { "tenant_id", "vendor_id" },
                principalSchema: "komunidad",
                principalTable: "service_vendors",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                CREATE FUNCTION komunidad.vendor_directory_reader(tenant uuid, account uuid) RETURNS boolean
                LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp AS $$
                    SELECT komunidad.maintenance_role(tenant, account, true) OR EXISTS (
                        SELECT 1 FROM komunidad.memberships m WHERE m.tenant_id = tenant AND m.user_id = account
                            AND m.role = 'Treasurer' AND NOT m.is_revoked AND m.starts_at <= statement_timestamp()
                            AND (m.ends_at IS NULL OR m.ends_at > statement_timestamp())
                    );
                $$;
                REVOKE ALL ON FUNCTION komunidad.vendor_directory_reader(uuid, uuid) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.vendor_directory_reader(uuid, uuid) TO komunidad_app;

                ALTER TABLE komunidad.service_vendors ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.service_vendors FORCE ROW LEVEL SECURITY;
                CREATE POLICY vendor_reader ON komunidad.service_vendors FOR SELECT
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.vendor_directory_reader(tenant_id, nullif(current_setting('app.actor_id', true), '')::uuid));
                CREATE POLICY vendor_create ON komunidad.service_vendors FOR INSERT
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.maintenance_role(tenant_id, nullif(current_setting('app.actor_id', true), '')::uuid, true));
                CREATE POLICY vendor_update ON komunidad.service_vendors FOR UPDATE
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.maintenance_role(tenant_id, nullif(current_setting('app.actor_id', true), '')::uuid, true));
                GRANT SELECT, INSERT ON komunidad.service_vendors TO komunidad_app;
                GRANT UPDATE (name, service, rating, active, documents, revision) ON komunidad.service_vendors TO komunidad_app;
                CREATE TRIGGER preserve_vendors BEFORE DELETE OR TRUNCATE ON komunidad.service_vendors
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.vendor_eligible(active boolean, documents jsonb) RETURNS boolean
                LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp AS $$
                    SELECT active AND NOT EXISTS (
                        SELECT 1 FROM jsonb_array_elements(documents) d(value)
                        WHERE (d.value->>'required')::boolean AND (
                            NOT (d.value->>'verified')::boolean
                            OR (d.value->>'expiresOn')::date < (statement_timestamp() AT TIME ZONE 'Asia/Manila')::date
                        )
                    );
                $$;
                REVOKE ALL ON FUNCTION komunidad.vendor_eligible(boolean, jsonb) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.vendor_eligible(boolean, jsonb) TO komunidad_app;

                CREATE FUNCTION komunidad.capture_vendor() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    before_state jsonb;
                    action text;
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM jsonb_array_elements(NEW.documents) d(value)
                        WHERE jsonb_typeof(d.value) IS DISTINCT FROM 'object'
                            OR jsonb_typeof(d.value->'name') IS DISTINCT FROM 'string'
                            OR length(btrim(d.value->>'name')) NOT BETWEEN 1 AND 120
                            OR jsonb_typeof(d.value->'required') IS DISTINCT FROM 'boolean'
                            OR jsonb_typeof(d.value->'verified') IS DISTINCT FROM 'boolean'
                            OR coalesce(jsonb_typeof(d.value->'expiresOn'), '') NOT IN ('null', 'string')
                            OR (d.value->>'expiresOn' IS NOT NULL AND (
                                d.value->>'expiresOn' !~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}$'
                                OR (d.value->>'expiresOn')::date NOT BETWEEN DATE '1900-01-01' AND DATE '9998-12-31'
                            ))
                    ) OR NOT EXISTS (SELECT 1 FROM jsonb_array_elements(NEW.documents) d(value) WHERE d.value->'required' = 'true'::jsonb)
                      OR EXISTS (SELECT 1 FROM jsonb_array_elements(NEW.documents) d(value)
                          GROUP BY lower(btrim(d.value->>'name')) HAVING count(*) > 1)
                    THEN RAISE EXCEPTION 'Invalid vendor document checklist' USING ERRCODE = '23514'; END IF;

                    IF TG_OP = 'INSERT' THEN
                        IF NEW.revision <> 0 THEN
                            RAISE EXCEPTION 'Invalid vendor revision' USING ERRCODE = '23514';
                        END IF;
                        action := 'vendor.created';
                    ELSE
                        IF NEW.revision <> OLD.revision + 1 THEN
                            RAISE EXCEPTION 'Invalid vendor revision' USING ERRCODE = '23514';
                        END IF;
                        action := 'vendor.updated';
                        before_state := jsonb_build_object('name', OLD.name, 'service', OLD.service, 'rating', OLD.rating,
                            'active', OLD.active, 'documents', OLD.documents);
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, action, 'service_vendor', NEW.id::text, before_state,
                        jsonb_build_object('name', NEW.name, 'service', NEW.service, 'rating', NEW.rating,
                            'active', NEW.active, 'documents', NEW.documents));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_vendor() FROM PUBLIC;
                CREATE TRIGGER audit_service_vendor AFTER INSERT OR UPDATE ON komunidad.service_vendors
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_vendor();

                GRANT UPDATE (vendor_id, assigned_vendor_name) ON komunidad.maintenance_requests TO komunidad_app;
                CREATE FUNCTION komunidad.capture_vendor_assignment() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.vendor_id IS NOT DISTINCT FROM OLD.vendor_id THEN
                        IF NEW.assigned_vendor_name IS DISTINCT FROM OLD.assigned_vendor_name THEN
                            RAISE EXCEPTION 'Assigned vendor name is a historical snapshot' USING ERRCODE = '23514';
                        END IF;
                        RETURN NEW;
                    END IF;
                    IF NEW.vendor_id IS NOT NULL AND NOT EXISTS (
                        SELECT 1 FROM komunidad.service_vendors v
                        WHERE v.tenant_id = NEW.tenant_id AND v.id = NEW.vendor_id AND v.name = NEW.assigned_vendor_name
                            AND komunidad.vendor_eligible(v.active, v.documents)
                    ) THEN RAISE EXCEPTION 'Vendor is ineligible for a new assignment'
                        USING ERRCODE = '23514', CONSTRAINT = 'ck_maintenance_vendor_eligible'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'maintenance_request.vendor_assignment_changed',
                        'maintenance_request', NEW.id::text, jsonb_build_object('vendorId', OLD.vendor_id),
                        jsonb_build_object('vendorId', NEW.vendor_id));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_vendor_assignment() FROM PUBLIC;
                CREATE TRIGGER audit_maintenance_vendor AFTER UPDATE OF vendor_id, assigned_vendor_name ON komunidad.maintenance_requests
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_vendor_assignment();

                CREATE POLICY vendor_job_count_reader ON komunidad.maintenance_requests FOR SELECT TO komunidad_migrator
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND current_setting('app.vendor_job_counts', true) = 'on');
                CREATE FUNCTION komunidad.vendor_completed_jobs(vendor_ids uuid[])
                RETURNS TABLE ("Id" uuid, "Jobs" bigint)
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
                    actor uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF coalesce(cardinality(vendor_ids), 0) NOT BETWEEN 1 AND 20 OR
                        NOT komunidad.vendor_directory_reader(tenant, actor) THEN
                        RAISE EXCEPTION 'Vendor directory access required' USING ERRCODE = '42501';
                    END IF;
                    PERFORM set_config('app.vendor_job_counts', 'on', true);
                    RETURN QUERY SELECT r.vendor_id, count(*) FROM komunidad.maintenance_requests r
                        WHERE r.tenant_id = tenant AND r.vendor_id = ANY(vendor_ids) AND r.status = 'Resolved'
                        GROUP BY r.vendor_id;
                    PERFORM set_config('app.vendor_job_counts', '', true);
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.vendor_completed_jobs(uuid[]) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.vendor_completed_jobs(uuid[]) TO komunidad_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain vendor records and their assignment history with a forward migration.");
    }
}
