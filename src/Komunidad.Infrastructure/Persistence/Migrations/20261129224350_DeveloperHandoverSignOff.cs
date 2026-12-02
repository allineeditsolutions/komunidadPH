using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Komunidad.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeveloperHandoverSignOff : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "developer_handover_reviews",
                schema: "komunidad",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    prepared_by = table.Column<Guid>(type: "uuid", nullable: false),
                    prepared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    snapshot_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    readiness = table.Column<int>(type: "integer", nullable: false),
                    open_items = table.Column<int>(type: "integer", nullable: false),
                    archive_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    archive = table.Column<byte[]>(type: "bytea", nullable: false),
                    certified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    certified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    president_id = table.Column<Guid>(type: "uuid", nullable: true),
                    treasurer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    board_resolution = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    approved_on = table.Column<DateOnly>(type: "date", nullable: true),
                    president_signed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    treasurer_signed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cutoff_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_developer_handover_reviews", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_developer_handover_certification", "(certified_by IS NULL AND certified_at IS NULL AND president_id IS NULL AND treasurer_id IS NULL AND\n    board_resolution IS NULL AND approved_on IS NULL AND president_signed_at IS NULL AND treasurer_signed_at IS NULL)\nOR (certified_by IS NOT NULL AND certified_at >= prepared_at AND certified_at IS NOT NULL AND\n    president_id IS NOT NULL AND treasurer_id IS NOT NULL AND president_id <> treasurer_id AND\n    board_resolution IS NOT NULL AND length(btrim(board_resolution)) > 0 AND board_resolution !~ '[[:cntrl:]]' AND\n    approved_on IS NOT NULL AND approved_on BETWEEN DATE '1900-01-01' AND DATE '9998-12-31' AND readiness = 100 AND open_items = 0)");
                    table.CheckConstraint("ck_developer_handover_review_archive", "octet_length(archive) BETWEEN 22 AND 67108864 AND archive_sha256 = encode(sha256(archive), 'hex')");
                    table.CheckConstraint("ck_developer_handover_review_snapshot", "isfinite(snapshot_at) AND isfinite(prepared_at) AND snapshot_at <= prepared_at AND readiness BETWEEN 0 AND 100 AND open_items BETWEEN 0 AND 9");
                    table.CheckConstraint("ck_developer_handover_signatures", "(president_signed_at IS NULL OR president_signed_at >= certified_at) AND\n(treasurer_signed_at IS NULL OR treasurer_signed_at >= certified_at) AND\n(cutoff_at IS NOT NULL) = (president_signed_at IS NOT NULL AND treasurer_signed_at IS NOT NULL) AND\n(cutoff_at IS NULL OR cutoff_at = greatest(president_signed_at, treasurer_signed_at,\n    approved_on::timestamp AT TIME ZONE 'Asia/Manila'))");
                    table.ForeignKey(
                        name: "FK_developer_handover_reviews_developer_projects_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "komunidad",
                        principalTable: "developer_projects",
                        principalColumn: "tenant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_developer_handover_final",
                schema: "komunidad",
                table: "developer_handover_reviews",
                column: "tenant_id",
                unique: true,
                filter: "cutoff_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_developer_handover_reviews_tenant_id_sequence",
                schema: "komunidad",
                table: "developer_handover_reviews",
                columns: new[] { "tenant_id", "sequence" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE komunidad.developer_handover_reviews ENABLE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.developer_handover_reviews FORCE ROW LEVEL SECURITY;
                ALTER TABLE komunidad.developer_handover_reviews
                    ADD FOREIGN KEY (prepared_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT,
                    ADD FOREIGN KEY (certified_by) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT,
                    ADD FOREIGN KEY (president_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT,
                    ADD FOREIGN KEY (treasurer_id) REFERENCES identity."AspNetUsers" ("Id") ON DELETE RESTRICT;

                CREATE FUNCTION komunidad.handover_actor_has_role(roles text[], active_at timestamptz) RETURNS boolean
                LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp AS $$
                    SELECT EXISTS (SELECT 1 FROM komunidad.memberships m
                        WHERE m.tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                            AND m.user_id = nullif(current_setting('app.actor_id', true), '')::uuid
                            AND m.role = ANY(roles) AND NOT m.is_revoked AND m.starts_at <= active_at
                            AND (m.ends_at IS NULL OR m.ends_at > active_at));
                $$;
                REVOKE ALL ON FUNCTION komunidad.handover_actor_has_role(text[], timestamptz) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.handover_actor_has_role(text[], timestamptz) TO komunidad_app;

                CREATE POLICY handover_reviews_read ON komunidad.developer_handover_reviews FOR SELECT
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.handover_actor_has_role(ARRAY['AssociationAdmin', 'BoardMember', 'Treasurer'], statement_timestamp()));
                CREATE POLICY handover_cutoff_read ON komunidad.developer_handover_reviews FOR SELECT TO komunidad_migrator
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND current_setting('app.handover_cutoff_read', true) = 'on');

                CREATE FUNCTION komunidad.developer_handover_cutoff() RETURNS timestamptz
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    tenant uuid := nullif(current_setting('app.tenant_id', true), '')::uuid;
                    boundary timestamptz;
                BEGIN
                    IF tenant IS NULL THEN RETURN NULL; END IF;
                    PERFORM set_config('app.handover_cutoff_read', 'on', true);
                    SELECT cutoff_at INTO boundary FROM komunidad.developer_handover_reviews
                        WHERE tenant_id = tenant AND cutoff_at IS NOT NULL;
                    PERFORM set_config('app.handover_cutoff_read', '', true);
                    RETURN boundary;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.developer_handover_cutoff() FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.developer_handover_cutoff() TO komunidad_app;

                CREATE POLICY handover_reviews_pin ON komunidad.developer_handover_reviews FOR INSERT TO komunidad_app
                    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND prepared_by = nullif(current_setting('app.actor_id', true), '')::uuid
                        AND komunidad.handover_actor_has_role(ARRAY['BoardMember', 'Treasurer'], prepared_at)
                        AND certified_at IS NULL AND komunidad.developer_handover_cutoff() IS NULL);
                CREATE POLICY handover_reviews_update ON komunidad.developer_handover_reviews FOR UPDATE TO komunidad_app
                    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
                        AND komunidad.handover_actor_has_role(ARRAY['AssociationAdmin', 'BoardMember', 'Treasurer'], statement_timestamp()));
                GRANT SELECT, INSERT ON komunidad.developer_handover_reviews TO komunidad_app;
                GRANT UPDATE (certified_by, certified_at, president_id, treasurer_id, board_resolution, approved_on,
                    president_signed_at, treasurer_signed_at, cutoff_at) ON komunidad.developer_handover_reviews TO komunidad_app;
                CREATE TRIGGER preserve_handover_reviews BEFORE DELETE OR TRUNCATE ON komunidad.developer_handover_reviews
                    FOR EACH STATEMENT EXECUTE FUNCTION komunidad.audit_immutable();

                CREATE FUNCTION komunidad.capture_developer_handover_review() RETURNS trigger
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE
                    account uuid := nullif(current_setting('app.actor_id', true), '')::uuid;
                    event text;
                    details jsonb;
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        event := 'developer_handover.review_pinned';
                        details := jsonb_build_object('snapshotAt', NEW.snapshot_at, 'readiness', NEW.readiness, 'openItems', NEW.open_items);
                    ELSE
                        IF OLD.cutoff_at IS NOT NULL OR EXISTS (SELECT 1 FROM komunidad.developer_handover_reviews r
                            WHERE r.tenant_id = NEW.tenant_id AND r.sequence > NEW.sequence) THEN
                            RAISE EXCEPTION 'Only the current review can be signed' USING ERRCODE = '42501';
                        END IF;
                        IF OLD.certified_at IS NULL THEN
                            IF NEW.certified_by IS DISTINCT FROM account OR NEW.certified_at IS NULL OR
                                NEW.president_signed_at IS NOT NULL OR NEW.treasurer_signed_at IS NOT NULL OR
                                NOT komunidad.handover_actor_has_role(ARRAY['AssociationAdmin'], NEW.certified_at) THEN
                                RAISE EXCEPTION 'An association administrator must certify the board officers' USING ERRCODE = '42501';
                            END IF;
                            event := 'developer_handover.certified';
                            details := jsonb_build_object('presidentId', NEW.president_id, 'treasurerId', NEW.treasurer_id,
                                'resolution', NEW.board_resolution, 'approvedOn', NEW.approved_on);
                        ELSE
                            IF ROW(NEW.certified_by, NEW.certified_at, NEW.president_id, NEW.treasurer_id, NEW.approved_on, NEW.board_resolution)
                                IS DISTINCT FROM ROW(OLD.certified_by, OLD.certified_at, OLD.president_id, OLD.treasurer_id, OLD.approved_on, OLD.board_resolution)
                            THEN RAISE EXCEPTION 'Certified handover details are immutable' USING ERRCODE = '42501'; END IF;
                            event := 'developer_handover.signed';
                            IF OLD.president_signed_at IS NULL AND NEW.president_signed_at IS NOT NULL AND
                                OLD.treasurer_signed_at IS NOT DISTINCT FROM NEW.treasurer_signed_at AND account = NEW.president_id AND
                                komunidad.handover_actor_has_role(ARRAY['BoardMember'], NEW.president_signed_at)
                            THEN details := jsonb_build_object('signatory', 'President', 'signedAt', NEW.president_signed_at);
                            ELSIF OLD.treasurer_signed_at IS NULL AND NEW.treasurer_signed_at IS NOT NULL AND
                                OLD.president_signed_at IS NOT DISTINCT FROM NEW.president_signed_at AND account = NEW.treasurer_id AND
                                komunidad.handover_actor_has_role(ARRAY['Treasurer'], NEW.treasurer_signed_at)
                            THEN details := jsonb_build_object('signatory', 'Treasurer', 'signedAt', NEW.treasurer_signed_at);
                            ELSE RAISE EXCEPTION 'Only the verified officer can sign their package' USING ERRCODE = '42501'; END IF;
                        END IF;
                    END IF;
                    PERFORM komunidad.append_audit(NEW.tenant_id, event, 'developer_handover_review', NEW.id::text,
                        NULL, details || jsonb_build_object('archiveSha256', NEW.archive_sha256));
                    IF NEW.cutoff_at IS NOT NULL THEN
                        UPDATE komunidad.memberships m SET
                            ends_at = CASE WHEN m.starts_at < NEW.cutoff_at THEN NEW.cutoff_at ELSE m.ends_at END,
                            is_revoked = m.starts_at >= NEW.cutoff_at,
                            change_reason = 'officer_turnover'
                        WHERE m.tenant_id = NEW.tenant_id AND komunidad.developer_portfolio_role(m.role) AND NOT m.is_revoked
                            AND (m.ends_at IS NULL OR m.ends_at > NEW.cutoff_at);
                        PERFORM komunidad.append_audit(NEW.tenant_id, 'developer_handover.cutoff_scheduled', 'developer_project',
                            NEW.tenant_id::text, NULL, jsonb_build_object('reviewId', NEW.id, 'cutoffAt', NEW.cutoff_at,
                                'archiveSha256', NEW.archive_sha256));
                    END IF;
                    RETURN NULL;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.capture_developer_handover_review() FROM PUBLIC;
                CREATE TRIGGER audit_developer_handover_review AFTER INSERT OR UPDATE ON komunidad.developer_handover_reviews
                    FOR EACH ROW EXECUTE FUNCTION komunidad.capture_developer_handover_review();

                CREATE FUNCTION komunidad.enforce_developer_handover_term() RETURNS trigger
                LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $$
                DECLARE boundary timestamptz;
                BEGIN
                    IF NEW.is_revoked OR NOT komunidad.developer_portfolio_role(NEW.role) THEN RETURN NEW; END IF;
                    boundary := komunidad.developer_handover_cutoff();
                    IF boundary IS NOT NULL AND (NEW.starts_at >= boundary OR NEW.ends_at IS NULL OR NEW.ends_at > boundary) THEN
                        RAISE EXCEPTION 'Developer appointment exceeds the handover cutoff' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.enforce_developer_handover_term() FROM PUBLIC;
                CREATE TRIGGER developer_handover_term BEFORE INSERT OR UPDATE ON komunidad.memberships
                    FOR EACH ROW EXECUTE FUNCTION komunidad.enforce_developer_handover_term();

                CREATE FUNCTION komunidad.record_developer_handover_review_download(review_id uuid) RETURNS void
                LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                DECLARE review record;
                BEGIN
                    SELECT tenant_id, archive_sha256 INTO STRICT review FROM komunidad.developer_handover_reviews WHERE id = review_id;
                    IF NOT komunidad.handover_actor_has_role(ARRAY['BoardMember', 'Treasurer'], statement_timestamp()) THEN
                        RAISE EXCEPTION 'Board review download requires an active officer' USING ERRCODE = '42501';
                    END IF;
                    PERFORM komunidad.append_audit(review.tenant_id, 'developer_handover.review_downloaded', 'developer_handover_review',
                        review_id::text, NULL, jsonb_build_object('archiveSha256', review.archive_sha256));
                END; $$;
                REVOKE ALL ON FUNCTION komunidad.record_developer_handover_review_download(uuid) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION komunidad.record_developer_handover_review_download(uuid) TO komunidad_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => throw new NotSupportedException("Retain board approvals and developer access history with a forward migration.");
    }
}
