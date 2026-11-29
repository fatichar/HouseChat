using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HouseChat.Data.Migrations;

/// <inheritdoc />
public partial class _20261129195455_ProjectRegistrations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "project_registrations",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                place_id = table.Column<long>(type: "bigint", nullable: false),
                rera_id = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                registered_name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                promoter = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                pincode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                source_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                sort = table.Column<int>(type: "integer", nullable: false),
                as_of = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_project_registrations", x => x.id);
                table.ForeignKey(
                    name: "fk_project_registrations_places_place_id",
                    column: x => x.place_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_project_registrations_place_id",
            table: "project_registrations",
            column: "place_id");

        migrationBuilder.CreateIndex(
            name: "ix_project_registrations_rera_id",
            table: "project_registrations",
            column: "rera_id",
            unique: true);

        // Each project's existing RERA number becomes its first registration, with the MahaRERA link
        // from its registry facts where there is one.
        migrationBuilder.Sql("""
            INSERT INTO project_registrations (place_id, rera_id, registered_name, source_url, sort, as_of)
            SELECT p.id, p.rera_id, p.name,
                   (SELECT f.source_url FROM place_facts f
                    WHERE f.place_id = p.id AND f.source = 'Rera' AND f.source_url IS NOT NULL
                    ORDER BY f.id LIMIT 1),
                   0, now()
            FROM places p
            WHERE p.kind = 'Project' AND p.rera_id IS NOT NULL AND p.source = 'Rera'
            ON CONFLICT DO NOTHING;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "project_registrations");
    }
}
