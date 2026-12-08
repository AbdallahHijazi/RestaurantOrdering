using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace RestaurantOrdering.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCommercialMvp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CommercialAudit",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Snapshot = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialAudit", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CommercialCustomers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialCustomers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CommercialPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DescriptionAr = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    DescriptionEn = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Price = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Cycle = table.Column<int>(type: "int", nullable: false),
                    Available = table.Column<bool>(type: "bit", nullable: false),
                    OnlineOrders = table.Column<bool>(type: "bit", nullable: false),
                    AiTranslation = table.Column<bool>(type: "bit", nullable: false),
                    MonthlyAiOperations = table.Column<int>(type: "int", nullable: true),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialPlans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CommercialRestaurants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RestaurantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialRestaurants", x => x.Id);
                    table.UniqueConstraint("AK_CommercialRestaurants_RestaurantId", x => x.RestaurantId);
                    table.ForeignKey(
                        name: "FK_CommercialRestaurants_CommercialCustomers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "CommercialCustomers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommercialRestaurants_Restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "Restaurants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommercialSubscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RestaurantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Price = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Cycle = table.Column<int>(type: "int", nullable: false),
                    OnlineOrders = table.Column<bool>(type: "bit", nullable: false),
                    AiTranslation = table.Column<bool>(type: "bit", nullable: false),
                    MonthlyAiOperations = table.Column<int>(type: "int", nullable: true),
                    State = table.Column<int>(type: "int", nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    EndsBefore = table.Column<DateOnly>(type: "date", nullable: false),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialSubscriptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommercialSubscriptions_CommercialCustomers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "CommercialCustomers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommercialSubscriptions_CommercialPlans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "CommercialPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CommercialSubscriptions_CommercialRestaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "CommercialRestaurants",
                        principalColumn: "RestaurantId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommercialPayments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubscriptionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    PaidOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommercialPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CommercialPayments_CommercialSubscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalTable: "CommercialSubscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "CommercialPlans",
                columns: new[] { "Id", "AiTranslation", "Available", "Currency", "Cycle", "DescriptionAr", "DescriptionEn", "MonthlyAiOperations", "Name", "OnlineOrders", "Price", "Version" },
                values: new object[,]
                {
                    { new Guid("00000001-0000-0000-0000-000000000000"), true, true, "USD", 1, "", "", null, "Basic", true, 29m, new Guid("00000001-0000-0001-0000-000000000000") },
                    { new Guid("00000002-0000-0000-0000-000000000000"), true, true, "USD", 1, "", "", null, "Professional", true, 49m, new Guid("00000002-0000-0001-0000-000000000000") },
                    { new Guid("00000003-0000-0000-0000-000000000000"), true, true, "USD", 1, "", "", null, "Premium", true, 79m, new Guid("00000003-0000-0001-0000-000000000000") },
                    { new Guid("00000004-0000-0000-0000-000000000000"), true, true, "USD", 1, "", "", null, "Enterprise", true, null, new Guid("00000004-0000-0001-0000-000000000000") }
                });

            migrationBuilder.CreateIndex(
                name: "IX_CommercialAudit_SubjectId_OccurredUtc",
                table: "CommercialAudit",
                columns: new[] { "SubjectId", "OccurredUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CommercialCustomers_Email",
                table: "CommercialCustomers",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommercialPayments_SubscriptionId_Reference",
                table: "CommercialPayments",
                columns: new[] { "SubscriptionId", "Reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommercialPlans_Name",
                table: "CommercialPlans",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommercialRestaurants_CustomerId",
                table: "CommercialRestaurants",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialRestaurants_RestaurantId",
                table: "CommercialRestaurants",
                column: "RestaurantId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CommercialSubscriptions_CustomerId",
                table: "CommercialSubscriptions",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialSubscriptions_PlanId",
                table: "CommercialSubscriptions",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_CommercialSubscriptions_RestaurantId",
                table: "CommercialSubscriptions",
                column: "RestaurantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommercialAudit");

            migrationBuilder.DropTable(
                name: "CommercialPayments");

            migrationBuilder.DropTable(
                name: "CommercialSubscriptions");

            migrationBuilder.DropTable(
                name: "CommercialPlans");

            migrationBuilder.DropTable(
                name: "CommercialRestaurants");

            migrationBuilder.DropTable(
                name: "CommercialCustomers");
        }
    }
}
