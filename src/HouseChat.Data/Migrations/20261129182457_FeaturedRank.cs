using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HouseChat.Data.Migrations;

/// <inheritdoc />
public partial class _20261129182457_FeaturedRank : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "featured_rank",
            table: "places",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_places_featured_rank",
            table: "places",
            column: "featured_rank",
            filter: "featured_rank IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_places_featured_rank",
            table: "places");

        migrationBuilder.DropColumn(
            name: "featured_rank",
            table: "places");
    }
}
