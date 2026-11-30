using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HouseChat.Data.Migrations;

/// <inheritdoc />
public partial class M2ClaimApproval : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "decided_at",
            table: "unit_claims",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "decided_by_id",
            table: "unit_claims",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "status",
            table: "unit_claims",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Accepted");

        migrationBuilder.CreateIndex(
            name: "ix_unit_claims_decided_by_id",
            table: "unit_claims",
            column: "decided_by_id");

        migrationBuilder.AddForeignKey(
            name: "fk_unit_claims_users_decided_by_id",
            table: "unit_claims",
            column: "decided_by_id",
            principalTable: "users",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_unit_claims_users_decided_by_id",
            table: "unit_claims");

        migrationBuilder.DropIndex(
            name: "ix_unit_claims_decided_by_id",
            table: "unit_claims");

        migrationBuilder.DropColumn(
            name: "decided_at",
            table: "unit_claims");

        migrationBuilder.DropColumn(
            name: "decided_by_id",
            table: "unit_claims");

        migrationBuilder.DropColumn(
            name: "status",
            table: "unit_claims");
    }
}
