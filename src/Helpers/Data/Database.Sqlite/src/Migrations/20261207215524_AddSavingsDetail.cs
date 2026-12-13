using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiDevHelpers.Data.Database.Sqlite.Migrations
{
    /// <inheritdoc />
    public partial class AddSavingsDetail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DistilledTokens",
                table: "SavingsEntries",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "DurationMs",
                table: "SavingsEntries",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "RawTokens",
                table: "SavingsEntries",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DistilledTokens",
                table: "SavingsEntries");

            migrationBuilder.DropColumn(
                name: "DurationMs",
                table: "SavingsEntries");

            migrationBuilder.DropColumn(
                name: "RawTokens",
                table: "SavingsEntries");
        }
    }
}
