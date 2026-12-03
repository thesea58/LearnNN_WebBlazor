using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LearnNN_WebBlazor.Migrations
{
    /// <inheritdoc />
    public partial class AddJlptModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JlptExamSets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Subtitle = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    Level = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    SourceName = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    StudyTipsJson = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "datetime('now')"),
                    UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JlptExamSets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JlptPracticeSessions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    JlptExamSetId = table.Column<int>(type: "INTEGER", nullable: false),
                    Mode = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    ScopeLabel = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    TotalQuestions = table.Column<int>(type: "INTEGER", nullable: false),
                    CorrectAnswers = table.Column<int>(type: "INTEGER", nullable: false),
                    DurationSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "datetime('now')")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JlptPracticeSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JlptPracticeSessions_JlptExamSets_JlptExamSetId",
                        column: x => x.JlptExamSetId,
                        principalTable: "JlptExamSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JlptQuestions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    JlptExamSetId = table.Column<int>(type: "INTEGER", nullable: false),
                    QuestionNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    PartNumber = table.Column<int>(type: "INTEGER", nullable: false),
                    PartTitle = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    MondaiType = table.Column<int>(type: "INTEGER", nullable: false),
                    MondaiLabel = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Sentence = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    TargetText = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Option1 = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Option2 = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Option3 = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Option4 = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    CorrectOption = table.Column<int>(type: "INTEGER", nullable: false),
                    KanjiWord = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Reading = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    HanViet = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    MeaningVi = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Explanation = table.Column<string>(type: "TEXT", maxLength: 800, nullable: false),
                    AttemptCount = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    CorrectCount = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    WrongCount = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    LastAnswerCorrect = table.Column<bool>(type: "INTEGER", nullable: true),
                    IsBookmarked = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    LastAnsweredAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JlptQuestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JlptQuestions_JlptExamSets_JlptExamSetId",
                        column: x => x.JlptExamSetId,
                        principalTable: "JlptExamSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JlptExamSets_Code",
                table: "JlptExamSets",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JlptExamSets_Level",
                table: "JlptExamSets",
                column: "Level");

            migrationBuilder.CreateIndex(
                name: "IX_JlptPracticeSessions_CompletedAt",
                table: "JlptPracticeSessions",
                column: "CompletedAt");

            migrationBuilder.CreateIndex(
                name: "IX_JlptPracticeSessions_JlptExamSetId",
                table: "JlptPracticeSessions",
                column: "JlptExamSetId");

            migrationBuilder.CreateIndex(
                name: "IX_JlptQuestions_IsBookmarked",
                table: "JlptQuestions",
                column: "IsBookmarked");

            migrationBuilder.CreateIndex(
                name: "IX_JlptQuestions_JlptExamSetId",
                table: "JlptQuestions",
                column: "JlptExamSetId");

            migrationBuilder.CreateIndex(
                name: "IX_JlptQuestions_JlptExamSetId_MondaiType",
                table: "JlptQuestions",
                columns: new[] { "JlptExamSetId", "MondaiType" });

            migrationBuilder.CreateIndex(
                name: "IX_JlptQuestions_JlptExamSetId_PartNumber",
                table: "JlptQuestions",
                columns: new[] { "JlptExamSetId", "PartNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_JlptQuestions_JlptExamSetId_QuestionNumber",
                table: "JlptQuestions",
                columns: new[] { "JlptExamSetId", "QuestionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JlptQuestions_LastAnswerCorrect",
                table: "JlptQuestions",
                column: "LastAnswerCorrect");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JlptPracticeSessions");

            migrationBuilder.DropTable(
                name: "JlptQuestions");

            migrationBuilder.DropTable(
                name: "JlptExamSets");
        }
    }
}
