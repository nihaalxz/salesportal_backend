using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TexasPortal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMiniCrmLeadFieldsAndActivities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "converted_at",
                table: "leads",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "converted_head_id",
                table: "leads",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "email",
                table: "leads",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "estimated_value",
                table: "leads",
                type: "decimal(15,3)",
                precision: 15,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "follow_up_count",
                table: "leads",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "last_followed_up_at",
                table: "leads",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lost_reason",
                table: "leads",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "next_action_note",
                table: "leads",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "priority",
                table: "leads",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Warm");

            migrationBuilder.CreateTable(
                name: "lead_activities",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    lead_id = table.Column<long>(type: "bigint", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: false),
                    activity_type = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    outcome = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    note = table.Column<string>(type: "nvarchar(1500)", maxLength: 1500, nullable: true),
                    next_reminder_date = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lead_activities", x => x.id);
                    table.ForeignKey(
                        name: "FK_lead_activities_leads_lead_id",
                        column: x => x.lead_id,
                        principalTable: "leads",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_lead_activities_users_created_by",
                        column: x => x.created_by,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_leads_converted_head_id",
                table: "leads",
                column: "converted_head_id");

            migrationBuilder.CreateIndex(
                name: "IX_lead_activities_created_by",
                table: "lead_activities",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_lead_activities_lead_id_created_at",
                table: "lead_activities",
                columns: new[] { "lead_id", "created_at" });

            migrationBuilder.AddForeignKey(
                name: "FK_leads_heads_converted_head_id",
                table: "leads",
                column: "converted_head_id",
                principalTable: "heads",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_leads_heads_converted_head_id",
                table: "leads");

            migrationBuilder.DropTable(
                name: "lead_activities");

            migrationBuilder.DropIndex(
                name: "IX_leads_converted_head_id",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "converted_at",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "converted_head_id",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "email",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "estimated_value",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "follow_up_count",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "last_followed_up_at",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "lost_reason",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "next_action_note",
                table: "leads");

            migrationBuilder.DropColumn(
                name: "priority",
                table: "leads");
        }
    }
}
