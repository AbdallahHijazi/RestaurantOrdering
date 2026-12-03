using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestaurantOrdering.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiBudgetEnforcement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "BudgetDeferred",
                table: "TranslationJobs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "AiBudgetEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventKey = table.Column<string>(type: "varchar(140)", unicode: false, maxLength: 140, nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    Scope = table.Column<byte>(type: "tinyint", nullable: false),
                    RestaurantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Period = table.Column<DateOnly>(type: "date", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Threshold = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Details = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiBudgetEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AiBudgetPolicies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Scope = table.Column<byte>(type: "tinyint", nullable: false),
                    RestaurantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Period = table.Column<DateOnly>(type: "date", nullable: false),
                    Mode = table.Column<byte>(type: "tinyint", nullable: false),
                    Currency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    SpendingLimit = table.Column<decimal>(type: "decimal(24,12)", precision: 24, scale: 12, nullable: true),
                    TokenLimit = table.Column<long>(type: "bigint", nullable: true),
                    OperationLimit = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiBudgetPolicies", x => x.Id);
                    table.CheckConstraint("CK_AiBudgetPolicies_Limits", "([Mode] = 1 AND [SpendingLimit] IS NOT NULL AND [SpendingLimit] >= 0 OR [Mode] IN (2, 3, 4) AND [SpendingLimit] IS NULL) AND ([TokenLimit] IS NULL OR [TokenLimit] >= 0) AND ([OperationLimit] IS NULL OR [OperationLimit] >= 0)");
                    table.CheckConstraint("CK_AiBudgetPolicies_Period", "DAY([Period]) = 1");
                    table.CheckConstraint("CK_AiBudgetPolicies_Scope", "([Scope] = 3 AND [RestaurantId] IS NOT NULL) OR ([Scope] IN (1, 2) AND [RestaurantId] IS NULL)");
                    table.ForeignKey(
                        name: "FK_AiBudgetPolicies_Restaurants_RestaurantId",
                        column: x => x.RestaurantId,
                        principalTable: "Restaurants",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AiBudgetReservations",
                columns: table => new
                {
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Period = table.Column<DateOnly>(type: "date", nullable: false),
                    State = table.Column<byte>(type: "tinyint", nullable: false),
                    AccountingCurrency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: false),
                    AuthorizedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReservedAmount = table.Column<decimal>(type: "decimal(24,12)", precision: 24, scale: 12, nullable: true),
                    ReservedTokens = table.Column<long>(type: "bigint", nullable: true),
                    ConsumedAmount = table.Column<decimal>(type: "decimal(24,12)", precision: 24, scale: 12, nullable: true),
                    ConsumedTokens = table.Column<long>(type: "bigint", nullable: true),
                    OverrunAmount = table.Column<decimal>(type: "decimal(24,12)", precision: 24, scale: 12, nullable: true),
                    OverrunTokens = table.Column<long>(type: "bigint", nullable: true),
                    DecisionCode = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    PriceModel = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    PriceTier = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: true),
                    PriceVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    PriceCurrency = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: true),
                    InputRate = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    CachedRate = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    OutputRate = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    Write30MinuteRate = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    Write12HourRate = table.Column<decimal>(type: "decimal(16,8)", precision: 16, scale: 8, nullable: true),
                    ReservedFxVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ReservedFxRate = table.Column<decimal>(type: "decimal(20,10)", precision: 20, scale: 10, nullable: true),
                    SettledFxVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    SettledFxRate = table.Column<decimal>(type: "decimal(20,10)", precision: 20, scale: 10, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiBudgetReservations", x => x.OperationId);
                    table.CheckConstraint("CK_AiBudgetReservations_Amounts", "([ReservedAmount] IS NULL OR [ReservedAmount] >= 0) AND ([ConsumedAmount] IS NULL OR [ConsumedAmount] >= 0) AND ([ReservedTokens] IS NULL OR [ReservedTokens] >= 0) AND ([ConsumedTokens] IS NULL OR [ConsumedTokens] >= 0) AND ([OverrunAmount] IS NULL OR [OverrunAmount] >= 0) AND ([OverrunTokens] IS NULL OR [OverrunTokens] >= 0)");
                    table.CheckConstraint("CK_AiBudgetReservations_Period", "DAY([Period]) = 1");
                    table.CheckConstraint("CK_AiBudgetReservations_State", "[State] IN (1, 2, 3, 4, 5) AND ([State] <> 3 OR [ConsumedAmount] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_AiBudgetReservations_AiUsageOperations_OperationId",
                        column: x => x.OperationId,
                        principalTable: "AiUsageOperations",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_TranslationJobs_BudgetDeferred_RestaurantId_NextAttemptAt",
                table: "TranslationJobs",
                columns: new[] { "BudgetDeferred", "RestaurantId", "NextAttemptAt" },
                filter: "[BudgetDeferred] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_AiUsageOperations_DispatchedAt",
                table: "AiUsageOperations",
                column: "DispatchedAt",
                filter: "[DispatchedAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AiBudgetEvents_EventKey",
                table: "AiBudgetEvents",
                column: "EventKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiBudgetEvents_Period_OccurredAt",
                table: "AiBudgetEvents",
                columns: new[] { "Period", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiBudgetPolicies_RestaurantId",
                table: "AiBudgetPolicies",
                column: "RestaurantId");

            migrationBuilder.CreateIndex(
                name: "IX_AiBudgetPolicies_Scope_RestaurantId_Period",
                table: "AiBudgetPolicies",
                columns: new[] { "Scope", "RestaurantId", "Period" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AiBudgetReservations_Period_State",
                table: "AiBudgetReservations",
                columns: new[] { "Period", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_AiBudgetReservations_State_Period",
                table: "AiBudgetReservations",
                columns: new[] { "State", "Period" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiBudgetEvents");

            migrationBuilder.DropTable(
                name: "AiBudgetPolicies");

            migrationBuilder.DropTable(
                name: "AiBudgetReservations");

            migrationBuilder.DropIndex(
                name: "IX_TranslationJobs_BudgetDeferred_RestaurantId_NextAttemptAt",
                table: "TranslationJobs");

            migrationBuilder.DropIndex(
                name: "IX_AiUsageOperations_DispatchedAt",
                table: "AiUsageOperations");

            migrationBuilder.DropColumn(
                name: "BudgetDeferred",
                table: "TranslationJobs");
        }
    }
}
