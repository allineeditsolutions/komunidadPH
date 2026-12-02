using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssociationBootstrap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_invitation_purpose",
                schema: "komunidad",
                table: "invitations");

            migrationBuilder.AlterColumn<Guid>(
                name: "issued_by",
                schema: "komunidad",
                table: "invitations",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateIndex(
                name: "IX_invitations_pending_bootstrap",
                schema: "komunidad",
                table: "invitations",
                column: "tenant_id",
                unique: true,
                filter: "issued_by IS NULL AND accepted_at IS NULL AND revoked_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitation_purpose",
                schema: "komunidad",
                table: "invitations",
                sql: "(issued_by IS NOT NULL AND purpose IN ('onboarding', 'officer_turnover', 'role_change')) OR (issued_by IS NULL AND purpose = 'association_bootstrap' AND role = 'AssociationAdmin')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Use a forward migration to retain initial administrator invitation records.");
        }
    }
}
