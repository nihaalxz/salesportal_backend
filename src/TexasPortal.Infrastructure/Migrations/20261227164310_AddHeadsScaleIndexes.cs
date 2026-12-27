using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TexasPortal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHeadsScaleIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_heads_created_by",
                table: "heads");

            migrationBuilder.CreateIndex(
                name: "IX_heads_created_by_type_status_deleted_at",
                table: "heads",
                columns: new[] { "created_by", "type", "status", "deleted_at" });

            migrationBuilder.CreateIndex(
                name: "IX_heads_mobile_no",
                table: "heads",
                column: "mobile_no");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_heads_created_by_type_status_deleted_at",
                table: "heads");

            migrationBuilder.DropIndex(
                name: "IX_heads_mobile_no",
                table: "heads");

            migrationBuilder.CreateIndex(
                name: "IX_heads_created_by",
                table: "heads",
                column: "created_by");
        }
    }
}
