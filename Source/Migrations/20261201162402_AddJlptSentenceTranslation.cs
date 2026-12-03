using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LearnNN_WebBlazor.Migrations
{
    /// <inheritdoc />
    public partial class AddJlptSentenceTranslation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SentenceTranslationVi",
                table: "JlptQuestions",
                type: "TEXT",
                maxLength: 600,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SentenceTranslationVi",
                table: "JlptQuestions");
        }
    }
}
