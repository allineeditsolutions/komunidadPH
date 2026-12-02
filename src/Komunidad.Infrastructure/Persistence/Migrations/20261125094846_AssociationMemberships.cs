using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssociationMemberships : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "memberships",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_revoked = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_memberships", x => new { x.tenant_id, x.user_id, x.role });
                    table.CheckConstraint("ck_membership_dates", "ends_at IS NULL OR ends_at > starts_at");
                    table.CheckConstraint("ck_membership_officer_term", "role IN ('Owner', 'AuthorizedRepresentative', 'Resident', 'Guard', 'Vendor') OR ends_at IS NOT NULL");
                    table.CheckConstraint("ck_membership_role", "role IN ('AssociationAdmin', 'Treasurer', 'BuildingAdministrator', 'AdminStaff', 'BoardMember', 'AuditCommittee', 'PropertyManager', 'DeveloperRepresentative', 'Support', 'Owner', 'AuthorizedRepresentative', 'Resident', 'Guard', 'Vendor')");
                    table.ForeignKey(
                        name: "FK_memberships_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.memberships ADD CONSTRAINT fk_membership_user
                    FOREIGN KEY (user_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.memberships ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.memberships FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.memberships
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT, UPDATE, DELETE ON komunidad.memberships TO komunidad_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "memberships",
                schema: "komunidad");
        }
    }
}
