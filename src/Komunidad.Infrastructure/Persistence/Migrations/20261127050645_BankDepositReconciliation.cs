using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BankDepositReconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_bank_deposit_decisions_tenant_id_bank_reference",
                schema: "komunidad",
                table: "bank_deposit_decisions");

            migrationBuilder.CreateTable(
                name: "bank_deposit_corrections",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deposit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    corrected_by = table.Column<Guid>(type: "uuid", nullable: false),
                    corrected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    corrected_on = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bank_deposit_corrections", x => new { x.tenant_id, x.deposit_id });
                    table.CheckConstraint("ck_bank_deposit_correction_date", "isfinite(corrected_at) AND corrected_on = (corrected_at AT TIME ZONE 'Asia/Manila')::date");
                    table.CheckConstraint("ck_bank_deposit_correction_reason", "length(btrim(reason)) > 0 AND reason !~ '[[:cntrl:]]'");
                    table.ForeignKey(
                        name: "FK_bank_deposit_corrections_bank_deposit_decisions_tenant_id_d~",
                        columns: x => new { x.tenant_id, x.deposit_id },
                        principalSchema: "komunidad",
                        principalTable: "bank_deposit_decisions",
                        principalColumns: new[] { "tenant_id", "deposit_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bank_deposit_matches",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deposit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    bank = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    statement_on = table.Column<DateOnly>(type: "date", nullable: false),
                    statement_reference = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    amount_centavos = table.Column<long>(type: "bigint", nullable: false),
                    matched_by = table.Column<Guid>(type: "uuid", nullable: false),
                    matched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bank_deposit_matches", x => new { x.tenant_id, x.deposit_id });
                    table.CheckConstraint("ck_bank_deposit_match_date", "isfinite(matched_at) AND isfinite(statement_on) AND statement_on <= (matched_at AT TIME ZONE 'Asia/Manila')::date");
                    table.CheckConstraint("ck_bank_deposit_match_reference", "length(btrim(statement_reference)) > 0");
                    table.ForeignKey(
                        name: "FK_bank_deposit_matches_bank_deposit_decisions_tenant_id_depos~",
                        columns: x => new { x.tenant_id, x.deposit_id },
                        principalSchema: "komunidad",
                        principalTable: "bank_deposit_decisions",
                        principalColumns: new[] { "tenant_id", "deposit_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_bank_deposit_decisions_tenant_id_bank_reference",
                schema: "komunidad",
                table: "bank_deposit_decisions",
                columns: new[] { "tenant_id", "bank", "reference" },
                filter: "approved");

            migrationBuilder.CreateIndex(
                name: "IX_bank_deposit_corrections_tenant_id_id",
                schema: "komunidad",
                table: "bank_deposit_corrections",
                columns: new[] { "tenant_id", "id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_bank_deposit_matches_tenant_id_bank_statement_on_statement_~",
                schema: "komunidad",
                table: "bank_deposit_matches",
                columns: new[] { "tenant_id", "bank", "statement_on", "statement_reference" });

            migrationBuilder.Sql("""
                DO $$
                DECLARE table_name text;
                BEGIN
                    FOREACH table_name IN ARRAY ARRAY['bank_deposit_matches', 'bank_deposit_corrections'] LOOP
                        EXECUTE format('ALTER TABLE komunidad.%I ENABLE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('ALTER TABLE komunidad.%I FORCE ROW LEVEL SECURITY', table_name);
                        EXECUTE format('CREATE POLICY tenant_isolation ON komunidad.%I
                            USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)
                            WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', table_name);
                        EXECUTE format('GRANT SELECT, INSERT ON komunidad.%I TO komunidad_app', table_name);
                        EXECUTE format('CREATE TRIGGER preserve_bank_deposit_adjustment BEFORE UPDATE OR DELETE OR TRUNCATE ON komunidad.%I
                            FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable()', table_name);
                    END LOOP;
                END; $$;
                ALTER TABLE komunidad.bank_deposit_matches ADD CONSTRAINT fk_bank_deposit_match_reviewer
                    FOREIGN KEY (matched_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;
                ALTER TABLE komunidad.bank_deposit_corrections ADD CONSTRAINT fk_bank_deposit_correction_reviewer
                    FOREIGN KEY (corrected_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;

                -- Claims enforce uniqueness for active credits and matches. Corrections release the claims
                -- while the original approval and reconciliation records remain in the audit history.
                CREATE TABLE komunidad.bank_reference_claims (
                    tenant_id uuid NOT NULL,
                    deposit_id uuid NOT NULL,
                    bank varchar(60) NOT NULL,
                    reference varchar(80) NOT NULL,
                    statement_on date NOT NULL,
                    PRIMARY KEY (tenant_id, bank, statement_on, reference),
                    FOREIGN KEY (tenant_id, deposit_id) REFERENCES komunidad.bank_deposit_decisions (tenant_id, deposit_id)
                );
                CREATE INDEX bank_reference_claims_deposit ON komunidad.bank_reference_claims (tenant_id, deposit_id);
                CREATE POLICY deposit_reference_backfill ON komunidad.bank_deposit_decisions FOR SELECT TO komunidad_migrator USING (true);
                INSERT INTO komunidad.bank_reference_claims (tenant_id, deposit_id, bank, reference, statement_on)
                    SELECT tenant_id, deposit_id, bank, reference, '-infinity'::date FROM komunidad.bank_deposit_decisions WHERE approved;
                DROP POLICY deposit_reference_backfill ON komunidad.bank_deposit_decisions;
                ALTER TABLE komunidad.bank_reference_claims ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.bank_reference_claims FORCE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON komunidad.bank_reference_claims
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE FUNCTION komunidad.reserve_verified_deposit_reference() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                BEGIN
                    INSERT INTO komunidad.bank_reference_claims (tenant_id, deposit_id, bank, reference, statement_on)
                        VALUES (NEW.tenant_id, NEW.deposit_id, NEW.bank, NEW.reference, '-infinity'::date);
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.reserve_verified_deposit_reference() FROM PUBLIC;
                CREATE TRIGGER reserve_verified_deposit_reference AFTER INSERT ON komunidad.bank_deposit_decisions
                    FOR EACH ROW WHEN (NEW.approved) EXECUTE FUNCTION komunidad.reserve_verified_deposit_reference();

                CREATE FUNCTION komunidad.capture_bank_deposit_adjustment() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    matching boolean := TG_TABLE_NAME = 'bank_deposit_matches';
                    reviewer uuid;
                    posted_at timestamptz;
                    verified record;
                BEGIN
                    IF matching THEN
                        reviewer := NEW.matched_by;
                        posted_at := NEW.matched_at;
                    ELSE
                        reviewer := NEW.corrected_by;
                        posted_at := NEW.corrected_at;
                    END IF;
                    IF reviewer IS DISTINCT FROM nullif(current_setting('app.actor_id', true), '')::uuid
                        OR NOT EXISTS (
                            SELECT 1 FROM komunidad.memberships AS member
                            WHERE member.tenant_id = NEW.tenant_id AND member.user_id = reviewer
                                AND member.role = 'Treasurer' AND NOT member.is_revoked
                                AND member.starts_at <= posted_at AND (member.ends_at IS NULL OR member.ends_at > posted_at)
                        ) THEN
                        RAISE EXCEPTION 'Deposit adjustment requires the treasurer' USING ERRCODE = '42501';
                    END IF;
                    SELECT deposit.unit_id, deposit.bank, deposit.amount_centavos INTO verified
                    FROM komunidad.bank_deposits AS deposit
                    JOIN komunidad.bank_deposit_decisions AS decision
                        ON deposit.tenant_id = decision.tenant_id AND deposit.id = decision.deposit_id
                    WHERE deposit.tenant_id = NEW.tenant_id AND deposit.id = NEW.deposit_id
                        AND decision.approved AND decision.decided_at <= posted_at;
                    IF NOT FOUND THEN
                        RAISE EXCEPTION 'Deposit adjustment requires an earlier approval' USING ERRCODE = '23514';
                    END IF;

                    UPDATE komunidad.bank_reference_claims SET deposit_id = NEW.deposit_id
                    WHERE tenant_id = NEW.tenant_id AND deposit_id = NEW.deposit_id AND statement_on = '-infinity'::date;
                    IF NOT FOUND THEN
                        RAISE EXCEPTION 'Deposit adjustment requires an active credit' USING ERRCODE = '23514';
                    END IF;
                    IF matching THEN
                        IF NEW.amount_centavos <> verified.amount_centavos OR NEW.bank <> verified.bank THEN
                            RAISE EXCEPTION 'Statement match must equal the approved deposit' USING ERRCODE = '23514';
                        END IF;
                        INSERT INTO komunidad.bank_reference_claims (tenant_id, deposit_id, bank, reference, statement_on)
                            VALUES (NEW.tenant_id, NEW.deposit_id, NEW.bank, NEW.statement_reference, NEW.statement_on);
                    ELSE
                        IF EXISTS (SELECT 1 FROM komunidad.bank_deposit_matches
                            WHERE tenant_id = NEW.tenant_id AND deposit_id = NEW.deposit_id AND matched_at > posted_at) THEN
                            RAISE EXCEPTION 'Deposit correction cannot precede the statement match' USING ERRCODE = '23514';
                        END IF;
                        DELETE FROM komunidad.bank_reference_claims WHERE tenant_id = NEW.tenant_id AND deposit_id = NEW.deposit_id;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id,
                        CASE WHEN matching THEN 'bank_deposit.reconciled' ELSE 'bank_deposit.corrected' END,
                        'bank_deposit', NEW.deposit_id::text, NULL,
                        jsonb_build_object('unitId', verified.unit_id, 'amountCentavos', verified.amount_centavos));
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_bank_deposit_adjustment() FROM PUBLIC;
                CREATE TRIGGER bank_deposit_match_audit AFTER INSERT ON komunidad.bank_deposit_matches
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_bank_deposit_adjustment();
                CREATE TRIGGER bank_deposit_correction_audit AFTER INSERT ON komunidad.bank_deposit_corrections
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_bank_deposit_adjustment();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain bank reconciliation and correction history with a forward migration.");
    }
}
