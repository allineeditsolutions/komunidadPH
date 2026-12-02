using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BankDepositReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bank_deposits",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    bank = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    reference = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    proof_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    proof = table.Column<byte[]>(type: "bytea", nullable: false),
                    proof_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bank_deposits", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_bank_deposit_amount", "amount_centavos BETWEEN 1 AND 9000000000000");
                    table.CheckConstraint("ck_bank_deposit_details", "length(btrim(bank)) > 0 AND length(btrim(reference)) > 0 AND isfinite(submitted_at)");
                    table.CheckConstraint("ck_bank_deposit_proof", "proof_type IN ('image/png', 'image/jpeg') AND octet_length(proof) BETWEEN 1 AND 2097152 AND proof_sha256 ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_bank_deposits_units_tenant_id_unit_id",
                        columns: x => new { x.tenant_id, x.unit_id },
                        principalSchema: "komunidad",
                        principalTable: "units",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bank_deposit_decisions",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deposit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    approved = table.Column<bool>(type: "boolean", nullable: false),
                    rejection_reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    bank = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    reference = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_on = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bank_deposit_decisions", x => new { x.tenant_id, x.deposit_id });
                    table.CheckConstraint("ck_bank_deposit_decision_date", "isfinite(decided_at) AND decided_on = (decided_at AT TIME ZONE 'Asia/Manila')::date");
                    table.CheckConstraint("ck_bank_deposit_decision_reason", "(approved AND rejection_reason IS NULL) OR (NOT approved AND rejection_reason IS NOT NULL AND length(btrim(rejection_reason)) > 0)");
                    table.ForeignKey(
                        name: "FK_bank_deposit_decisions_bank_deposits_tenant_id_deposit_id",
                        columns: x => new { x.tenant_id, x.deposit_id },
                        principalSchema: "komunidad",
                        principalTable: "bank_deposits",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_bank_deposit_decisions_tenant_id_bank_reference",
                schema: "komunidad",
                table: "bank_deposit_decisions",
                columns: new[] { "tenant_id", "bank", "reference" },
                unique: true,
                filter: "approved");

            migrationBuilder.CreateIndex(
                name: "IX_bank_deposits_tenant_id_sequence",
                schema: "komunidad",
                table: "bank_deposits",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_bank_deposits_tenant_id_unit_id_submitted_by_sequence",
                schema: "komunidad",
                table: "bank_deposits",
                columns: new[] { "tenant_id", "unit_id", "submitted_by", "sequence" });

            migrationBuilder.Sql("""
                DO $$
                DECLARE table_name text;
                BEGIN
                    FOREACH table_name IN ARRAY ARRAY['bank_deposits', 'bank_deposit_decisions'] LOOP
                        EXECUTE format('ALTER TABLE komunidad.%I ENABLE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('ALTER TABLE komunidad.%I FORCE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('CREATE POLICY tenant_isolation ON komunidad.%I
                            USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)
                            WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                        EXECUTE format('GRANT SELECT, INSERT ON komunidad.%I TO komunidad_app', table_name);
                        EXECUTE format('CREATE TRIGGER preserve_bank_deposit BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.%I
                            FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable()', table_name);
                    END LOOP;
                END; $$;
                ALTER TABLE komunidad.bank_deposits ADD CONSTRAINT fk_bank_deposit_submitter
                    FOREIGN KEY (submitted_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.bank_deposit_decisions ADD CONSTRAINT fk_bank_deposit_reviewer
                    FOREIGN KEY (decided_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;

                CREATE FUNCTION komunidad.capture_bank_deposit_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    IF NEW.submitted_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            JOIN komunidad.unit_grants AS grant_record ON grant_record.tenant_id = member.tenant_id
                                AND grant_record.user_id = member.user_id AND grant_record.role = member.role
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = NEW.submitted_by
                                AND member.role = 'Owner' AND NOT member.is_revoked
                                AND member.starts_at <= NEW.submitted_at AND (member.ends_at IS NULL OR member.ends_at > NEW.submitted_at)
                                AND grant_record.unit_id = NEW.unit_id AND grant_record.revoked_at IS NULL
                                AND grant_record.starts_at <= NEW.submitted_at AND (grant_record.ends_at IS NULL OR grant_record.ends_at > NEW.submitted_at)
                        ) THEN
                        RAISE EXCEPTION 'Bank deposit requires an authorized owner' USING ERRCODE = '42501';
                    END IF;
                    IF NEW.proof_sha256 <> encode(sha256(NEW.proof), 'hex') THEN
                        RAISE EXCEPTION 'Bank deposit proof digest does not match' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, 'bank_deposit.submitted', 'bank_deposit', NEW.id::text, NULL,
                        jsonb_build_object('unitId', NEW.unit_id, 'amountCentavos', NEW.amount_centavos, 'proofSha256', NEW.proof_sha256));
                    RETURN NULL;
                END; $$;
                CREATE FUNCTION komunidad.capture_bank_deposit_decision_audit() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    payment komunidad.bank_deposits%ROWTYPE;
                BEGIN
                    IF NEW.decided_by IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = NEW.decided_by
                                AND member.role IN ('Treasurer', 'PropertyManager') AND NOT member.is_revoked
                                AND member.starts_at <= NEW.decided_at AND (member.ends_at IS NULL OR member.ends_at > NEW.decided_at)
                        ) THEN
                        RAISE EXCEPTION 'Bank deposit decision requires an authorized reviewer' USING ERRCODE = '42501';
                    END IF;
                    SELECT * INTO STRICT payment FROM komunidad.bank_deposits WHERE tenant_id = NEW.tenant_id AND id = NEW.deposit_id;
                    IF NEW.bank <> payment.bank OR NEW.reference <> payment.reference OR NEW.decided_at < payment.submitted_at THEN
                        RAISE EXCEPTION 'Bank deposit decision must match its submission' USING ERRCODE = '23514';
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, CASE WHEN NEW.approved THEN 'bank_deposit.verified' ELSE 'bank_deposit.rejected' END,
                        'bank_deposit', NEW.deposit_id::text, NULL, jsonb_build_object('unitId', payment.unit_id,
                            'amountCentavos', payment.amount_centavos, 'decidedOn', NEW.decided_on));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_bank_deposit_audit() FROM PUBLIC;
                REVOKE ALL ON FUNCTION komunidad.capture_bank_deposit_decision_audit() FROM PUBLIC;
                CREATE TRIGGER bank_deposit_audit AFTER INSERT ON komunidad.bank_deposits
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_bank_deposit_audit();
                CREATE TRIGGER bank_deposit_decision_audit AFTER INSERT ON komunidad.bank_deposit_decisions
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_bank_deposit_decision_audit();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain submitted and reviewed deposits with a forward migration.");
    }
}
