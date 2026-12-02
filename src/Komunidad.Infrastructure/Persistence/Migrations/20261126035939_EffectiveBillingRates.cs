using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EffectiveBillingRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "billing_rates",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    target = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    basis = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    rate_class = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    proposed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    proposed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_billing_rates", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_billing_rate_basis", "basis IN ('Flat','PerSqm','PerClass','PerShare') AND\n(basis <> 'PerClass' OR rate_class IS NOT NULL) AND (basis <> 'PerShare' OR target = 'Unit')");
                    table.CheckConstraint("ck_billing_rate_class", "rate_class ~ '^[A-Z0-9][A-Z0-9 ._-]{0,63}$'");
                    table.CheckConstraint("ck_billing_rate_decision", "(approved IS NULL AND decided_by IS NULL AND decided_at IS NULL) OR\n(approved IS NOT NULL AND decided_by IS NOT NULL AND decided_at IS NOT NULL AND\n    decided_by <> proposed_by AND decided_at >= proposed_at)");
                    table.CheckConstraint("ck_billing_rate_target", "target IN ('Unit','Parking','Storage','Other')");
                    table.CheckConstraint("ck_billing_rate_value", "amount_centavos BETWEEN 0 AND 9000000000000 AND isfinite(effective_from)");
                    table.ForeignKey(
                        name: "FK_billing_rates_associations_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "associations",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "billing_rate_resolutions",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_billing_rate_resolutions", x => new { x.tenant_id, x.rate_id });
                    table.CheckConstraint("ck_billing_resolution_content", "octet_length(content) BETWEEN 6 AND 5242880 AND substring(content FROM 1 FOR 5) = decode('255044462d', 'hex')");
                    table.CheckConstraint("ck_billing_resolution_hash", "sha256 = encode(sha256(content), 'hex')");
                    table.ForeignKey(
                        name: "FK_billing_rate_resolutions_billing_rates_tenant_id_rate_id",
                        columns: x => new { x.tenant_id, x.rate_id },
                        principalSchema: "komunidad",
                        principalTable: "billing_rates",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_billing_rates_tenant_id_sequence",
                schema: "komunidad",
                table: "billing_rates",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_billing_rates_tenant_id_target_effective_from",
                schema: "komunidad",
                table: "billing_rates",
                columns: new[] { "tenant_id", "target", "effective_from" },
                unique: true,
                filter: "approved IS DISTINCT FROM FALSE AND rate_class IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_billing_rates_tenant_id_target_rate_class_effective_from",
                schema: "komunidad",
                table: "billing_rates",
                columns: new[] { "tenant_id", "target", "rate_class", "effective_from" },
                unique: true,
                filter: "approved IS DISTINCT FROM FALSE AND rate_class IS NOT NULL");

            migrationBuilder.Sql("""
                DO $$
                DECLARE table_name text;
                BEGIN
                    FOREACH table_name IN ARRAY ARRAY['billing_rates', 'billing_rate_resolutions'] LOOP
                        EXECUTE format('ALTER TABLE komunidad.%I ENABLE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('ALTER TABLE komunidad.%I FORCE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('CREATE POLICY tenant_isolation ON komunidad.%I
                            USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)
                            WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                        EXECUTE format('GRANT SELECT, INSERT ON komunidad.%I TO komunidad_app', table_name);
                    END LOOP;
                END; $$;
                GRANT UPDATE (approved, decided_at, decided_by) ON komunidad.billing_rates TO komunidad_app;
                ALTER TABLE komunidad.billing_rates ADD CONSTRAINT fk_billing_rate_proposer
                    FOREIGN KEY (proposed_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.billing_rates ADD CONSTRAINT fk_billing_rate_decider
                    FOREIGN KEY (decided_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                CREATE TRIGGER billing_rates_keep_history BEFORE DELETE OR TRUNCATE ON komunidad.billing_rates
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();
                CREATE TRIGGER billing_resolutions_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.billing_rate_resolutions
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_billing_rate_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    action text;
                    actor_id uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        IF NEW.proposed_by IS DISTINCT FROM actor_id OR NEW.approved IS NOT NULL OR
                            NEW.effective_from < (NEW.proposed_at AT TIME ZONE 'Asia/Manila')::date THEN
                            RAISE EXCEPTION 'Invalid billing rate proposal' USING ERRCODE = '42501';
                        END IF;
                        action := 'billing_rate.proposed';
                    ELSE
                        IF OLD.approved IS NOT NULL OR NEW.approved IS NULL OR NEW.decided_by IS DISTINCT FROM actor_id OR
                            (NEW.approved AND NEW.effective_from < (NEW.decided_at AT TIME ZONE 'Asia/Manila')::date) THEN
                            RAISE EXCEPTION 'Invalid billing rate decision' USING ERRCODE = '42501';
                        END IF;
                        action := CASE WHEN NEW.approved THEN 'billing_rate.approved' ELSE 'billing_rate.declined' END;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, action, 'billing_rate', NEW.id::text, NULL,
                        jsonb_build_object('target', NEW.target, 'basis', NEW.basis, 'rateClass', NEW.rate_class,
                            'amountCentavos', NEW.amount_centavos, 'effectiveFrom', NEW.effective_from));
                    RETURN NULL;
                END; $$;
                CREATE FUNCTION komunidad.capture_billing_resolution_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM komunidad.billing_rates
                        WHERE tenant_id = NEW.tenant_id AND id = NEW.rate_id AND approved IS TRUE
                        AND decided_by = nullif(current_setting('app.actor_id', true), '')::uuid) THEN
                        RAISE EXCEPTION 'Resolution requires the approving officer' USING ERRCODE = '42501';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'billing_rate.resolution_attached', 'billing_rate',
                        NEW.rate_id::text, NULL, jsonb_build_object('sha256', NEW.sha256, 'bytes', octet_length(NEW.content)));
                    RETURN NULL;
                END; $$;
                CREATE FUNCTION komunidad.ensure_billing_rate_resolution() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM komunidad.billing_rate_resolutions
                        WHERE tenant_id = NEW.tenant_id AND rate_id = NEW.id) THEN
                        RAISE EXCEPTION 'Approved billing rates require resolution evidence' USING ERRCODE = '23514';
                    END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_billing_rate_audit() FROM PUBLIC;
                REVOKE ALL ON FUNCTION komunidad.capture_billing_resolution_audit() FROM PUBLIC;
                REVOKE ALL ON FUNCTION komunidad.ensure_billing_rate_resolution() FROM PUBLIC;
                CREATE TRIGGER billing_rate_audit AFTER INSERT OR UPDATE ON komunidad.billing_rates
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_billing_rate_audit();
                CREATE TRIGGER billing_resolution_audit AFTER INSERT ON komunidad.billing_rate_resolutions
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_billing_resolution_audit();
                CREATE CONSTRAINT TRIGGER billing_rate_require_resolution AFTER UPDATE ON komunidad.billing_rates
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW.approved IS TRUE)
                    EXECUTE FUNCTION komunidad.ensure_billing_rate_resolution();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Retain billing rate history with a forward migration.");
        }
    }
}
