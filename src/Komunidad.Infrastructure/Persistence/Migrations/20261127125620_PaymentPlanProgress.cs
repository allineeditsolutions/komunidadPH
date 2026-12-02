using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PaymentPlanProgress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payment_plans_tenant_id_unit_id",
                schema: "komunidad",
                table: "payment_plans");

            migrationBuilder.CreateIndex(
                name: "IX_payment_plans_tenant_id_unit_id",
                schema: "komunidad",
                table: "payment_plans",
                columns: new[] { "tenant_id", "unit_id" },
                unique: true,
                filter: "withdrawn_at IS NULL AND accepted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain successive payment plan agreements with a forward migration.");
    }
}
