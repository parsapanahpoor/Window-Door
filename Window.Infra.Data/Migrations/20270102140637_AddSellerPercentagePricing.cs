using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Window.Infra.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSellerPercentagePricing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "GlobalMarkupPercentage",
                table: "Market",
                type: "decimal(7,2)",
                precision: 7,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "PricingMode",
                table: "Market",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "PricingSelectedAtUtc",
                table: "Market",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PricingUpdatedAtUtc",
                table: "Market",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GlassPricingOverrides",
                columns: table => new
                {
                    UserId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                    GlassId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                    SpecialPercentage = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    ManualPrice = table.Column<int>(type: "int", nullable: true),
                    UseManual = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GlassPricingOverrides", x => new { x.UserId, x.GlassId });
                    table.ForeignKey(
                        name: "FK_GlassPricingOverrides_Glasses_GlassId",
                        column: x => x.GlassId,
                        principalTable: "Glasses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GlassPricingOverrides_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PricingRevisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PricingRevisions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReferenceGlassRates",
                columns: table => new
                {
                    GlassId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                    Price = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReferenceGlassRates", x => x.GlassId);
                    table.ForeignKey(
                        name: "FK_ReferenceGlassRates_Glasses_GlassId",
                        column: x => x.GlassId,
                        principalTable: "Glasses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReferencePriceChanges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MainBrandId = table.Column<decimal>(type: "decimal(20,0)", nullable: true),
                    ItemId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                    PreviousPrice = table.Column<int>(type: "int", nullable: true),
                    Price = table.Column<int>(type: "int", nullable: false),
                    UpdatedByUserId = table.Column<decimal>(type: "decimal(20,0)", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReferencePriceChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReferenceSegmentRates",
                columns: table => new
                {
                    MainBrandId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                    SegmentId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                    Price = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReferenceSegmentRates", x => new { x.MainBrandId, x.SegmentId });
                    table.ForeignKey(
                        name: "FK_ReferenceSegmentRates_MainBrands_MainBrandId",
                        column: x => x.MainBrandId,
                        principalTable: "MainBrands",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReferenceSegmentRates_Segments_SegmentId",
                        column: x => x.SegmentId,
                        principalTable: "Segments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SegmentPricingOverrides",
                columns: table => new
                {
                    UserId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                    MainBrandId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                    SegmentId = table.Column<decimal>(type: "decimal(20,0)", nullable: false),
                    SpecialPercentage = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: true),
                    ManualPrice = table.Column<int>(type: "int", nullable: true),
                    UseManual = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SegmentPricingOverrides", x => new { x.UserId, x.MainBrandId, x.SegmentId });
                    table.ForeignKey(
                        name: "FK_SegmentPricingOverrides_MainBrands_MainBrandId",
                        column: x => x.MainBrandId,
                        principalTable: "MainBrands",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SegmentPricingOverrides_Segments_SegmentId",
                        column: x => x.SegmentId,
                        principalTable: "Segments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SegmentPricingOverrides_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "PricingRevisions",
                columns: new[] { "Id", "Revision" },
                values: new object[] { 1, 0L });

            migrationBuilder.CreateIndex(
                name: "IX_GlassPricingOverrides_GlassId",
                table: "GlassPricingOverrides",
                column: "GlassId");

            migrationBuilder.CreateIndex(
                name: "IX_ReferencePriceChanges_MainBrandId_UpdatedAtUtc",
                table: "ReferencePriceChanges",
                columns: new[] { "MainBrandId", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ReferenceSegmentRates_SegmentId",
                table: "ReferenceSegmentRates",
                column: "SegmentId");

            migrationBuilder.CreateIndex(
                name: "IX_SegmentPricingOverrides_MainBrandId",
                table: "SegmentPricingOverrides",
                column: "MainBrandId");

            migrationBuilder.CreateIndex(
                name: "IX_SegmentPricingOverrides_SegmentId",
                table: "SegmentPricingOverrides",
                column: "SegmentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GlassPricingOverrides");

            migrationBuilder.DropTable(
                name: "PricingRevisions");

            migrationBuilder.DropTable(
                name: "ReferenceGlassRates");

            migrationBuilder.DropTable(
                name: "ReferencePriceChanges");

            migrationBuilder.DropTable(
                name: "ReferenceSegmentRates");

            migrationBuilder.DropTable(
                name: "SegmentPricingOverrides");

            migrationBuilder.DropColumn(
                name: "GlobalMarkupPercentage",
                table: "Market");

            migrationBuilder.DropColumn(
                name: "PricingMode",
                table: "Market");

            migrationBuilder.DropColumn(
                name: "PricingSelectedAtUtc",
                table: "Market");

            migrationBuilder.DropColumn(
                name: "PricingUpdatedAtUtc",
                table: "Market");
        }
    }
}
