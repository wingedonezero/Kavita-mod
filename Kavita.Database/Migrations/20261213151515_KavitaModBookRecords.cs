using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kavita.Database.Migrations
{
    /// <inheritdoc />
    public partial class KavitaModBookRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BookRecord",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    FilePath = table.Column<string>(type: "TEXT", nullable: true),
                    MangaFileId = table.Column<int>(type: "INTEGER", nullable: true),
                    LibraryId = table.Column<int>(type: "INTEGER", nullable: true),
                    ContentFingerprint = table.Column<string>(type: "TEXT", nullable: true),
                    FileCrc32 = table.Column<string>(type: "TEXT", nullable: true),
                    DetailsJson = table.Column<string>(type: "TEXT", nullable: true),
                    SourcesJson = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookRecord", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BookRecord_MangaFile_MangaFileId",
                        column: x => x.MangaFileId,
                        principalTable: "MangaFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BookRecord_ContentFingerprint",
                table: "BookRecord",
                column: "ContentFingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_BookRecord_FilePath",
                table: "BookRecord",
                column: "FilePath",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookRecord_MangaFileId",
                table: "BookRecord",
                column: "MangaFileId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BookRecord");
        }
    }
}
