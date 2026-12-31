using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TexasPortal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVisaGroupTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "group_sequence",
                table: "sales_visa_applications",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "group_total_count",
                table: "sales_visa_applications",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "visa_group_id",
                table: "sales_visa_applications",
                type: "nvarchar(36)",
                maxLength: 36,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_sales_visa_applications_visa_group_id",
                table: "sales_visa_applications",
                column: "visa_group_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_sales_visa_applications_visa_group_id",
                table: "sales_visa_applications");

            migrationBuilder.DropColumn(
                name: "group_sequence",
                table: "sales_visa_applications");

            migrationBuilder.DropColumn(
                name: "group_total_count",
                table: "sales_visa_applications");

            migrationBuilder.DropColumn(
                name: "visa_group_id",
                table: "sales_visa_applications");
        }
    }
}
