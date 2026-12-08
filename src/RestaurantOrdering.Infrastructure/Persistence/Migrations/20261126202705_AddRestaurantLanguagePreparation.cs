using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestaurantOrdering.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRestaurantLanguagePreparation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPubliclyActive",
                table: "RestaurantSupportedLocales",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PreparationLastAt",
                table: "RestaurantSupportedLocales",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PreparationMenuCursor",
                table: "RestaurantSupportedLocales",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PreparationNextAt",
                table: "RestaurantSupportedLocales",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PreparationRetryAt",
                table: "RestaurantSupportedLocales",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PreparationSizeCursor",
                table: "RestaurantSupportedLocales",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PreparationSizesScanned",
                table: "RestaurantSupportedLocales",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "PreparationStartedAt",
                table: "RestaurantSupportedLocales",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RestaurantSupportedLocales_PreparationNextAt",
                table: "RestaurantSupportedLocales",
                column: "PreparationNextAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RestaurantSupportedLocales_PreparationNextAt",
                table: "RestaurantSupportedLocales");

            migrationBuilder.DropColumn(
                name: "IsPubliclyActive",
                table: "RestaurantSupportedLocales");

            migrationBuilder.DropColumn(
                name: "PreparationLastAt",
                table: "RestaurantSupportedLocales");

            migrationBuilder.DropColumn(
                name: "PreparationMenuCursor",
                table: "RestaurantSupportedLocales");

            migrationBuilder.DropColumn(
                name: "PreparationNextAt",
                table: "RestaurantSupportedLocales");

            migrationBuilder.DropColumn(
                name: "PreparationRetryAt",
                table: "RestaurantSupportedLocales");

            migrationBuilder.DropColumn(
                name: "PreparationSizeCursor",
                table: "RestaurantSupportedLocales");

            migrationBuilder.DropColumn(
                name: "PreparationSizesScanned",
                table: "RestaurantSupportedLocales");

            migrationBuilder.DropColumn(
                name: "PreparationStartedAt",
                table: "RestaurantSupportedLocales");
        }
    }
}
