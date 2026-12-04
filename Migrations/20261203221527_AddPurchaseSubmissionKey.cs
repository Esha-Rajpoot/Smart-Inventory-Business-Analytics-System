using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace smart_inventory.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseSubmissionKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SubmissionKey",
                table: "Purchases",
                type: "uniqueidentifier",
                nullable: false,
                defaultValueSql: "NEWID()");

            migrationBuilder.CreateIndex(
                name: "IX_Purchases_SubmissionKey",
                table: "Purchases",
                column: "SubmissionKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Purchases_SubmissionKey",
                table: "Purchases");

            migrationBuilder.DropColumn(
                name: "SubmissionKey",
                table: "Purchases");
        }
    }
}
