using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HouseChat.Data.Migrations;

/// <inheritdoc />
public partial class M25TopicsPolicyPetitions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "residents_enabled",
            table: "places",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "petitions",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                place_id = table.Column<long>(type: "bigint", nullable: false),
                thread_id = table.Column<long>(type: "bigint", nullable: false),
                post_id = table.Column<long>(type: "bigint", nullable: false),
                organiser_id = table.Column<long>(type: "bigint", nullable: false),
                title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                addressed_to = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                closes_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                allowed_roles = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                outcome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_petitions", x => x.id);
                table.ForeignKey(
                    name: "fk_petitions_places_place_id",
                    column: x => x.place_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_petitions_posts_post_id",
                    column: x => x.post_id,
                    principalTable: "posts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_petitions_threads_thread_id",
                    column: x => x.thread_id,
                    principalTable: "threads",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_petitions_users_organiser_id",
                    column: x => x.organiser_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "topic_policies",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                project_id = table.Column<long>(type: "bigint", nullable: true),
                topic_key = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                permission = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_topic_policies", x => x.id);
                table.ForeignKey(
                    name: "fk_topic_policies_places_project_id",
                    column: x => x.project_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "petition_signatures",
            columns: table => new
            {
                petition_id = table.Column<long>(type: "bigint", nullable: false),
                user_id = table.Column<long>(type: "bigint", nullable: false),
                signed_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                unit_id = table.Column<long>(type: "bigint", nullable: true),
                include_flat_no = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_petition_signatures", x => new { x.petition_id, x.user_id });
                table.ForeignKey(
                    name: "fk_petition_signatures_petitions_petition_id",
                    column: x => x.petition_id,
                    principalTable: "petitions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_petition_signatures_project_units_unit_id",
                    column: x => x.unit_id,
                    principalTable: "project_units",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_petition_signatures_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "petition_updates",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                petition_id = table.Column<long>(type: "bigint", nullable: false),
                body = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_petition_updates", x => x.id);
                table.ForeignKey(
                    name: "fk_petition_updates_petitions_petition_id",
                    column: x => x.petition_id,
                    principalTable: "petitions",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_petition_signatures_unit_id",
            table: "petition_signatures",
            column: "unit_id");

        migrationBuilder.CreateIndex(
            name: "ix_petition_signatures_user_id",
            table: "petition_signatures",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_petition_updates_petition_id_created_at",
            table: "petition_updates",
            columns: new[] { "petition_id", "created_at" });

        migrationBuilder.CreateIndex(
            name: "ix_petitions_organiser_id",
            table: "petitions",
            column: "organiser_id");

        migrationBuilder.CreateIndex(
            name: "ix_petitions_place_id_status_closes_at",
            table: "petitions",
            columns: new[] { "place_id", "status", "closes_at" });

        migrationBuilder.CreateIndex(
            name: "ix_petitions_post_id",
            table: "petitions",
            column: "post_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_petitions_thread_id",
            table: "petitions",
            column: "thread_id");

        migrationBuilder.CreateIndex(
            name: "ix_topic_policies_project_id_topic_key_role",
            table: "topic_policies",
            columns: new[] { "project_id", "topic_key", "role" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        // Topics (section 3.5): General becomes Owners and House hunters, and Residents is added.
        migrationBuilder.Sql("""
            INSERT INTO threads (place_id, key, title, blurb, sort)
            SELECT p.id, t.key, t.title, t.blurb, 0
            FROM places p
            CROSS JOIN (VALUES
                ('owners', 'Owners', 'For people who own a flat here: possession, society, what to expect.'),
                ('house-hunters', 'House hunters', 'Thinking of buying? Ask owners and residents. No offers or listings.'),
                ('residents', 'Residents', 'Daily life for owner-occupiers and tenants living here.')
            ) AS t(key, title, blurb)
            WHERE p.kind = 'Project'
            ON CONFLICT (place_id, key) DO NOTHING;
            """);

        // Existing General posts, with their replies, go to Owners when the top-level author is an existing buyer of the project,
        // otherwise to House hunters.
        migrationBuilder.Sql("""
            UPDATE posts p
            SET thread_id = (
                SELECT CASE WHEN EXISTS (
                    SELECT 1 FROM memberships m WHERE m.place_id = p.place_id AND m.user_id = top.user_id AND m.role = 'Buyer')
                  THEN o.id ELSE h.id END
                FROM posts top, threads o, threads h
                WHERE top.id = COALESCE(p.parent_id, p.id)
                  AND o.place_id = p.place_id AND o.key = 'owners'
                  AND h.place_id = p.place_id AND h.key = 'house-hunters')
            WHERE p.thread_id IN (SELECT t.id FROM threads t JOIN places pl ON pl.id = t.place_id WHERE t.key = 'general' AND pl.kind = 'Project');
            DELETE FROM threads t USING places pl WHERE pl.id = t.place_id AND t.key = 'general' AND pl.kind = 'Project';
            UPDATE threads SET sort = CASE key
                WHEN 'owners' THEN 0 WHEN 'house-hunters' THEN 1 WHEN 'progress' THEN 2 WHEN 'deals' THEN 3
                WHEN 'issues' THEN 4 WHEN 'reviews' THEN 5 WHEN 'residents' THEN 6 ELSE sort END
            WHERE place_id IN (SELECT id FROM places WHERE kind = 'Project');
            """);

        // The global posting policy as first shipped: 9 rows (7 topics, start / sign a petition) by 6 roles. Moderators edit it in the console.
        migrationBuilder.Sql("""
            INSERT INTO topic_policies (project_id, topic_key, role, permission) VALUES
                (NULL, 'owners', 'Buyer', 'Post'),
                (NULL, 'owners', 'Tenant', 'Read'),
                (NULL, 'owners', 'Prospect', 'Read'),
                (NULL, 'owners', 'BuilderRep', 'Read'),
                (NULL, 'owners', 'Broker', 'Read'),
                (NULL, 'owners', 'Finance', 'Read'),
                (NULL, 'house-hunters', 'Buyer', 'Post'),
                (NULL, 'house-hunters', 'Tenant', 'Post'),
                (NULL, 'house-hunters', 'Prospect', 'Post'),
                (NULL, 'house-hunters', 'BuilderRep', 'Post'),
                (NULL, 'house-hunters', 'Broker', 'Post'),
                (NULL, 'house-hunters', 'Finance', 'Post'),
                (NULL, 'progress', 'Buyer', 'Post'),
                (NULL, 'progress', 'Tenant', 'Read'),
                (NULL, 'progress', 'Prospect', 'Ask'),
                (NULL, 'progress', 'BuilderRep', 'Post'),
                (NULL, 'progress', 'Broker', 'Read'),
                (NULL, 'progress', 'Finance', 'Read'),
                (NULL, 'deals', 'Buyer', 'Post'),
                (NULL, 'deals', 'Tenant', 'Post'),
                (NULL, 'deals', 'Prospect', 'Read'),
                (NULL, 'deals', 'BuilderRep', 'Read'),
                (NULL, 'deals', 'Broker', 'Read'),
                (NULL, 'deals', 'Finance', 'Read'),
                (NULL, 'issues', 'Buyer', 'Post'),
                (NULL, 'issues', 'Tenant', 'Post'),
                (NULL, 'issues', 'Prospect', 'Read'),
                (NULL, 'issues', 'BuilderRep', 'Post'),
                (NULL, 'issues', 'Broker', 'Read'),
                (NULL, 'issues', 'Finance', 'Read'),
                (NULL, 'reviews', 'Buyer', 'Post'),
                (NULL, 'reviews', 'Tenant', 'Post'),
                (NULL, 'reviews', 'Prospect', 'Read'),
                (NULL, 'reviews', 'BuilderRep', 'Read'),
                (NULL, 'reviews', 'Broker', 'Read'),
                (NULL, 'reviews', 'Finance', 'Read'),
                (NULL, 'residents', 'Buyer', 'Post'),
                (NULL, 'residents', 'Tenant', 'Post'),
                (NULL, 'residents', 'Prospect', 'Read'),
                (NULL, 'residents', 'BuilderRep', 'Post'),
                (NULL, 'residents', 'Broker', 'Read'),
                (NULL, 'residents', 'Finance', 'Read'),
                (NULL, 'petition.start', 'Buyer', 'Post'),
                (NULL, 'petition.start', 'Tenant', 'Read'),
                (NULL, 'petition.start', 'Prospect', 'Read'),
                (NULL, 'petition.start', 'BuilderRep', 'Read'),
                (NULL, 'petition.start', 'Broker', 'Read'),
                (NULL, 'petition.start', 'Finance', 'Read'),
                (NULL, 'petition.sign', 'Buyer', 'Post'),
                (NULL, 'petition.sign', 'Tenant', 'Post'),
                (NULL, 'petition.sign', 'Prospect', 'Post'),
                (NULL, 'petition.sign', 'BuilderRep', 'Read'),
                (NULL, 'petition.sign', 'Broker', 'Read'),
                (NULL, 'petition.sign', 'Finance', 'Read');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM posts WHERE kind = 'Petition';
            INSERT INTO threads (place_id, key, title, blurb, sort)
            SELECT id, 'general', 'General', 'Anything about living here or buying in.', 0 FROM places WHERE kind = 'Project'
            ON CONFLICT (place_id, key) DO NOTHING;
            UPDATE posts p SET thread_id = g.id
            FROM threads t, threads g
            WHERE p.thread_id = t.id AND t.key IN ('owners', 'house-hunters', 'residents')
              AND g.place_id = t.place_id AND g.key = 'general';
            DELETE FROM threads WHERE key IN ('owners', 'house-hunters', 'residents');
            UPDATE threads SET sort = CASE key
                WHEN 'general' THEN 0 WHEN 'progress' THEN 1 WHEN 'deals' THEN 2 WHEN 'issues' THEN 3 WHEN 'reviews' THEN 4 ELSE sort END
            WHERE place_id IN (SELECT id FROM places WHERE kind = 'Project');
            """);

        migrationBuilder.DropTable(
            name: "petition_signatures");

        migrationBuilder.DropTable(
            name: "petition_updates");

        migrationBuilder.DropTable(
            name: "topic_policies");

        migrationBuilder.DropTable(
            name: "petitions");

        migrationBuilder.DropColumn(
            name: "residents_enabled",
            table: "places");
    }
}
