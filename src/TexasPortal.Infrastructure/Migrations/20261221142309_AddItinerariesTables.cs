using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TexasPortal.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddItinerariesTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "itineraries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentNumber = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    HeadId = table.Column<long>(type: "bigint", nullable: true),
                    AgentId = table.Column<long>(type: "bigint", nullable: true),
                    LeadId = table.Column<long>(type: "bigint", nullable: true),
                    QuotationId = table.Column<long>(type: "bigint", nullable: true),
                    ClientType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ClientName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ClientContact = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ClientEmail = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    Title = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Destinations = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    StartDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EndDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DurationDays = table.Column<int>(type: "int", nullable: false),
                    Nights = table.Column<int>(type: "int", nullable: false),
                    AdultsCount = table.Column<int>(type: "int", nullable: false),
                    ChildrenCount = table.Column<int>(type: "int", nullable: false),
                    TravelType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    HotelCategory = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Currency = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    PricePerPerson = table.Column<decimal>(type: "decimal(15,3)", precision: 15, scale: 3, nullable: true),
                    TotalEstimatedPrice = table.Column<decimal>(type: "decimal(15,3)", precision: 15, scale: 3, nullable: true),
                    ShowPricesInPdf = table.Column<bool>(type: "bit", nullable: false),
                    InclusionsText = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ExclusionsText = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TermsText = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    InternalNotes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    IsTemplate = table.Column<bool>(type: "bit", nullable: false),
                    TemplateName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_itineraries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_itineraries_heads_HeadId",
                        column: x => x.HeadId,
                        principalTable: "heads",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_itineraries_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "itinerary_days",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ItineraryId = table.Column<long>(type: "bigint", nullable: false),
                    DayNumber = table.Column<int>(type: "int", nullable: false),
                    Date = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    City = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Summary = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AccommodationName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    RoomType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    MealPlan = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    TransportSummary = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_itinerary_days", x => x.Id);
                    table.ForeignKey(
                        name: "FK_itinerary_days_itineraries_ItineraryId",
                        column: x => x.ItineraryId,
                        principalTable: "itineraries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "itinerary_activities",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ItineraryDayId = table.Column<long>(type: "bigint", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    TimeSlot = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Category = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Location = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    RefDetails = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    IsIncluded = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_itinerary_activities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_itinerary_activities_itinerary_days_ItineraryDayId",
                        column: x => x.ItineraryDayId,
                        principalTable: "itinerary_days",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Itineraries_DocumentNumber",
                table: "itineraries",
                column: "DocumentNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_itineraries_HeadId",
                table: "itineraries",
                column: "HeadId");

            migrationBuilder.CreateIndex(
                name: "IX_Itineraries_IsTemplate",
                table: "itineraries",
                column: "IsTemplate");

            migrationBuilder.CreateIndex(
                name: "IX_Itineraries_Status",
                table: "itineraries",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Itineraries_UserId_DeletedAt",
                table: "itineraries",
                columns: new[] { "UserId", "DeletedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ItineraryActivities_DayId_SortOrder",
                table: "itinerary_activities",
                columns: new[] { "ItineraryDayId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ItineraryDays_ItineraryId_DayNumber",
                table: "itinerary_days",
                columns: new[] { "ItineraryId", "DayNumber" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "itinerary_activities");

            migrationBuilder.DropTable(
                name: "itinerary_days");

            migrationBuilder.DropTable(
                name: "itineraries");
        }
    }
}
