using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HouseChat.Data.Migrations;

/// <inheritdoc />
public partial class TenantUnit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "unit_id",
            table: "memberships",
            type: "bigint",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_memberships_unit_id",
            table: "memberships",
            column: "unit_id");

        migrationBuilder.AddForeignKey(
            name: "fk_memberships_project_units_unit_id",
            table: "memberships",
            column: "unit_id",
            principalTable: "project_units",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_memberships_project_units_unit_id",
            table: "memberships");

        migrationBuilder.DropIndex(
            name: "ix_memberships_unit_id",
            table: "memberships");

        migrationBuilder.DropColumn(
            name: "unit_id",
            table: "memberships");
    }
}
