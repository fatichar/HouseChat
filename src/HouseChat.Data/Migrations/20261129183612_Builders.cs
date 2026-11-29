using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HouseChat.Data.Migrations;

/// <inheritdoc />
public partial class _20261129183612_Builders : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "builders",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                slug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                canonical_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                merged_into_id = table.Column<long>(type: "bigint", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_builders", x => x.id);
                table.ForeignKey(
                    name: "fk_builders_builders_merged_into_id",
                    column: x => x.merged_into_id,
                    principalTable: "builders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "project_builders",
            columns: table => new
            {
                place_id = table.Column<long>(type: "bigint", nullable: false),
                builder_id = table.Column<long>(type: "bigint", nullable: false),
                sort = table.Column<int>(type: "integer", nullable: false),
                role = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_project_builders", x => new { x.place_id, x.builder_id });
                table.ForeignKey(
                    name: "fk_project_builders_builders_builder_id",
                    column: x => x.builder_id,
                    principalTable: "builders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_project_builders_places_place_id",
                    column: x => x.place_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_builders_canonical_key",
            table: "builders",
            column: "canonical_key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_builders_merged_into_id",
            table: "builders",
            column: "merged_into_id");

        migrationBuilder.CreateIndex(
            name: "ix_builders_name",
            table: "builders",
            column: "name")
            .Annotation("Npgsql:IndexMethod", "gin")
            .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

        migrationBuilder.CreateIndex(
            name: "ix_builders_slug",
            table: "builders",
            column: "slug",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_project_builders_builder_id",
            table: "project_builders",
            column: "builder_id");

        // Move each project's free-text builder into the new tables before dropping the column.
        // The key here is a simpler normalisation than CanonicalKeys.Builder (SQL can't run the C# rules);
        // the seeder also matches builders by exact name, and moderators can merge any stragglers.
        migrationBuilder.Sql("""
            INSERT INTO builders (name, slug, canonical_key, created_at)
            SELECT DISTINCT ON (k) name, slug, k, now()
            FROM (
                SELECT trim(builder) AS name,
                       trim(both '-' from regexp_replace(lower(trim(builder)), '[^a-z0-9]+', '-', 'g')) AS slug,
                       'builder:' || regexp_replace(lower(trim(builder)), '[^a-z0-9]+', '', 'g') AS k
                FROM places
                WHERE kind = 'Project' AND builder IS NOT NULL AND trim(builder) <> ''
            ) s
            ON CONFLICT DO NOTHING;

            INSERT INTO project_builders (place_id, builder_id, sort)
            SELECT p.id, b.id, 0
            FROM places p
            JOIN builders b ON b.canonical_key = 'builder:' || regexp_replace(lower(trim(p.builder)), '[^a-z0-9]+', '', 'g')
            WHERE p.kind = 'Project' AND p.builder IS NOT NULL
            ON CONFLICT DO NOTHING;
            """);

        migrationBuilder.DropColumn(
            name: "builder",
            table: "places");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "builder",
            table: "places",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        // Keep the builder names (all of them, lead first) in the old free-text column.
        migrationBuilder.Sql("""
            UPDATE places p
            SET builder = x.names
            FROM (
                SELECT pb.place_id, string_agg(b.name, ', ' ORDER BY pb.sort) AS names
                FROM project_builders pb JOIN builders b ON b.id = pb.builder_id
                GROUP BY pb.place_id
            ) x
            WHERE x.place_id = p.id;
            """);

        migrationBuilder.DropTable(
            name: "project_builders");

        migrationBuilder.DropTable(
            name: "builders");
    }
}
