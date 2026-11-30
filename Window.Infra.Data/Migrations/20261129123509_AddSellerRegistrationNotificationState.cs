using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Window.Infra.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSellerRegistrationNotificationState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "RecipientUserId",
                table: "SmsNotificationOutbox",
                schema: "dbo",
                type: "decimal(20,0)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SellerRegistrationNotifiedAtUtc",
                table: "Market",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SmsNotificationOutbox_RecipientUserId",
                table: "SmsNotificationOutbox",
                schema: "dbo",
                column: "RecipientUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SmsNotificationOutbox_RecipientUserId",
                table: "SmsNotificationOutbox", schema: "dbo");

            migrationBuilder.DropColumn(
                name: "RecipientUserId",
                table: "SmsNotificationOutbox");

            migrationBuilder.DropColumn(
                name: "SellerRegistrationNotifiedAtUtc",
                table: "Market");
        }
    }
}
