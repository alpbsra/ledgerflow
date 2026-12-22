using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerFlow.Payments.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentConcurrencyToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "payments",
                table: "payments",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "payments",
                table: "payments");
        }
    }
}
