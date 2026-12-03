using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestaurantOrdering.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FinalizeAiBudgetSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiBudgetReservations_Period",
                table: "AiBudgetReservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AiBudgetPolicies_Period",
                table: "AiBudgetPolicies");

            migrationBuilder.AddColumn<string>(
                name: "SettledPricingVersion",
                table: "AiBudgetReservations",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SettledSourceCost",
                table: "AiBudgetReservations",
                type: "decimal(24,12)",
                precision: 24,
                scale: 12,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SettledSourceCurrency",
                table: "AiBudgetReservations",
                type: "varchar(3)",
                unicode: false,
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiBudgetReservations_Period",
                table: "AiBudgetReservations",
                sql: "SUBSTRING(CAST([Period] AS char(10)), 9, 2) = '01'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiBudgetReservations_SourceCost",
                table: "AiBudgetReservations",
                sql: "([SettledSourceCost] IS NULL AND [SettledSourceCurrency] IS NULL AND [SettledPricingVersion] IS NULL) OR ([SettledSourceCost] IS NOT NULL AND [SettledSourceCost] >= 0 AND [SettledSourceCurrency] IS NOT NULL AND [SettledPricingVersion] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiBudgetPolicies_Period",
                table: "AiBudgetPolicies",
                sql: "SUBSTRING(CAST([Period] AS char(10)), 9, 2) = '01'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiBudgetReservations_Period",
                table: "AiBudgetReservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AiBudgetReservations_SourceCost",
                table: "AiBudgetReservations");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AiBudgetPolicies_Period",
                table: "AiBudgetPolicies");

            migrationBuilder.DropColumn(
                name: "SettledPricingVersion",
                table: "AiBudgetReservations");

            migrationBuilder.DropColumn(
                name: "SettledSourceCost",
                table: "AiBudgetReservations");

            migrationBuilder.DropColumn(
                name: "SettledSourceCurrency",
                table: "AiBudgetReservations");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiBudgetReservations_Period",
                table: "AiBudgetReservations",
                sql: "DAY([Period]) = 1");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiBudgetPolicies_Period",
                table: "AiBudgetPolicies",
                sql: "DAY([Period]) = 1");
        }
    }
}
