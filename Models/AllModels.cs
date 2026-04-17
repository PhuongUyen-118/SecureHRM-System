using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Security.Cryptography;
using System.Text;

namespace SecureHRM.Models
{
    public static class SecurityGate
    {
        private static readonly byte[] LegacyKeyBytes = Encoding.UTF8.GetBytes("E546C8DF278CD5931069B522E695D4F2");
        private static byte[]? _primaryKeyBytes;

        public static void Configure(string? base64Key)
        {
            if (string.IsNullOrWhiteSpace(base64Key))
            {
                _primaryKeyBytes = null;
                return;
            }

            var key = Convert.FromBase64String(base64Key);
            if (key.Length is not (16 or 24 or 32))
            {
                throw new InvalidOperationException("EncryptionSettings:PrimaryKey phải là khóa AES Base64 dài 16, 24 hoặc 32 byte.");
            }

            _primaryKeyBytes = key;
        }

        public static string Encrypt(string plainText)
        {
            if (string.IsNullOrWhiteSpace(plainText)) return plainText;

            using var aes = Aes.Create();
            aes.Key = GetEncryptionKey();
            aes.GenerateIV();

            using var encryptor = aes.CreateEncryptor(aes.Key, aes.IV);
            using var ms = new MemoryStream();

            ms.Write(aes.IV, 0, aes.IV.Length);

            using (var cs = new CryptoStream(ms, encryptor, CryptoStreamMode.Write))
            using (var sw = new StreamWriter(cs))
            {
                sw.Write(plainText);
            }

            return Convert.ToBase64String(ms.ToArray());
        }

        public static string Decrypt(string cipherText)
        {
            if (string.IsNullOrWhiteSpace(cipherText)) return cipherText;

            var buffer = Convert.FromBase64String(cipherText);

            if (TryDecryptModern(buffer, out var modernValue))
            {
                return modernValue;
            }

            if (TryDecryptLegacy(buffer, out var legacyValue))
            {
                return legacyValue;
            }

            throw new CryptographicException("Không thể giải mã dữ liệu.");
        }

