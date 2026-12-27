using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Window.Infra.Data.Migrations
{
    public partial class StoreSellerNationalCodeAsText : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SQL Server converts Int32 to its exact decimal representation.
            // No padding or correction of historical values: leading zeros lost in the old
            // schema cannot be reconstructed reliably and invalid data remains inspectable.
            migrationBuilder.AlterColumn<string>(
                name: "NationalCode",
                table: "MarketPersonalInfo",
                type: "nvarchar(11)",
                maxLength: 11,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Fail closed rather than corrupting new identifiers on rollback.
            migrationBuilder.Sql("""
                IF EXISTS (
                    SELECT 1 FROM [MarketPersonalInfo]
                    WHERE TRY_CONVERT(int, [NationalCode]) IS NULL
                       OR DATALENGTH([NationalCode]) <> DATALENGTH(CONVERT(nvarchar(11), TRY_CONVERT(int, [NationalCode])))
                       OR [NationalCode] COLLATE Latin1_General_100_BIN2 <> CONVERT(nvarchar(11), TRY_CONVERT(int, [NationalCode])) COLLATE Latin1_General_100_BIN2
                )
                    THROW 51000, 'NationalCode rollback cannot preserve all identifiers. Restore a validated backup or roll forward.', 1;
                """);

            migrationBuilder.AlterColumn<int>(
                name: "NationalCode",
                table: "MarketPersonalInfo",
                type: "int",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(11)",
                oldMaxLength: 11);
        }
    }
}
