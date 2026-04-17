using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SecureHRM.Migrations
{
    /// <inheritdoc />
    public partial class RemoveUserHasData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE Employees SET ManagerId = NULL WHERE ManagerId IN (SELECT Id FROM Employees WHERE UserId IN (1,2,3));");
            migrationBuilder.Sql("DELETE FROM Employees WHERE UserId IN (1,2,3);");
            migrationBuilder.Sql("DELETE FROM LoginHistories WHERE UserId IN (1,2,3);");
            migrationBuilder.DeleteData(
                table: "Users",
                keyColumn: "Id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "Users",
                keyColumn: "Id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "Users",
                keyColumn: "Id",
                keyValue: 3);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "Users",
                columns: new[] { "Id", "DepartmentId", "Dob", "Email", "EncryptedSalary", "FailedLoginAttempts", "FailedPinAttempts", "FullName", "LastFailedLoginUtc", "LastFailedPinUtc", "LockoutEndUtc", "Password", "PasswordHash", "Phone", "PinLockoutEndUtc", "RoleId", "Username" },
                values: new object[,]
                {
                    { 1, 1, null, "2005phuonguyengoden@gmail.com", "W+59rwkB50B/bYNyiaML4A==", 0, 0, "Tổng Giám Đốc", null, null, null, "pFspc44QWYjqFoV/J9Jcpg==", "HIDDEN", "0901234567", null, 1, "admin" },
                    { 2, 3, null, "2005phuonguyengoden@gmail.com", "eoFc5dA4sCKmnZgiPbS+yw==", 0, 0, "Trưởng Phòng KT", null, null, null, "K+PwwOJW8we8LcPw4Ew1vQ==", "HIDDEN", "0909888777", null, 2, "ketoan" },
                    { 3, 2, null, "2005phuonguyengoden@gmail.com", "K/tqTc5cOn3Ic7ygUFQPfw==", 0, 0, "Nguyễn Văn Dev", null, null, null, "iB4JZyJ68G3YO9zNLlWGvA==", "HIDDEN", "0905555666", null, 3, "nv01" }
                });
        }
    }
}
