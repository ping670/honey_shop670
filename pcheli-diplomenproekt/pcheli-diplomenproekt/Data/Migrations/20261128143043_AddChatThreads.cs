using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace pcheli_diplomenproekt.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddChatThreads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BeekeeperId",
                table: "ChatMessages",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_BeekeeperId",
                table: "ChatMessages",
                column: "BeekeeperId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChatMessages_BeekeeperId",
                table: "ChatMessages");

            migrationBuilder.DropColumn(
                name: "BeekeeperId",
                table: "ChatMessages");
        }
    }
}
