using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Radar.Infrastructure.Storage.Migrations
{
    /// <inheritdoc />
    public partial class KeepPostsAndScheduleImports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_posts_ExpiresAt",
                table: "posts");

            migrationBuilder.DropCheckConstraint(
                name: "post_evidence_has_expiry",
                table: "posts");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "posts");

            migrationBuilder.AddColumn<bool>(
                name: "Automatic",
                table: "radar_runs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SourceHash",
                table: "posts",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Automatic",
                table: "radar_runs");

            migrationBuilder.DropColumn(
                name: "SourceHash",
                table: "posts");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExpiresAt",
                table: "posts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql("""UPDATE posts SET "ExpiresAt" = CURRENT_TIMESTAMP + INTERVAL '2 days' WHERE "OriginalUrl" IS NOT NULL""");

            migrationBuilder.CreateIndex(
                name: "IX_posts_ExpiresAt",
                table: "posts",
                column: "ExpiresAt");

            migrationBuilder.AddCheckConstraint(
                name: "post_evidence_has_expiry",
                table: "posts",
                sql: "(\"OriginalUrl\" IS NULL) = (\"ExpiresAt\" IS NULL)");
        }
    }
}
