using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestaurantOrdering.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMenuItemSizeTranslations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MenuItemSizeLabels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MenuItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SizeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    SourceLocaleCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ContentVersion = table.Column<int>(type: "int", nullable: false),
                    IsRetired = table.Column<bool>(type: "bit", nullable: false),
                    IsAvailable = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MenuItemSizeLabels", x => x.Id);
                    table.CheckConstraint("CK_MenuItemSizeLabels_ContentVersion", "[ContentVersion] >= 1");
                    table.ForeignKey(
                        name: "FK_MenuItemSizeLabels_LocaleDefinitions_SourceLocaleCode",
                        column: x => x.SourceLocaleCode,
                        principalTable: "LocaleDefinitions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MenuItemSizeLabels_MenuItems_MenuItemId",
                        column: x => x.MenuItemId,
                        principalTable: "MenuItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MenuItemSizeTranslations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MenuItemSizeLabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LocaleCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    PublishedSource = table.Column<byte>(type: "tinyint", nullable: true),
                    PublishedSourceVersion = table.Column<int>(type: "int", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ApprovedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DraftName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    DraftStatus = table.Column<byte>(type: "tinyint", nullable: true),
                    DraftSource = table.Column<byte>(type: "tinyint", nullable: true),
                    DraftSourceVersion = table.Column<int>(type: "int", nullable: true),
                    DraftGeneratedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DraftLastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MenuItemSizeTranslations", x => x.Id);
                    table.CheckConstraint("CK_MenuItemSizeTranslations_DraftContent", "[DraftStatus] IS NULL OR ([DraftName] IS NOT NULL AND [DraftName] <> '')");
                    table.CheckConstraint("CK_MenuItemSizeTranslations_DraftSourceVersion", "\"DraftSourceVersion\" IS NULL OR \"DraftSourceVersion\" >= 1");
                    table.CheckConstraint("CK_MenuItemSizeTranslations_DraftStatus", "\"DraftStatus\" IS NULL OR \"DraftStatus\" <> 3");
                    table.CheckConstraint("CK_MenuItemSizeTranslations_LocaleCode", "\"LocaleCode\" <> ''");
                    table.CheckConstraint("CK_MenuItemSizeTranslations_Name", "\"Name\" IS NULL OR \"Name\" <> ''");
                    table.CheckConstraint("CK_MenuItemSizeTranslations_PublishedSourceVersion", "\"PublishedSourceVersion\" IS NULL OR \"PublishedSourceVersion\" >= 1");
                    table.ForeignKey(
                        name: "FK_MenuItemSizeTranslations_AspNetUsers_ApprovedByUserId",
                        column: x => x.ApprovedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MenuItemSizeTranslations_LocaleDefinitions_LocaleCode",
                        column: x => x.LocaleCode,
                        principalTable: "LocaleDefinitions",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MenuItemSizeTranslations_MenuItemSizeLabels_MenuItemSizeLabelId",
                        column: x => x.MenuItemSizeLabelId,
                        principalTable: "MenuItemSizeLabels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MenuItemSizeLabels_MenuItemId_SizeId",
                table: "MenuItemSizeLabels",
                columns: new[] { "MenuItemId", "SizeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MenuItemSizeLabels_SourceLocaleCode",
                table: "MenuItemSizeLabels",
                column: "SourceLocaleCode");

            migrationBuilder.CreateIndex(
                name: "IX_MenuItemSizeTranslations_ApprovedByUserId",
                table: "MenuItemSizeTranslations",
                column: "ApprovedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MenuItemSizeTranslations_LocaleCode",
                table: "MenuItemSizeTranslations",
                column: "LocaleCode");

            migrationBuilder.CreateIndex(
                name: "IX_MenuItemSizeTranslations_MenuItemSizeLabelId_LocaleCode",
                table: "MenuItemSizeTranslations",
                columns: new[] { "MenuItemSizeLabelId", "LocaleCode" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MenuItemSizeTranslations");

            migrationBuilder.DropTable(
                name: "MenuItemSizeLabels");
        }
    }
}
