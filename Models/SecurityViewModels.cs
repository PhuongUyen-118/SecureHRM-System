using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using BCrypt.Net;

namespace SecureHRM.Models
{
    public static class PasswordSecurity
    {
        public static string HashPassword(string password) => BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);

        public static bool VerifyHashedPassword(string hashedPassword, string password)
        {
            if (string.IsNullOrWhiteSpace(hashedPassword) || string.IsNullOrWhiteSpace(password))
            {
                return false;
            }

            try
            {
                return BCrypt.Net.BCrypt.Verify(password, hashedPassword);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsStrongPassword(string password)
        {
            if (string.IsNullOrWhiteSpace(password))
            {
                return false;
            }

            return Regex.IsMatch(password, @"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^A-Za-z0-9]).{12,}$");
        }

        public static string GenerateTemporaryPassword()
        {
            var core = Guid.NewGuid().ToString("N")[..10];
            return $"Temp!{core}A1!";
        }
    }

    public class LoginInputModel
    {
        [Required(ErrorMessage = "Vui lòng nhập tên đăng nhập.")]
        [StringLength(100)]
        [RegularExpression(@"^[a-zA-Z0-9._-]+$", ErrorMessage = "Tên đăng nhập chỉ được gồm chữ, số, dấu chấm, gạch dưới và gạch ngang.")]
        public string Username { get; set; } = string.Empty;

        [Required(ErrorMessage = "Vui lòng nhập mật khẩu.")]
        [DataType(DataType.Password)]
        [StringLength(128, MinimumLength = 8)]
        public string Password { get; set; } = string.Empty;
    }

    public class VerifyOtpInputModel
    {
        [Required(ErrorMessage = "Vui lòng nhập OTP.")]
        [RegularExpression(@"^\d{6}$", ErrorMessage = "OTP phải gồm đúng 6 chữ số.")]
        public string Otp { get; set; } = string.Empty;
    }

    public class VerifyPinInputModel
    {
        [Required]
        [RegularExpression(@"^\d{4,8}$", ErrorMessage = "PIN chỉ được gồm 4 đến 8 chữ số.")]
        public string Pin { get; set; } = string.Empty;
    }

    public class PendingLoginState
    {
        public string Username { get; set; } = string.Empty;
        public string OtpHash { get; set; } = string.Empty;
        public DateTime ExpiresAtUtc { get; set; }
        public int FailedAttempts { get; set; }
    }

    public class UserUpsertViewModel
    {
        public int Id { get; set; }

        [Required]
        [StringLength(100)]
        [RegularExpression(@"^[a-zA-Z0-9._-]+$")]
        public string Username { get; set; } = string.Empty;

        [Required]
        [StringLength(200)]
        public string FullName { get; set; } = string.Empty;

        [Phone]
        [StringLength(20)]
        public string? Phone { get; set; }

        [EmailAddress]
        [StringLength(150)]
        public string? Email { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn phòng ban.")]
        public int? DepartmentId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Vui lòng chọn vai trò.")]
        public int? RoleId { get; set; }

        [Range(0, 1000000000, ErrorMessage = "Lương không hợp lệ.")]
        public decimal? RawSalary { get; set; }
    }
}
