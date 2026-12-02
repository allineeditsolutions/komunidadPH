using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AuditedSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "setting_snapshots",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    captured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_setting_snapshots", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_setting_snapshots_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "setting_versions",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    layer = table.Column<int>(type: "integer", nullable: false),
                    value = table.Column<string>(type: "jsonb", nullable: false),
                    proposed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    proposed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_effective_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_setting_versions", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_setting_version_catalog", "(key = 'association.unit_label' AND layer = 2 AND value IN ('\"Lot\"'::jsonb, '\"Unit\"'::jsonb)) OR\n(key = 'billing.grace_days' AND layer = 2 AND value::text ~ '^[0-9]+$' AND value <= '60'::jsonb) OR\n(key = 'payments.association_absorbs_fee' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR\n(key = 'payments.convenience_fee_enabled' AND layer = 3 AND jsonb_typeof(value) = 'boolean')");
                    table.CheckConstraint("ck_setting_version_layer", "layer IN (2, 3)");
                    table.CheckConstraint("ck_setting_version_reason", "reason IN ('routine_update', 'board_decision', 'policy_change', 'correction')");
                    table.CheckConstraint("ck_setting_version_time", "requested_effective_at IS NULL OR requested_effective_at >= proposed_at");
                    table.ForeignKey(
                        name: "FK_setting_versions_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "setting_decisions",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_setting_decisions", x => new { x.tenant_id, x.version_id });
                    table.ForeignKey(
                        name: "FK_setting_decisions_setting_versions_tenant_id_version_id",
                        columns: x => new { x.tenant_id, x.version_id },
                        principalSchema: "komunidad",
                        principalTable: "setting_versions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_setting_versions_tenant_id_key_sequence",
                schema: "komunidad",
                table: "setting_versions",
                columns: new[] { "tenant_id", "key", "sequence" });

            migrationBuilder.CreateIndex(
                name: "IX_setting_versions_tenant_id_sequence",
                schema: "komunidad",
                table: "setting_versions",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                DO $$
                DECLARE name text;
                BEGIN
                    FOREACH name IN ARRAY ARRAY['setting_versions', 'setting_decisions', 'setting_snapshots'] LOOP
                        EXECUTE format('ALTER TABLE komunidad.%I ENABLE ROW LEVEL SECURITY', name);
                        EXECUTE format('ALTER TABLE komunidad.%I FORCE ROW LEVEL SECURITY', name);
                        EXECUTE format('CREATE POLICY tenant_isolation ON komunidad.%I
                            USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)
                            WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', name);
                        EXECUTE format('GRANT SELECT, INSERT ON komunidad.%I TO komunidad_app', name);
                        EXECUTE format('CREATE TRIGGER settings_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.%I
                            FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable()', name);
                    END LOOP;
                END;
                $$;
                ALTER TABLE komunidad.setting_versions ADD CONSTRAINT fk_setting_proposer
                    FOREIGN KEY (proposed_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.setting_decisions ADD CONSTRAINT fk_setting_decider
                    FOREIGN KEY (decided_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;

                CREATE FUNCTION komunidad.capture_settings_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE version_row komunidad.setting_versions%ROWTYPE;
                BEGIN
                    IF TG_TABLE_NAME = 'setting_versions' THEN
                        IF NEW.proposed_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid THEN
                            RAISE EXCEPTION 'Setting proposals require the identified actor' USING ERRCODE = '42501';
                        END IF;
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'settings.proposed', 'setting_version', NEW.id::text, NULL,
                            jsonb_build_object('key', NEW.key, 'layer', NEW.layer, 'value', NEW.value, 'reason', NEW.reason,
                                'requestedEffectiveAtMicros', (extract(epoch FROM NEW.requested_effective_at) * 1000000)::bigint));
                    ELSIF TG_TABLE_NAME = 'setting_decisions' THEN
                        SELECT * INTO STRICT version_row FROM komunidad.setting_versions
                        WHERE tenant_id = NEW.tenant_id AND id = NEW.version_id;
                        IF NEW.decided_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid OR
                           NEW.decided_at < version_row.proposed_at OR
                           (version_row.layer = 3 AND NEW.decided_by = version_row.proposed_by) OR
                           (version_row.layer = 2 AND (NOT NEW.approved OR NEW.decided_by <> version_row.proposed_by)) THEN
                            RAISE EXCEPTION 'Invalid setting decision' USING ERRCODE = '42501';
                        END IF;
                        PERFORM komunidad.append_audit(NEW.tenant_id,
                            CASE WHEN NEW.approved THEN 'settings.approved' ELSE 'settings.rejected' END,
                            'setting_version', NEW.version_id::text, NULL,
                            jsonb_build_object('key', version_row.key, 'reason', version_row.reason,
                                'decidedAtMicros', (extract(epoch FROM NEW.decided_at) * 1000000)::bigint,
                                'effectiveAtMicros', CASE WHEN NEW.approved THEN
                                    (extract(epoch FROM greatest(NEW.decided_at, version_row.requested_effective_at)) * 1000000)::bigint END));
                    ELSE
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'settings.snapshot_captured', 'setting_snapshot', NEW.id::text,
                            NULL, jsonb_build_object('capturedAtMicros', (extract(epoch FROM NEW.captured_at) * 1000000)::bigint));
                    END IF;
                    RETURN NULL;
                END;
                $$;
                REVOKE ALL ON FUNCTION komunidad.capture_settings_audit() FROM PUBLIC;
                CREATE TRIGGER setting_version_audit AFTER INSERT ON komunidad.setting_versions
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_settings_audit();
                CREATE TRIGGER setting_decision_audit AFTER INSERT ON komunidad.setting_decisions
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_settings_audit();
                CREATE TRIGGER setting_snapshot_audit AFTER INSERT ON komunidad.setting_snapshots
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_settings_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain configuration history with a forward migration.");
        }
    }
}
