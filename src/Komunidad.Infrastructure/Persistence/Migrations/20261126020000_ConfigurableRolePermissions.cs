using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ConfigurableRolePermissions : Migration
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
                sql: """
                    (key = 'association.unit_label' AND layer = 2 AND value IN ('"Lot"'::jsonb, '"Unit"'::jsonb)) OR
                    (key = 'billing.grace_days' AND layer = 2 AND value::text ~ '^[0-9]+$' AND value <= '60'::jsonb) OR
                    (key = 'payments.association_absorbs_fee' AND layer = 2 AND jsonb_typeof(value) = 'boolean') OR
                    (key = 'payments.convenience_fee_enabled' AND layer = 3 AND jsonb_typeof(value) = 'boolean') OR
                    (layer = 3 AND jsonb_typeof(value) = 'boolean' AND key IN (
                        'role_permissions.board_member.audit.read', 'role_permissions.treasurer.audit.read',
                        'role_permissions.owner.unit.read', 'role_permissions.resident.unit.read',
                        'role_permissions.authorized_representative.unit.read'))
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain audited role permission versions with a forward migration.");
    }
}
