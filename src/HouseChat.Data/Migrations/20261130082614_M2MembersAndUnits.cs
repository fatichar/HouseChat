using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HouseChat.Data.Migrations;

/// <inheritdoc />
public partial class _20261130082614_M2MembersAndUnits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Membership roles were redefined for section 3.4. Roles are stored by name.
        migrationBuilder.Sql("UPDATE memberships SET role = 'Buyer' WHERE role = 'Owner';");
        migrationBuilder.Sql("UPDATE memberships SET role = 'Tenant' WHERE role = 'Resident';");
        migrationBuilder.Sql("UPDATE memberships SET role = 'Prospect' WHERE role = 'Visitor';");

        migrationBuilder.AddColumn<bool>(
            name: "is_published",
            table: "places",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "published_at",
            table: "places",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "published_by_id",
            table: "places",
            type: "bigint",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "home_notes",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                place_id = table.Column<long>(type: "bigint", nullable: false),
                user_id = table.Column<long>(type: "bigint", nullable: false),
                body = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_home_notes", x => x.id);
                table.ForeignKey(
                    name: "fk_home_notes_places_place_id",
                    column: x => x.place_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_home_notes_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "home_photos",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                place_id = table.Column<long>(type: "bigint", nullable: false),
                url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                caption = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                added_by_id = table.Column<long>(type: "bigint", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_home_photos", x => x.id);
                table.ForeignKey(
                    name: "fk_home_photos_places_place_id",
                    column: x => x.place_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_home_photos_users_added_by_id",
                    column: x => x.added_by_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "project_units",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                project_id = table.Column<long>(type: "bigint", nullable: false),
                tower = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                unit_no_private = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                floor = table.Column<int>(type: "integer", nullable: true),
                config = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                canonical_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                home_place_id = table.Column<long>(type: "bigint", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_project_units", x => x.id);
                table.ForeignKey(
                    name: "fk_project_units_places_home_place_id",
                    column: x => x.home_place_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_project_units_places_project_id",
                    column: x => x.project_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "unit_claims",
            columns: table => new
            {
                unit_id = table.Column<long>(type: "bigint", nullable: false),
                user_id = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_unit_claims", x => new { x.unit_id, x.user_id });
                table.ForeignKey(
                    name: "fk_unit_claims_project_units_unit_id",
                    column: x => x.unit_id,
                    principalTable: "project_units",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_unit_claims_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_places_published_by_id",
            table: "places",
            column: "published_by_id");

        migrationBuilder.CreateIndex(
            name: "ix_home_notes_place_id_user_id",
            table: "home_notes",
            columns: new[] { "place_id", "user_id" });

        migrationBuilder.CreateIndex(
            name: "ix_home_notes_user_id",
            table: "home_notes",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_home_photos_added_by_id",
            table: "home_photos",
            column: "added_by_id");

        migrationBuilder.CreateIndex(
            name: "ix_home_photos_place_id",
            table: "home_photos",
            column: "place_id");

        migrationBuilder.CreateIndex(
            name: "ix_project_units_canonical_key",
            table: "project_units",
            column: "canonical_key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_project_units_home_place_id",
            table: "project_units",
            column: "home_place_id");

        migrationBuilder.CreateIndex(
            name: "ix_project_units_project_id",
            table: "project_units",
            column: "project_id");

        migrationBuilder.CreateIndex(
            name: "ix_unit_claims_user_id",
            table: "unit_claims",
            column: "user_id");

        migrationBuilder.AddForeignKey(
            name: "fk_places_users_published_by_id",
            table: "places",
            column: "published_by_id",
            principalTable: "users",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Back to the old role names. Buyer, Tenant and Prospect existed before and keep their names; new roles fold into the closest old one.
        migrationBuilder.Sql("UPDATE memberships SET role = 'Visitor' WHERE role IN ('BuilderRep', 'Finance', 'Broker');");

        migrationBuilder.DropForeignKey(
            name: "fk_places_users_published_by_id",
            table: "places");

        migrationBuilder.DropTable(
            name: "home_notes");

        migrationBuilder.DropTable(
            name: "home_photos");

        migrationBuilder.DropTable(
            name: "unit_claims");

        migrationBuilder.DropTable(
            name: "project_units");

        migrationBuilder.DropIndex(
            name: "ix_places_published_by_id",
            table: "places");

        migrationBuilder.DropColumn(
            name: "is_published",
            table: "places");

        migrationBuilder.DropColumn(
            name: "published_at",
            table: "places");

        migrationBuilder.DropColumn(
            name: "published_by_id",
            table: "places");
    }
}
