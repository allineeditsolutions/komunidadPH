using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialTenancy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "komunidad");

            migrationBuilder.CreateTable(
                name: "associations",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    association_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_associations", x => x.tenant_id);
                    table.CheckConstraint("ck_associations_name", "length(btrim(name)) > 0");
                    table.CheckConstraint("ck_associations_tenant", "tenant_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("ck_associations_type", "association_type IN ('Hoa', 'Condominium')");
                });

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.associations ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.associations FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.associations
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT, UPDATE, DELETE ON komunidad.associations TO komunidad_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "associations",
                schema: "komunidad");
        }
    }
}
