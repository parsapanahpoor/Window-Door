using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Window.Infra.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSellerFirstMonthPayment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SellerFirstMonthTariff",
                table: "SiteSettings",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "FirstMonthAuthority",
                table: "Market",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FirstMonthPaymentReference",
                table: "Market",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FirstMonthTariff",
                table: "Market",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SellerFirstMonthTariff",
                table: "SiteSettings");

            migrationBuilder.DropColumn(
                name: "FirstMonthAuthority",
                table: "Market");

            migrationBuilder.DropColumn(
                name: "FirstMonthPaymentReference",
                table: "Market");

            migrationBuilder.DropColumn(
                name: "FirstMonthTariff",
                table: "Market");
        }
    }
}
