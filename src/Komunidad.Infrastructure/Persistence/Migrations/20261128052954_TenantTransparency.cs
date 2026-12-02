using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantTransparency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions",
                sql: "(key = 'association.unit_label' AND layer = 2 AND value IN ('\"Lot\"'::jsonb, '\"Unit\"'::jsonb)) OR\n(key = 'transparency.tenants_enabled' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR\n(key = 'billing.grace_days' AND layer = 2 AND value::text ~ '^[0-9]+$' AND value <= '60'::jsonb) OR\n(key = 'expenses.treasurer_limit_pesos' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100000000'::jsonb) OR\n(key = 'billing.monthly_penalty_percent' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100'::jsonb) OR\n(key = 'billing.scheduled_day' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '28'::jsonb) OR\n(key = 'payments.association_absorbs_fee' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR\n(key = 'payments.convenience_fee_enabled' AND layer = 3 AND jsonb_typeof(value) = 'boolean') OR\n(layer = 3 AND jsonb_typeof(value) = 'boolean' AND key IN (\n    'role_permissions.board_member.audit.read', 'role_permissions.treasurer.audit.read',\n    'role_permissions.owner.unit.read', 'role_permissions.resident.unit.read',\n    'role_permissions.authorized_representative.unit.read'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_setting_version_catalog",
                schema: "komunidad",
                table: "setting_versions",
                sql: "(key = 'association.unit_label' AND layer = 2 AND value IN ('\"Lot\"'::jsonb, '\"Unit\"'::jsonb)) OR\n(key = 'billing.grace_days' AND layer = 2 AND value::text ~ '^[0-9]+$' AND value <= '60'::jsonb) OR\n(key = 'expenses.treasurer_limit_pesos' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100000000'::jsonb) OR\n(key = 'billing.monthly_penalty_percent' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '100'::jsonb) OR\n(key = 'billing.scheduled_day' AND layer = 3 AND value::text ~ '^[0-9]+$' AND value <= '28'::jsonb) OR\n(key = 'payments.association_absorbs_fee' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR\n(key = 'payments.convenience_fee_enabled' AND layer = 3 AND jsonb_typeof(value) = 'boolean') OR\n(layer = 3 AND jsonb_typeof(value) = 'boolean' AND key IN (\n    'role_permissions.board_member.audit.read', 'role_permissions.treasurer.audit.read',\n    'role_permissions.owner.unit.read', 'role_permissions.resident.unit.read',\n    'role_permissions.authorized_representative.unit.read'))");
        }
    }
}
