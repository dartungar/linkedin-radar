using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Radar.Infrastructure.Storage.Migrations
{
    /// <inheritdoc />
    public partial class ImportRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "radar_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LeaseUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RetryOf = table.Column<Guid>(type: "uuid", nullable: true),
                    Detail = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    Received = table.Column<int>(type: "integer", nullable: true),
                    Imported = table.Column<int>(type: "integer", nullable: true),
                    Summarized = table.Column<int>(type: "integer", nullable: true),
                    ApifyCapCents = table.Column<int>(type: "integer", nullable: true),
                    ApifyCostUsd = table.Column<decimal>(type: "numeric", nullable: true),
                    ApifyRunId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ModelTokens = table.Column<int>(type: "integer", nullable: true),
                    ActiveSlot = table.Column<int>(type: "integer", nullable: true, computedColumnSql: "CASE WHEN \"State\" IN ('Queued', 'Running') THEN 1 END", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_radar_runs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_radar_runs_ActiveSlot",
                table: "radar_runs",
                column: "ActiveSlot",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_radar_runs_Kind_FinishedAt",
                table: "radar_runs",
                columns: new[] { "Kind", "FinishedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_radar_runs_RequestedAt",
                table: "radar_runs",
                column: "RequestedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "radar_runs");
        }
    }
}
