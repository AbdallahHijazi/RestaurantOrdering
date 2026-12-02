using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication.Migrations
{
    /// <inheritdoc />
    public partial class HardenPlatformSessionRotation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Legacy sessions contain no consumed-token history. Require reauthentication at migration.
            migrationBuilder.Sql("UPDATE [platform].[Sessions] SET [RevokedAtUtc] = SYSUTCDATETIME() WHERE [RevokedAtUtc] IS NULL");

            migrationBuilder.CreateTable(
                name: "ConsumedRefreshTokens",
                schema: "platform",
                columns: table => new
                {
                    Hash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsumedRefreshTokens", x => x.Hash);
                    table.ForeignKey(
                        name: "FK_ConsumedRefreshTokens_Sessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "platform",
                        principalTable: "Sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConsumedRefreshTokens_SessionId",
                schema: "platform",
                table: "ConsumedRefreshTokens",
                column: "SessionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConsumedRefreshTokens",
                schema: "platform");
        }
    }
}
