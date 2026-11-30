using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Window.Infra.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSellerReviewCycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ReviewCycleId",
                table: "Market",
                type: "uniqueidentifier",
                nullable: true);

            // Historical stores are treated as already inside an open review cycle so a first edit
            // after installation does not produce a historical review notification.
            migrationBuilder.Sql(
                "UPDATE [Market] SET [ReviewCycleId] = NEWID() WHERE [ReviewCycleId] IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReviewCycleId",
                table: "Market");
        }
    }
}
