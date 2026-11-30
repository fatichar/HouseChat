using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace HouseChat.Data.Migrations;

/// <inheritdoc />
public partial class _20261130073832_Polls : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "polls",
            columns: table => new
            {
                post_id = table.Column<long>(type: "bigint", nullable: false),
                allow_multiple = table.Column<bool>(type: "boolean", nullable: false),
                closes_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                show_results_before_vote = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_polls", x => x.post_id);
                table.ForeignKey(
                    name: "fk_polls_posts_post_id",
                    column: x => x.post_id,
                    principalTable: "posts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "poll_options",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                poll_id = table.Column<long>(type: "bigint", nullable: false),
                text = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                sort = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_poll_options", x => x.id);
                table.ForeignKey(
                    name: "fk_poll_options_polls_poll_id",
                    column: x => x.poll_id,
                    principalTable: "polls",
                    principalColumn: "post_id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "poll_votes",
            columns: table => new
            {
                poll_id = table.Column<long>(type: "bigint", nullable: false),
                option_id = table.Column<long>(type: "bigint", nullable: false),
                user_id = table.Column<long>(type: "bigint", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_poll_votes", x => new { x.poll_id, x.user_id, x.option_id });
                table.ForeignKey(
                    name: "fk_poll_votes_poll_options_option_id",
                    column: x => x.option_id,
                    principalTable: "poll_options",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_poll_votes_polls_poll_id",
                    column: x => x.poll_id,
                    principalTable: "polls",
                    principalColumn: "post_id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_poll_votes_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_poll_options_poll_id_sort",
            table: "poll_options",
            columns: new[] { "poll_id", "sort" });

        migrationBuilder.CreateIndex(
            name: "ix_poll_votes_option_id",
            table: "poll_votes",
            column: "option_id");

        migrationBuilder.CreateIndex(
            name: "ix_poll_votes_user_id",
            table: "poll_votes",
            column: "user_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "poll_votes");

        migrationBuilder.DropTable(
            name: "poll_options");

        migrationBuilder.DropTable(
            name: "polls");
    }
}
