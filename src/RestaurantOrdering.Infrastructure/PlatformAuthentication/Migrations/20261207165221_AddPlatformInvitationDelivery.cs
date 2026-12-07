using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RestaurantOrdering.Infrastructure.PlatformAuthentication.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformInvitationDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ByEmail",
                schema: "platform",
                table: "PasswordInvitations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "EncryptedMailToken",
                schema: "platform",
                table: "PasswordInvitations",
                type: "varbinary(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Language",
                schema: "platform",
                table: "PasswordInvitations",
                type: "varchar(2)",
                unicode: false,
                maxLength: 2,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "MailAttempts",
                schema: "platform",
                table: "PasswordInvitations",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextMailUtc",
                schema: "platform",
                table: "PasswordInvitations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SmtpAcceptedUtc",
                schema: "platform",
                table: "PasswordInvitations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PasswordInvitations_NextMailUtc",
                schema: "platform",
                table: "PasswordInvitations",
                column: "NextMailUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PasswordInvitations_NextMailUtc",
                schema: "platform",
                table: "PasswordInvitations");

            migrationBuilder.DropColumn(
                name: "ByEmail",
                schema: "platform",
                table: "PasswordInvitations");

            migrationBuilder.DropColumn(
                name: "EncryptedMailToken",
                schema: "platform",
                table: "PasswordInvitations");

            migrationBuilder.DropColumn(
                name: "Language",
                schema: "platform",
                table: "PasswordInvitations");

            migrationBuilder.DropColumn(
                name: "MailAttempts",
                schema: "platform",
                table: "PasswordInvitations");

            migrationBuilder.DropColumn(
                name: "NextMailUtc",
                schema: "platform",
                table: "PasswordInvitations");

            migrationBuilder.DropColumn(
                name: "SmtpAcceptedUtc",
                schema: "platform",
                table: "PasswordInvitations");
        }
    }
}
