using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TexasPortal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddVisaSharedToCustomer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "shared_to_customer",
                table: "sales_visa_applications",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "shared_to_customer_at_utc",
                table: "sales_visa_applications",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "shared_to_customer_by_user_id",
                table: "sales_visa_applications",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "shared_to_customer",
                table: "sales_visa_applications");

            migrationBuilder.DropColumn(
                name: "shared_to_customer_at_utc",
                table: "sales_visa_applications");

            migrationBuilder.DropColumn(
                name: "shared_to_customer_by_user_id",
                table: "sales_visa_applications");
        }
    }
}
