using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kavita.Database.Migrations
{
    /// <inheritdoc />
    public partial class KavitaModFileChecksums : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ChecksumsUpdatedUtc",
                table: "MangaFile",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContentFingerprint",
                table: "MangaFile",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FileCrc32",
                table: "MangaFile",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FileSha256",
                table: "MangaFile",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MangaFileChecksum",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ContentFingerprint = table.Column<string>(type: "TEXT", nullable: true),
                    FileCrc32 = table.Column<string>(type: "TEXT", nullable: true),
                    FileSha256 = table.Column<string>(type: "TEXT", nullable: true),
                    Bytes = table.Column<long>(type: "INTEGER", nullable: false),
                    RecordedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", nullable: true),
                    MangaFileId = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MangaFileChecksum", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MangaFileChecksum_MangaFile_MangaFileId",
                        column: x => x.MangaFileId,
                        principalTable: "MangaFile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MangaFile_ContentFingerprint",
                table: "MangaFile",
                column: "ContentFingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_MangaFileChecksum_ContentFingerprint",
                table: "MangaFileChecksum",
                column: "ContentFingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_MangaFileChecksum_FileCrc32",
                table: "MangaFileChecksum",
                column: "FileCrc32");

            migrationBuilder.CreateIndex(
                name: "IX_MangaFileChecksum_MangaFileId",
                table: "MangaFileChecksum",
                column: "MangaFileId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MangaFileChecksum");

            migrationBuilder.DropIndex(
                name: "IX_MangaFile_ContentFingerprint",
                table: "MangaFile");

            migrationBuilder.DropColumn(
                name: "ChecksumsUpdatedUtc",
                table: "MangaFile");

            migrationBuilder.DropColumn(
                name: "ContentFingerprint",
                table: "MangaFile");

            migrationBuilder.DropColumn(
                name: "FileCrc32",
                table: "MangaFile");

            migrationBuilder.DropColumn(
                name: "FileSha256",
                table: "MangaFile");
        }
    }
}
