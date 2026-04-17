using Microsoft.EntityFrameworkCore;
using SecureHRM.Models;

namespace SecureHRM.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<Department> Departments { get; set; }
        public DbSet<Position> Positions { get; set; }
        public DbSet<Role> Roles { get; set; }
        public DbSet<Permission> Permissions { get; set; }
        public DbSet<RolePermission> RolePermissions { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<Employee> Employees { get; set; }
        public DbSet<Attendance> Attendances { get; set; }
        public DbSet<LeaveRequest> LeaveRequests { get; set; }
        public DbSet<SalaryStructure> SalaryStructures { get; set; }
        public DbSet<Payroll> Payrolls { get; set; }
        public DbSet<AttendanceRequest> AttendanceRequests { get; set; }
        public DbSet<Holiday> Holidays { get; set; }
        public DbSet<SecureEmployeeDocument> SecureEmployeeDocuments { get; set; }
        public DbSet<SalaryFormulaConfig> SalaryFormulaConfigs { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
        public DbSet<LoginHistory> LoginHistories { get; set; }
        public DbSet<ReportHistory> ReportHistories { get; set; }
        public DbSet<Notification> Notifications { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Role>().HasData(
                new Role { Id = 1, RoleName = "Admin" },
                new Role { Id = 2, RoleName = "KeToan" },
                new Role { Id = 3, RoleName = "NhanVien" },
                new Role { Id = 4, RoleName = "HR" }
            );

            modelBuilder.Entity<Department>().HasData(
                new Department { Id = 1, Name = "Ban Giám Đốc" },
                new Department { Id = 2, Name = "Phòng Kỹ Thuật (IT)" },
                new Department { Id = 3, Name = "Phòng Kế Toán" }
            );

            modelBuilder.Entity<RolePermission>()
                .HasKey(rp => new { rp.RoleId, rp.PermissionId });

            modelBuilder.Entity<User>()
                .HasIndex(u => u.Username)
                .IsUnique();

            modelBuilder.Entity<Employee>()
                .HasIndex(e => e.EmployeeCode)
                .IsUnique();

            modelBuilder.Entity<Role>()
                .HasIndex(r => r.RoleName)
                .IsUnique();

            modelBuilder.Entity<Permission>()
                .HasIndex(p => p.PermissionName)
                .IsUnique();


            modelBuilder.Entity<Department>()
                .HasOne(d => d.ParentDepartment)
                .WithMany(d => d.ChildDepartments)
                .HasForeignKey(d => d.ParentDepartmentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Employee>()
                .HasOne(e => e.Manager)
                .WithMany(e => e.DirectReports)
                .HasForeignKey(e => e.ManagerId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Position>()
                .HasOne(p => p.Department)
                .WithMany(d => d.Positions)
                .HasForeignKey(p => p.DepartmentId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<SalaryFormulaConfig>().HasData(
                new SalaryFormulaConfig
                {
                    Id = 1,
                    Name = "Cấu hình mặc định",
                    StandardWorkDays = 26,
                    LunchAllowance = 730000,
                    FuelAllowance = 500000,
                    AttendanceBonus = 500000,
                    OvertimeRate = 1.5m,
                    BhxhRate = 0.08m,
                    BhytRate = 0.015m,
                    BhtnRate = 0.01m,
                    PitRate = 0.05m,
                    IsDefault = true,
                    EffectiveFrom = new DateTime(2026, 1, 1)
                }
            );

            modelBuilder.Entity<Holiday>().HasData(
                new Holiday { Id = 1, Name = "Tết Dương Lịch", Date = new DateTime(2026, 1, 1) },
                new Holiday { Id = 2, Name = "Giải Phóng Miền Nam", Date = new DateTime(2026, 4, 30) }
            );

            modelBuilder.Entity<Notification>().HasData(
                new Notification
                {
                    Id = 1,
                    Title = "Thông báo hệ thống",
                    Message = "Chào mừng bạn đến với SecureHRM. Những thông báo mới sẽ xuất hiện tại biểu tượng chuông.",
                    AudienceRole = "All",
                    IsActive = true,
                    CreatedAt = new DateTime(2026, 3, 18, 8, 0, 0),
                    CreatedBy = "System"
                }
            );
        }

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            configurationBuilder.Properties<decimal>().HaveColumnType("decimal(18,2)");
        }
    }
}