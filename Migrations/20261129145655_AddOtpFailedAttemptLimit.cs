using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace smart_inventory.Migrations
{
    /// <inheritdoc />
    public partial class AddOtpFailedAttemptLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FailedAttempts",
                table: "EmailVerificationOTPs",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailedAttempts",
                table: "EmailVerificationOTPs");
        }
    }
}
