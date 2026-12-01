using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestaurantOrdering.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiTranslationUsageLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_TranslationJobs_Id_RestaurantId",
                table: "TranslationJobs",
                columns: new[] { "Id", "RestaurantId" });

            migrationBuilder.CreateTable(
                name: "AiUsageOperations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RestaurantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TranslationJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AttemptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AttemptNumber = table.Column<int>(type: "int", nullable: false),
                    Category = table.Column<byte>(type: "tinyint", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    RequestedModel = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ReportedModel = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ServiceTier = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: true),
                    ProviderRequestId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ProviderResponseId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DispatchedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Outcome = table.Column<byte>(type: "tinyint", nullable: false),
                    TranslationDisposition = table.Column<byte>(type: "tinyint", nullable: true),
                    UsageStatus = table.Column<byte>(type: "tinyint", nullable: false),
                    InputTokens = table.Column<int>(type: "int", nullable: true),
                    OutputTokens = table.Column<int>(type: "int", nullable: true),
                    TotalTokens = table.Column<int>(type: "int", nullable: true),
                    CachedInputTokens = table.Column<int>(type: "int", nullable: true),
                    CacheWriteTokens = table.Column<int>(type: "int", nullable: true),
                    CacheWrite30MinuteTokens = table.Column<int>(type: "int", nullable: true),
                    CacheWrite12HourTokens = table.Column<int>(type: "int", nullable: true),
                    ReasoningOutputTokens = table.Column<int>(type: "int", nullable: true),
                    PricingVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: true),
                    InputPerMillion = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    CachedInputPerMillion = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    OutputPerMillion = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    CacheWrite30MinutePerMillion = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    CacheWrite12HourPerMillion = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    EstimatedCost = table.Column<decimal>(type: "decimal(24,12)", precision: 24, scale: 12, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiUsageOperations", x => x.Id);
                    table.CheckConstraint("CK_AiUsageOperations_AttemptNumber", "[AttemptNumber] >= 1");
                    table.CheckConstraint("CK_AiUsageOperations_Completion", "([Outcome] = 1 AND [CompletedAt] IS NULL) OR ([Outcome] <> 1 AND [CompletedAt] IS NOT NULL)");
                    table.CheckConstraint("CK_AiUsageOperations_Dispatch", "([DispatchedAt] IS NULL OR [DispatchedAt] >= [RequestedAt]) AND ([CompletedAt] IS NULL OR ([DispatchedAt] IS NOT NULL AND [CompletedAt] >= [DispatchedAt]))");
                    table.CheckConstraint("CK_AiUsageOperations_EstimatedCost", "[EstimatedCost] IS NULL OR ([EstimatedCost] >= 0 AND [PricingVersion] IS NOT NULL AND [Currency] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_AiUsageOperations_Restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "Restaurants",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AiUsageOperations_TranslationJobs_TranslationJobId_RestaurantId",
                        columns: x => new { x.TranslationJobId, x.RestaurantId },
                        principalTable: "TranslationJobs",
                        principalColumns: new[] { "Id", "RestaurantId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiUsageOperations_RequestedAt",
                table: "AiUsageOperations",
                column: "RequestedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AiUsageOperations_RestaurantId_RequestedAt",
                table: "AiUsageOperations",
                columns: new[] { "RestaurantId", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiUsageOperations_TranslationJobId_AttemptId",
                table: "AiUsageOperations",
                columns: new[] { "TranslationJobId", "AttemptId" });

            migrationBuilder.CreateIndex(
                name: "IX_AiUsageOperations_TranslationJobId_AttemptNumber",
                table: "AiUsageOperations",
                columns: new[] { "TranslationJobId", "AttemptNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_AiUsageOperations_TranslationJobId_RestaurantId",
                table: "AiUsageOperations",
                columns: new[] { "TranslationJobId", "RestaurantId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiUsageOperations");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_TranslationJobs_Id_RestaurantId",
                table: "TranslationJobs");
        }
    }
}
