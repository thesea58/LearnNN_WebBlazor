using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LearnNN_WebBlazor.Migrations
{
    /// <inheritdoc />
    public partial class AddKanjiMnemonic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Mnemonic",
                table: "KanjiItems",
                type: "TEXT",
                maxLength: 1500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Mnemonic",
                table: "KanjiItems");
        }
    }
}