        public static bool TryDecrypt(string? cipherText, out string plainText)
        {
            plainText = string.Empty;
            if (string.IsNullOrWhiteSpace(cipherText))
            {
                plainText = string.Empty;
                return false;
            }

            try
            {
                plainText = Decrypt(cipherText);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static byte[] GetEncryptionKey() => _primaryKeyBytes ?? LegacyKeyBytes;

        private static bool TryDecryptModern(byte[] buffer, out string plainText)
        {
            plainText = string.Empty;
            if (buffer.Length <= 16) return false;

            try
            {
                using var aes = Aes.Create();
                aes.Key = GetEncryptionKey();

                var iv = new byte[16];
                Array.Copy(buffer, 0, iv, 0, iv.Length);
                aes.IV = iv;

                using var decryptor = aes.CreateDecryptor(aes.Key, aes.IV);
                using var ms = new MemoryStream(buffer, 16, buffer.Length - 16);
                using var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read);
                using var sr = new StreamReader(cs);

                plainText = sr.ReadToEnd();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryDecryptLegacy(byte[] buffer, out string plainText)
        {
            plainText = string.Empty;

            try
            {
                using var aes = Aes.Create();
                aes.Key = LegacyKeyBytes;
                aes.IV = new byte[16];

                using var decryptor = aes.CreateDecryptor(aes.Key, aes.IV);
                using var ms = new MemoryStream(buffer);
                using var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read);
                using var sr = new StreamReader(cs);

                plainText = sr.ReadToEnd();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    // =========================
    // DEPARTMENTS
    // =========================
    public class Department
    {
        public int Id { get; set; }

        [Required]
        [StringLength(150)]
        public string Name { get; set; } = string.Empty;

        public int? ParentDepartmentId { get; set; }
        public Department? ParentDepartment { get; set; }
        public List<Department> ChildDepartments { get; set; } = new();

        public List<Employee> Employees { get; set; } = new();
        public List<User> Users { get; set; } = new();
        public List<Position> Positions { get; set; } = new();
    }

    // =========================
    // POSITIONS
    // =========================
    public class Position
    {
        public int Id { get; set; }

        [Required]
        [StringLength(150)]
        public string Name { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Description { get; set; }

        public int? DepartmentId { get; set; }
        public Department? Department { get; set; }

        public List<Employee> Employees { get; set; } = new();
    }

    // =========================
    // ROLES
    // =========================
    public class Role
    {
        public int Id { get; set; }

        [Required]
        [StringLength(100)]
        public string RoleName { get; set; } = string.Empty;

        public List<User> Users { get; set; } = new();
        public List<RolePermission> RolePermissions { get; set; } = new();
    }

    // =========================
    // PERMISSIONS
    // =========================
    public class Permission
    {
        public int Id { get; set; }

        [Required]
        [StringLength(150)]
        public string PermissionName { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Description { get; set; }

        public List<RolePermission> RolePermissions { get; set; } = new();
    }

    // =========================
    // ROLE PERMISSIONS
    // =========================
    public class RolePermission
    {
        public int RoleId { get; set; }
        public Role Role { get; set; } = null!;

        public int PermissionId { get; set; }
        public Permission Permission { get; set; } = null!;
    }

    // =========================
    // EMPLOYEES
    // =========================
    public class Employee
    {
        public int Id { get; set; }

        [Required]
        [StringLength(50)]
        public string EmployeeCode { get; set; } = string.Empty;

        [Required]
        [StringLength(200)]
        public string FullName { get; set; } = string.Empty;

        public DateTime? Dob { get; set; }

        [StringLength(20)]
        public string? Phone { get; set; }

        [StringLength(150)]
        public string? Email { get; set; }

        public DateTime HireDate { get; set; } = DateTime.Now;

        public bool IsActive { get; set; } = true;

        [StringLength(50)]
        public string? ContractType { get; set; }

        public DateTime? ContractStartDate { get; set; }
        public DateTime? ContractEndDate { get; set; }

        [StringLength(100)]
        public string? Qualification { get; set; }

        [StringLength(2000)]
        public string? WorkHistory { get; set; }

        [StringLength(50)]
        public string? NationalIdEncrypted { get; set; }

        [NotMapped]
        public string? NationalId
        {
            get => string.IsNullOrWhiteSpace(NationalIdEncrypted) || !SecurityGate.TryDecrypt(NationalIdEncrypted, out var decrypted) ? null : decrypted;
            set => NationalIdEncrypted = string.IsNullOrWhiteSpace(value) ? null : SecurityGate.Encrypt(value);
        }

        public int? ManagerId { get; set; }
        public Employee? Manager { get; set; }
        public List<Employee> DirectReports { get; set; } = new();

        // Department
        public int DepartmentId { get; set; }
        public Department Department { get; set; } = null!;

        // Position
        public int? PositionId { get; set; }
        public Position? Position { get; set; }

        // Optional link sang User nếu nhân viên có tài khoản hệ thống
        public int? UserId { get; set; }
        public User? User { get; set; }

        public List<Attendance> Attendances { get; set; } = new();
        public List<LeaveRequest> LeaveRequests { get; set; } = new();
        public List<AttendanceRequest> AttendanceRequests { get; set; } = new();
        public List<SalaryStructure> SalaryStructures { get; set; } = new();
        public List<Payroll> Payrolls { get; set; } = new();
        public List<SecureEmployeeDocument> SecureDocuments { get; set; } = new();
    }

    // =========================
    // USERS
    // =========================
    public class User
    {
        public int Id { get; set; }

        [Required]
        [StringLength(100)]
        public string Username { get; set; } = string.Empty;

        [Required]
        [StringLength(255)]
        public string Password { get; set; } = string.Empty;

        [StringLength(200)]
        public string? FullName { get; set; }

        public DateTime? Dob { get; set; }

        [StringLength(20)]
        public string? Phone { get; set; }

        [StringLength(150)]
        public string? Email { get; set; }

        [StringLength(300)]
        public string? AvatarPath { get; set; }

        // Role
        public int RoleId { get; set; }
        public Role Role { get; set; } = null!;

        // Department
        public int? DepartmentId { get; set; }
        public Department? Department { get; set; }

        // Giữ lại để tương thích code cũ
        public string? EncryptedSalary { get; set; }

        [NotMapped]
        public decimal BaseSalary
        {
            get
            {
                return SecurityGate.TryDecrypt(EncryptedSalary, out var decrypted) && decimal.TryParse(decrypted, out var s) ? s : 0;
            }
            set
            {
                EncryptedSalary = SecurityGate.Encrypt(value.ToString());
            }
        }

        public Employee? EmployeeProfile { get; set; }

        public List<LoginHistory> LoginHistories { get; set; } = new();
        public string PasswordHash { get; set; } = string.Empty;

        public int FailedLoginAttempts { get; set; } = 0;
        public DateTime? LockoutEndUtc { get; set; }
        public DateTime? LastFailedLoginUtc { get; set; }

        public int FailedPinAttempts { get; set; } = 0;
        public DateTime? PinLockoutEndUtc { get; set; }
        public DateTime? LastFailedPinUtc { get; set; }
    }

    // =========================
    // ATTENDANCE
    // =========================
    public class Attendance
    {
        public int Id { get; set; }

        public int UserId { get; set; }
        public User User { get; set; }

        public DateTime Date { get; set; } = DateTime.Now.Date;

        public TimeSpan? CheckIn { get; set; }
        public TimeSpan? CheckOut { get; set; }

        public string? Status { get; set; } // Đúng giờ / Đi muộn / Vắng
    }

    // =========================
    // LEAVE REQUESTS
    // =========================
    public class LeaveRequest
    {
        public int Id { get; set; }

        public int EmployeeId { get; set; }
        public Employee Employee { get; set; } = null!;

        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }

        [Required]
        [StringLength(50)]
        public string LeaveType { get; set; } = "Annual";

        [StringLength(1000)]
        public string? Reason { get; set; }

        [Required]
        [StringLength(50)]
        public string Status { get; set; } = "Pending"; // Pending / Approved / Rejected

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public string? Note { get; set; }

        public DateTime StartDate { get; set; } 
        public DateTime EndDate { get; set; }
    }

    // =========================
    // SALARY STRUCTURES
    // =========================
    public class SalaryStructure
    {
        public int Id { get; set; }

        public int EmployeeId { get; set; }
        public Employee Employee { get; set; } = null!;

        public decimal BasicSalary { get; set; }
        public decimal Allowance { get; set; }
        public decimal Bonus { get; set; }
        public decimal Insurance { get; set; }
        public decimal Tax { get; set; }

        public DateTime EffectiveFrom { get; set; } = DateTime.Now;
        public DateTime? EffectiveTo { get; set; }
        public decimal BaseSalary { get; internal set; }
    }

    // =========================
    // PAYROLL
    // =========================
    public class Payroll
    {
        public int Id { get; set; }

        public int EmployeeId { get; set; }
        public Employee Employee { get; set; } = null!;

        public int Month { get; set; }
        public int Year { get; set; }

        public decimal BasicSalary { get; set; }
        public decimal Allowance { get; set; }
        public decimal Bonus { get; set; }
        public decimal Deduction { get; set; }
        public decimal NetSalary { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public string? Note { get; set; }
        public string Status { get; set; } = "New";
    }

    // =========================
    // HOLIDAYS
    // =========================
    public class Holiday
    {
        public int Id { get; set; }

        [Required]
        [StringLength(150)]
        public string Name { get; set; } = string.Empty;

        public DateTime Date { get; set; }

        public bool IsPaidLeave { get; set; } = true;
    }


    // =========================
    // ATTENDANCE / OT REQUESTS
    // =========================
    public class AttendanceRequest
    {
        public int Id { get; set; }

        public int EmployeeId { get; set; }
        public Employee Employee { get; set; } = null!;

        [Required]
        [StringLength(50)]
        public string RequestType { get; set; } = "LateArrival"; // LateArrival / Overtime / BusinessTrip / WorkFromHome

        public DateTime RequestDate { get; set; } = DateTime.Today;

        public decimal Hours { get; set; }

        [StringLength(1000)]
        public string? Reason { get; set; }

        [Required]
        [StringLength(50)]
        public string Status { get; set; } = "Pending";

        public bool IsPaid { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    // =========================
    // SECURE EMPLOYEE DOCUMENTS
    // =========================
    public class SecureEmployeeDocument
    {
        public int Id { get; set; }

        public int EmployeeId { get; set; }
        public Employee Employee { get; set; } = null!;

        [Required]
        [StringLength(255)]
        public string FileName { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string ContentType { get; set; } = "application/octet-stream";

        [Required]
        public string EncryptedContent { get; set; } = string.Empty;

        [StringLength(100)]
        public string Category { get; set; } = "Contract";

        public DateTime UploadedAt { get; set; } = DateTime.Now;

        [StringLength(100)]
        public string? UploadedBy { get; set; }
    }

    // =========================
    // SALARY FORMULA CONFIG
    // =========================
    public class SalaryFormulaConfig
    {
        public int Id { get; set; }

        [StringLength(150)]
        public string Name { get; set; } = "Default";

        public decimal StandardWorkDays { get; set; } = 26;
        public decimal LunchAllowance { get; set; } = 730000;
        public decimal FuelAllowance { get; set; } = 500000;
        public decimal AttendanceBonus { get; set; } = 500000;
        public decimal OvertimeRate { get; set; } = 1.5m;
        public decimal BhxhRate { get; set; } = 0.08m;
        public decimal BhytRate { get; set; } = 0.015m;
        public decimal BhtnRate { get; set; } = 0.01m;
        public decimal PitRate { get; set; } = 0.05m;
        public bool IsDefault { get; set; } = true;
        public DateTime EffectiveFrom { get; set; } = DateTime.Today;
    }


    public class ReportHistory
    {
        public int Id { get; set; }

        public DateTime ExportedAt { get; set; } = DateTime.Now;

        [StringLength(100)]
        public string? ExportedBy { get; set; }

        [Required]
        [StringLength(500)]
        public string FilePath { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string ReportType { get; set; } = string.Empty;

        [StringLength(255)]
        public string FileName { get; set; } = string.Empty;
    }

    public class Notification
    {
        public int Id { get; set; }

        [Required]
        [StringLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [StringLength(2000)]
        public string Message { get; set; } = string.Empty;

        [StringLength(50)]
        public string AudienceRole { get; set; } = "All";

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        [StringLength(100)]
        public string? CreatedBy { get; set; }
    }

    // =========================
    // AUDIT LOGS
    // =========================
    public class AuditLog
    {
        public int Id { get; set; }

        [StringLength(100)]
        public string? UserName { get; set; }

        [Required]
        [StringLength(100)]
        public string Action { get; set; } = string.Empty;

        [StringLength(2000)]
        public string? Details { get; set; }

        [StringLength(100)]
        public string? IPAddress { get; set; }

        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    // =========================
    // LOGIN HISTORY
    // =========================
    public class LoginHistory
    {
        public int Id { get; set; }

        public int? UserId { get; set; }
        public User? User { get; set; }

        [StringLength(100)]
        public string? Username { get; set; }

        public DateTime LoginTime { get; set; } = DateTime.Now;

        [StringLength(100)]
        public string? IPAddress { get; set; }

        public bool IsSuccess { get; set; }

        [StringLength(500)]
        public string? UserAgent { get; set; }
    }
}
