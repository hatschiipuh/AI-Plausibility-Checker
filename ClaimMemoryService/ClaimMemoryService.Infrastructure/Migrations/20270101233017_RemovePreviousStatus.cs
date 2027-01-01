using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClaimMemoryService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemovePreviousStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PreviousStatus",
                table: "Claims");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PreviousStatus",
                table: "Claims",
                type: "TEXT",
                nullable: true);
        }
    }
}
