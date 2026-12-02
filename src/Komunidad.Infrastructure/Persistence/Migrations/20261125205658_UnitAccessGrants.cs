using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UnitAccessGrants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_invitation_role",
                schema: "komunidad",
                table: "invitations");

            migrationBuilder.CreateTable(
                name: "units",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_units", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_unit_code", "code ~ '^[A-Z0-9][A-Z0-9 ._-]{0,63}$'");
                    table.ForeignKey(
                        name: "FK_units_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "unit_grants",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_unit_grants", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_unit_grant_dates", "(role = 'Owner' OR ends_at IS NOT NULL) AND (ends_at IS NULL OR ends_at > starts_at)");
                    table.CheckConstraint("ck_unit_grant_role", "role IN ('Owner', 'Resident', 'AuthorizedRepresentative')");
                    table.ForeignKey(
                        name: "FK_unit_grants_memberships_tenant_id_user_id_role",
                        columns: x => new { x.tenant_id, x.user_id, x.role },
                        principalSchema: "komunidad",
                        principalTable: "memberships",
                        principalColumns: new[] { "tenant_id", "user_id", "role" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_unit_grants_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitation_role",
                schema: "komunidad",
                table: "invitations",
                sql: "role IN ('AssociationAdmin', 'Treasurer', 'BuildingAdministrator', 'AdminStaff', 'BoardMember', 'AuditCommittee', 'PropertyManager', 'DeveloperRepresentative', 'Owner', 'Resident', 'Guard', 'AuthorizedRepresentative')");

            migrationBuilder.CreateIndex(
                name: "IX_unit_grants_tenant_id_unit_id_sequence",
                schema: "komunidad",
                table: "unit_grants",
                columns: new[] { "tenant_id", "unit_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_unit_grants_tenant_id_user_id_role_unit_id",
                schema: "komunidad",
                table: "unit_grants",
                columns: new[] { "tenant_id", "user_id", "role", "unit_id" });

            migrationBuilder.CreateIndex(
                name: "IX_units_tenant_id_code",
                schema: "komunidad",
                table: "units",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_units_tenant_id_sequence",
                schema: "komunidad",
                table: "units",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.units ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.units FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.units
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                ALTER TABLE komunidad.unit_grants ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.unit_grants FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.unit_grants
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.units TO komunidad_app;
                GRANT SELECT, INSERT, UPDATE (revoked_at) ON komunidad.unit_grants TO komunidad_app;

                CREATE FUNCTION komunidad.capture_unit_access_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF TG_TABLE_NAME = 'units' THEN
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'unit.created', 'unit', NEW.id::text,
                            NULL, jsonb_build_object('code', '[redacted]'));
                    ELSE
                        IF TG_OP = 'UPDATE' AND (OLD.revoked_at IS NOT NULL OR NEW.revoked_at IS NULL) THEN
                            RAISE EXCEPTION 'Unit access grants can only be revoked once' USING ERRCODE = '42501';
                        END IF;
                        PERFORM komunidad.append_audit(NEW.tenant_id,
                            CASE WHEN TG_OP = 'INSERT' THEN 'unit_grant.issued' ELSE 'unit_grant.revoked' END,
                            'unit_grant', NEW.id::text, NULL, jsonb_build_object('unitId', NEW.unit_id,
                                'userId', NEW.user_id, 'role', NEW.role,
                                'startsAtMicros', (extract(epoch FROM NEW.starts_at) * 1000000)::bigint,
                                'endsAtMicros', (extract(epoch FROM NEW.ends_at) * 1000000)::bigint,
                                'revokedAtMicros', (extract(epoch FROM NEW.revoked_at) * 1000000)::bigint));
                    END IF;
                    RETURN NULL;
                END;
                $$;
                REVOKE ALL ON FUNCTION komunidad.capture_unit_access_audit() FROM PUBLIC;
                CREATE TRIGGER unit_audit AFTER INSERT ON komunidad.units
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_unit_access_audit();
                CREATE TRIGGER unit_grant_audit AFTER INSERT OR UPDATE ON komunidad.unit_grants
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_unit_access_audit();

                CREATE FUNCTION komunidad.revoke_changed_membership_unit_grants() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    UPDATE komunidad.unit_grants SET revoked_at = clock_timestamp()
                    WHERE tenant_id = OLD.tenant_id AND user_id = OLD.user_id AND role = OLD.role
                      AND revoked_at IS NULL;
                    RETURN NULL;
                END;
                $$;
                REVOKE ALL ON FUNCTION komunidad.revoke_changed_membership_unit_grants() FROM PUBLIC;
                CREATE TRIGGER unit_grant_membership_changed AFTER UPDATE ON komunidad.memberships
                    FOR EACH ROW WHEN ((OLD.is_revoked, OLD.starts_at, OLD.ends_at)
                        IS DISTINCT FROM (NEW.is_revoked, NEW.starts_at, NEW.ends_at))
                    EXECUTE FUNCTION komunidad.revoke_changed_membership_unit_grants();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain unit grant history with a forward migration.");
        }
    }
}
