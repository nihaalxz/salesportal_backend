using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TexasPortal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AllowMultipleEmailAccountsPerUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserEmailAccounts_UserId",
                table: "user_email_accounts");

            migrationBuilder.AddColumn<bool>(
                name: "IsDefault",
                table: "user_email_accounts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_UserEmailAccounts_UserId_EmailAddress",
                table: "user_email_accounts",
                columns: new[] { "UserId", "EmailAddress" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserEmailAccounts_UserId_EmailAddress",
                table: "user_email_accounts");

            migrationBuilder.DropColumn(
                name: "IsDefault",
                table: "user_email_accounts");

            migrationBuilder.CreateIndex(
                name: "IX_UserEmailAccounts_UserId",
                table: "user_email_accounts",
                column: "UserId",
                unique: true);
        }
    }
}
