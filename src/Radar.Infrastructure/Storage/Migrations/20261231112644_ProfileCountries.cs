using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Radar.Infrastructure.Storage.Migrations
{
    /// <inheritdoc />
    public partial class ProfileCountries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "profile_countries",
                columns: table => new
                {
                    ProfileUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CountryCode = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_profile_countries", x => x.ProfileUrl);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "profile_countries");
        }
    }
}
