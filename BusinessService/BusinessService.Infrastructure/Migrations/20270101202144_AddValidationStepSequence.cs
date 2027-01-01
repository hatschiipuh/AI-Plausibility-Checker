using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddValidationStepSequence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ValidationSteps_ValidationId",
                table: "ValidationSteps");

            migrationBuilder.AddColumn<int>(
                name: "Sequence",
                table: "ValidationSteps",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_ValidationSteps_ValidationId_Sequence",
                table: "ValidationSteps",
                columns: new[] { "ValidationId", "Sequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ValidationSteps_ValidationId_Sequence",
                table: "ValidationSteps");

            migrationBuilder.DropColumn(
                name: "Sequence",
                table: "ValidationSteps");

            migrationBuilder.CreateIndex(
                name: "IX_ValidationSteps_ValidationId",
                table: "ValidationSteps",
                column: "ValidationId");
        }
    }
}
