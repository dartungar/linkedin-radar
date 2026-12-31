using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Radar.Infrastructure.Storage.Migrations
{
    /// <inheritdoc />
    public partial class HarvestPostEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ExpiresAt",
                table: "posts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalUrl",
                table: "posts",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_posts_ExpiresAt",
                table: "posts",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_posts_OriginalUrl",
                table: "posts",
                column: "OriginalUrl",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "post_evidence_has_expiry",
                table: "posts",
                sql: "(\"OriginalUrl\" IS NULL) = (\"ExpiresAt\" IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_posts_ExpiresAt",
                table: "posts");

            migrationBuilder.DropIndex(
                name: "IX_posts_OriginalUrl",
                table: "posts");

            migrationBuilder.DropCheckConstraint(
                name: "post_evidence_has_expiry",
                table: "posts");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                table: "posts");

            migrationBuilder.DropColumn(
                name: "OriginalUrl",
                table: "posts");
        }
    }
}
