using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kavita.Database.Migrations
{
    /// <inheritdoc />
    public partial class KavitaModFileSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FileDetailsCrc32",
                table: "BookRecord",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FileDetailsJson",
                table: "BookRecord",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FileFormat",
                table: "BookRecord",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FileDetailsCrc32",
                table: "BookRecord");

            migrationBuilder.DropColumn(
                name: "FileDetailsJson",
                table: "BookRecord");

            migrationBuilder.DropColumn(
                name: "FileFormat",
                table: "BookRecord");
        }
    }
}
