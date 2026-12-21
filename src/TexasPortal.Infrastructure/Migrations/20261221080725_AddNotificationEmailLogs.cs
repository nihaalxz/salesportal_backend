using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TexasPortal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationEmailLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "notification_email_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    notification_id = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    service_type = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    service_id = table.Column<long>(type: "bigint", nullable: false),
                    document_number = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    applicant_names = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    trigger_event = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    recipient_type = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    recipient_name = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    recipient_email = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    subject = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    error_message = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    sent_at = table.Column<DateTime>(type: "datetime2", nullable: true),
                    created_at = table.Column<DateTime>(type: "datetime2", nullable: false),
                    updated_at = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_email_logs", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationEmailLogs_CreatedAt",
                table: "notification_email_logs",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationEmailLogs_DocumentNumber",
                table: "notification_email_logs",
                column: "document_number");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationEmailLogs_ServiceType_ServiceId",
                table: "notification_email_logs",
                columns: new[] { "service_type", "service_id" });

            migrationBuilder.CreateIndex(
                name: "IX_NotificationEmailLogs_Status",
                table: "notification_email_logs",
                column: "status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notification_email_logs");
        }
    }
}
