using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace smart_inventory.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffApprovalWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ApprovalStatus",
                table: "AspNetUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Preserve access for currently active accounts and all administrative accounts.
            // Inactive Staff accounts have no historical approval state, so they remain Pending.
            migrationBuilder.Sql(
                "UPDATE [users] SET [ApprovalStatus] = 1 " +
                "FROM [AspNetUsers] AS [users] " +
                "WHERE [users].[IsActive] = 1 OR EXISTS (" +
                "SELECT 1 FROM [AspNetUserRoles] AS [userRoles] " +
                "INNER JOIN [AspNetRoles] AS [roles] ON [roles].[Id] = [userRoles].[RoleId] " +
                "WHERE [userRoles].[UserId] = [users].[Id] " +
                "AND [roles].[Name] IN (N'Admin', N'Super Admin'));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovalStatus",
                table: "AspNetUsers");
        }
    }
}
