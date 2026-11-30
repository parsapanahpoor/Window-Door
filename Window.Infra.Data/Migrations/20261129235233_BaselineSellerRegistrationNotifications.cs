using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Window.Infra.Data.Migrations
{
    /// <inheritdoc />
    public partial class BaselineSellerRegistrationNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Stores that existed before this feature are treated as already notified so a later
            // login or mobile confirmation cannot generate a historical "new seller" message.
            // This is a baseline marker, not evidence that a message was delivered.
            migrationBuilder.Sql(
                "UPDATE [Market] SET [SellerRegistrationNotifiedAtUtc] = SYSUTCDATETIME() WHERE [SellerRegistrationNotifiedAtUtc] IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
