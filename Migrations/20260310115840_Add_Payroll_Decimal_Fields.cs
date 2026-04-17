using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecureHRM.Migrations
{
    /// <inheritdoc />
    public partial class Add_Payroll_Decimal_Fields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: 2,
                column: "Email",
                value: "2005phuonguyengoden@gmail.com");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Users",
                keyColumn: "Id",
                keyValue: 2,
                column: "Email",
                value: "ketoan@securehrm.com");
        }
    }
}
