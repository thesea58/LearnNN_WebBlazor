using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LearnNN_WebBlazor.Migrations
{
    /// <inheritdoc />
    public partial class AddKanjiModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KanjiGroups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "datetime('now')"),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KanjiGroups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "KanjiItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    KanjiGroupId = table.Column<int>(type: "INTEGER", nullable: false),
                    Character = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    HanViet = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    MeaningNote = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    IsLearned = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    WriteCount = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    LearnedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "datetime('now')"),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KanjiItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KanjiItems_KanjiGroups_KanjiGroupId",
                        column: x => x.KanjiGroupId,
                        principalTable: "KanjiGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KanjiReadings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    KanjiItemId = table.Column<int>(type: "INTEGER", nullable: false),
                    ReadingType = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    Reading = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KanjiReadings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KanjiReadings_KanjiItems_KanjiItemId",
                        column: x => x.KanjiItemId,
                        principalTable: "KanjiItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KanjiVocabularies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    KanjiReadingId = table.Column<int>(type: "INTEGER", nullable: false),
                    Word = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Hiragana = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Meaning = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KanjiVocabularies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KanjiVocabularies_KanjiReadings_KanjiReadingId",
                        column: x => x.KanjiReadingId,
                        principalTable: "KanjiReadings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KanjiGroups_Name",
                table: "KanjiGroups",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KanjiItems_DisplayOrder",
                table: "KanjiItems",
                column: "DisplayOrder");

            migrationBuilder.CreateIndex(
                name: "IX_KanjiItems_IsLearned",
                table: "KanjiItems",
                column: "IsLearned");

            migrationBuilder.CreateIndex(
                name: "IX_KanjiItems_KanjiGroupId",
                table: "KanjiItems",
                column: "KanjiGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_KanjiItems_KanjiGroupId_Character",
                table: "KanjiItems",
                columns: new[] { "KanjiGroupId", "Character" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KanjiReadings_KanjiItemId",
                table: "KanjiReadings",
                column: "KanjiItemId");

            migrationBuilder.CreateIndex(
                name: "IX_KanjiReadings_ReadingType",
                table: "KanjiReadings",
                column: "ReadingType");

            migrationBuilder.CreateIndex(
                name: "IX_KanjiVocabularies_KanjiReadingId",
                table: "KanjiVocabularies",
                column: "KanjiReadingId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KanjiVocabularies");

            migrationBuilder.DropTable(
                name: "KanjiReadings");

            migrationBuilder.DropTable(
                name: "KanjiItems");

            migrationBuilder.DropTable(
                name: "KanjiGroups");
        }
    }
}
