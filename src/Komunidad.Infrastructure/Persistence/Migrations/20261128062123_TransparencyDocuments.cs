using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TransparencyDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "transparency_documents",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    pdf = table.Column<byte[]>(type: "bytea", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    published_by = table.Column<Guid>(type: "uuid", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_by = table.Column<Guid>(type: "uuid", nullable: true),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transparency_documents", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_transparency_document_details", "length(btrim(title)) > 0 AND category IN ('FinancialStatement', 'Budget', 'Bylaws', 'Other')\nAND octet_length(pdf) BETWEEN 12 AND 5242880 AND sha256 ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("ck_transparency_document_withdrawal", "(withdrawn_at IS NULL AND withdrawn_by IS NULL) OR\n(withdrawn_at IS NOT NULL AND withdrawn_by IS NOT NULL AND withdrawn_at >= published_at)");
                    table.ForeignKey(
                        name: "FK_transparency_documents_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_transparency_documents_tenant_id_sequence",
                schema: "komunidad",
                table: "transparency_documents",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.transparency_documents ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.transparency_documents FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.transparency_documents
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
                GRANT SELECT, INSERT ON komunidad.transparency_documents TO komunidad_app;
                GRANT UPDATE (withdrawn_by, withdrawn_at) ON komunidad.transparency_documents TO komunidad_app;
                CREATE TRIGGER preserve_transparency_documents BEFORE DELETE OR TRUNCATE ON komunidad.transparency_documents
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_transparency_document() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    event_at timestamptz;
                    event_actor uuid;
                    action text;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.withdrawn_at IS NOT NULL OR NEW.sha256 <> encode(sha256(NEW.pdf), 'hex') THEN
                            RAISE EXCEPTION 'Invalid initial document publication' USING ERRCODE = '23514';
                        END IF;
                        event_at := NEW.published_at;
                        event_actor := NEW.published_by;
                        action := 'transparency_document.published';
                    ELSE
                        IF OLD.withdrawn_at IS NOT NULL OR NEW.withdrawn_at IS NULL OR
                            ROW(NEW.tenant_id, NEW.id, NEW.sequence, NEW.title, NEW.category, NEW.pdf, NEW.sha256, NEW.published_by, NEW.published_at)
                            IS DISTINCT FROM
                            ROW(OLD.tenant_id, OLD.id, OLD.sequence, OLD.title, OLD.category, OLD.pdf, OLD.sha256, OLD.published_by, OLD.published_at) THEN
                            RAISE EXCEPTION 'A published document can only be withdrawn' USING ERRCODE = '23514';
                        END IF;
                        event_at := NEW.withdrawn_at;
                        event_actor := NEW.withdrawn_by;
                        action := 'transparency_document.withdrawn';
                    END IF;
                    IF actor_id IS NULL OR event_actor IS DISTINCT FROM actor_id OR NOT EXISTS (
                        SELECT 1 FROM komunidad.memberships WHERE tenant_id = NEW.tenant_id AND user_id = actor_id
                            AND role = 'BoardMember' AND NOT is_revoked AND starts_at <= event_at AND (ends_at IS NULL OR ends_at > event_at)
                    ) THEN RAISE EXCEPTION 'Publication requires an active board member' USING ERRCODE = '42501'; END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, action, 'transparency_document', NEW.id::text, NULL,
                        jsonb_build_object('category', NEW.category, 'sha256', NEW.sha256, 'eventAt', event_at));
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_transparency_document() FROM PUBLIC;
                CREATE TRIGGER audit_transparency_document AFTER INSERT OR UPDATE ON komunidad.transparency_documents
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_transparency_document();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "transparency_documents",
                schema: "komunidad");
            migrationBuilder.Sql("DROP FUNCTION komunidad.capture_transparency_document()");
        }
    }
}
