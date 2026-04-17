using Microsoft.EntityFrameworkCore;
using SecureHRM.Data;
using SecureHRM.Models;

namespace SecureHRM.Services
{
    public static class AppDbSeeder
    {
        public static async Task SeedAsync(AppDbContext db, ILogger logger)
        {
            await db.Database.MigrateAsync();

            if (!await db.Permissions.AnyAsync())
            {
                db.Permissions.AddRange(GetDefaultPermissions());
                await db.SaveChangesAsync();
            }

            await SeedRolePermissionsAsync(db);
            await SeedPositionsAsync(db);
            await SeedUsersAndEmployeesAsync(db);
            await SeedAttendanceAsync(db);
            await SeedLeaveAndAttendanceRequestsAsync(db);
            await SeedCompensationAsync(db);
            await SeedDocumentsAsync(db);
            await SeedLogsAsync(db);

            logger.LogInformation("SecureHRM demo seed completed successfully.");
        }

        private static IEnumerable<Permission> GetDefaultPermissions() =>
        [
            new Permission { PermissionName = "Dashboard.View", Description = "Xem dashboard hệ thống" },
            new Permission { PermissionName = "Employees.View", Description = "Xem danh sách nhân sự" },
            new Permission { PermissionName = "Employees.Manage", Description = "Tạo/cập nhật/xóa nhân sự" },
            new Permission { PermissionName = "Departments.Manage", Description = "Quản lý phòng ban" },
            new Permission { PermissionName = "Positions.Manage", Description = "Quản lý chức vụ" },
            new Permission { PermissionName = "Attendance.View", Description = "Xem chấm công" },
            new Permission { PermissionName = "Attendance.Approve", Description = "Duyệt đơn công/tăng ca" },
            new Permission { PermissionName = "Leave.View", Description = "Xem đơn nghỉ phép" },
            new Permission { PermissionName = "Leave.Approve", Description = "Duyệt nghỉ phép" },
            new Permission { PermissionName = "Payroll.View", Description = "Xem bảng lương" },
            new Permission { PermissionName = "Payroll.Manage", Description = "Tính và import bảng lương" },
            new Permission { PermissionName = "Payroll.Audit", Description = "Xem audit lương" },
            new Permission { PermissionName = "Security.ZeroTrust", Description = "Truy cập vùng Zero Trust" },
            new Permission { PermissionName = "Documents.Manage", Description = "Quản lý tài liệu bảo mật" },
            new Permission { PermissionName = "SystemAdmin.View", Description = "Xem màn hình quản trị hệ thống" }
        ];

        private static async Task SeedRolePermissionsAsync(AppDbContext db)
        {
            var roles = await db.Roles.AsNoTracking().ToListAsync();
            var permissions = await db.Permissions.AsNoTracking().ToListAsync();

            var map = new Dictionary<string, string[]>
            {
                ["Admin"] = permissions.Select(p => p.PermissionName).ToArray(),
                ["HR"] =
                [
                    "Dashboard.View", "Employees.View", "Employees.Manage", "Departments.Manage",
                    "Positions.Manage", "Attendance.View", "Attendance.Approve", "Leave.View",
                    "Leave.Approve", "Documents.Manage", "SystemAdmin.View"
                ],
                ["KeToan"] =
                [
                    "Dashboard.View", "Employees.View", "Attendance.View", "Leave.View",
                    "Payroll.View", "Payroll.Manage", "Payroll.Audit", "Security.ZeroTrust", "SystemAdmin.View"
                ],
                ["NhanVien"] =
                [
                    "Dashboard.View", "Attendance.View", "Leave.View", "Payroll.View"
                ]
            };

            foreach (var role in roles)
            {
                if (!map.TryGetValue(role.RoleName, out var allowedPermissions))
                {
                    continue;
                }

                foreach (var permissionName in allowedPermissions)
                {
                    var permission = permissions.FirstOrDefault(p => p.PermissionName == permissionName);
                    if (permission == null)
                    {
                        continue;
                    }

                    var exists = await db.RolePermissions.AnyAsync(rp => rp.RoleId == role.Id && rp.PermissionId == permission.Id);
                    if (!exists)
                    {
                        db.RolePermissions.Add(new RolePermission
                        {
                            RoleId = role.Id,
                            PermissionId = permission.Id
                        });
                    }
                }
            }

            await db.SaveChangesAsync();
        }

        private static async Task SeedPositionsAsync(AppDbContext db)
        {
            var departments = await db.Departments.ToDictionaryAsync(d => d.Name, d => d.Id);

            var positions = new[]
            {
                new Position { Name = "Tổng Giám Đốc", DepartmentId = departments["Ban Giám Đốc"], Description = "Điều hành toàn bộ hệ thống" },
                new Position { Name = "Trưởng phòng IT", DepartmentId = departments["Phòng Kỹ Thuật (IT)"], Description = "Quản lý đội kỹ thuật" },
                new Position { Name = "Lập trình viên .NET", DepartmentId = departments["Phòng Kỹ Thuật (IT)"], Description = "Phát triển hệ thống SecureHRM" },
                new Position { Name = "QA/QC", DepartmentId = departments["Phòng Kỹ Thuật (IT)"], Description = "Kiểm thử chất lượng phần mềm" },
                new Position { Name = "Trưởng phòng Kế Toán", DepartmentId = departments["Phòng Kế Toán"], Description = "Quản lý nghiệp vụ lương và kế toán" },
                new Position { Name = "Chuyên viên C&B", DepartmentId = departments["Phòng Kế Toán"], Description = "Vận hành lương, thưởng, bảo hiểm" },
                new Position { Name = "Chuyên viên HR", DepartmentId = departments["Ban Giám Đốc"], Description = "Quản trị hồ sơ nhân sự" }
            };

            foreach (var position in positions)
            {
                if (!await db.Positions.AnyAsync(p => p.Name == position.Name))
                {
                    db.Positions.Add(position);
                }
            }

            await db.SaveChangesAsync();
        }

        private static async Task SeedUsersAndEmployeesAsync(AppDbContext db)
        {
            var roleMap = await db.Roles.ToDictionaryAsync(r => r.RoleName, r => r.Id);
            var deptMap = await db.Departments.ToDictionaryAsync(d => d.Name, d => d.Id);
            var posMap = await db.Positions.ToDictionaryAsync(p => p.Name, p => p.Id);

            var users = new[]
            {
                new SeedUser("admin", "Admin@123", "Tổng Giám Đốc", "admin@securehrm.local", "0901234567", "Admin", "Ban Giám Đốc", 50000000m),
                new SeedUser("ketoan", "Ketoan@123", "Trưởng Phòng KT", "ketoan@securehrm.local", "0909888777", "KeToan", "Phòng Kế Toán", 25000000m),
                new SeedUser("nv01", "Nv01@123", "Nguyễn Văn Dev", "nv01@securehrm.local", "0905555666", "NhanVien", "Phòng Kỹ Thuật (IT)", 15000000m),
                new SeedUser("hr01", "Hr01@123", "Trần Thị Nhân Sự", "hr01@securehrm.local", "0903000111", "HR", "Ban Giám Đốc", 18000000m),
                new SeedUser("itlead", "Itlead@123", "Phạm Minh Lead", "itlead@securehrm.local", "0904000222", "Admin", "Phòng Kỹ Thuật (IT)", 30000000m),
                new SeedUser("acct01", "Acct01@123", "Lê Thu C&B", "acct01@securehrm.local", "0905000333", "KeToan", "Phòng Kế Toán", 17000000m),
                new SeedUser("emp02", "Emp02@123", "Hoàng Mai Tester", "emp02@securehrm.local", "0906000444", "NhanVien", "Phòng Kỹ Thuật (IT)", 14000000m),
                new SeedUser("emp03", "Emp03@123", "Bùi Gia Support", "emp03@securehrm.local", "0907000555", "NhanVien", "Phòng Kế Toán", 12500000m)
            };

            foreach (var item in users)
            {
                var user = await db.Users.FirstOrDefaultAsync(x => x.Username == item.Username);
                if (user == null)
                {
                    user = new User
                    {
                        Username = item.Username,
                        Password = string.Empty,
                        PasswordHash = PasswordSecurity.HashPassword(item.Password),
                        FullName = item.FullName,
                        Email = item.Email,
                        Phone = item.Phone,
                        RoleId = roleMap[item.RoleName],
                        DepartmentId = deptMap[item.DepartmentName],
                        EncryptedSalary = SecurityGate.Encrypt(item.BaseSalary.ToString())
                    };
                    db.Users.Add(user);
                    await db.SaveChangesAsync();
                }
                else
                {
                    user.FullName = item.FullName;
                    user.Email = item.Email;
                    user.Phone = item.Phone;
                    user.RoleId = roleMap[item.RoleName];
                    user.DepartmentId = deptMap[item.DepartmentName];
                    user.EncryptedSalary = SecurityGate.Encrypt(item.BaseSalary.ToString());
                    if (string.IsNullOrWhiteSpace(user.PasswordHash))
                    {
                        user.PasswordHash = PasswordSecurity.HashPassword(item.Password);
                        user.Password = string.Empty;
                    }
                    await db.SaveChangesAsync();
                }
            }

            var adminUser = await db.Users.FirstAsync(x => x.Username == "admin");
            var itLeadUser = await db.Users.FirstAsync(x => x.Username == "itlead");
            var ketoanUser = await db.Users.FirstAsync(x => x.Username == "ketoan");
            var hrUser = await db.Users.FirstAsync(x => x.Username == "hr01");
            var devUser = await db.Users.FirstAsync(x => x.Username == "nv01");
            var testerUser = await db.Users.FirstAsync(x => x.Username == "emp02");
            var accountantUser = await db.Users.FirstAsync(x => x.Username == "acct01");
            var supportUser = await db.Users.FirstAsync(x => x.Username == "emp03");

            var adminEmployeeId = await UpsertEmployeeAsync(db, adminUser, "EMP0001", posMap["Tổng Giám Đốc"], null, "Executive", new DateTime(2022, 1, 1), "MBA", "Lãnh đạo chuyển đổi số cho doanh nghiệp.", "079203000001");
            var itLeadEmployeeId = await UpsertEmployeeAsync(db, itLeadUser, "EMP0005", posMap["Trưởng phòng IT"], null, "Full-time", new DateTime(2023, 2, 1), "Kỹ sư CNTT", "10 năm kinh nghiệm phát triển hệ thống .NET và bảo mật.", "079203000005");
            await UpsertEmployeeAsync(db, ketoanUser, "EMP0002", posMap["Trưởng phòng Kế Toán"], null, "Full-time", new DateTime(2023, 1, 15), "Cử nhân Kế toán", "Phụ trách lương, thuế, BHXH.", "079203000002");
            await UpsertEmployeeAsync(db, hrUser, "EMP0004", posMap["Chuyên viên HR"], adminEmployeeId, "Full-time", new DateTime(2024, 3, 1), "Cử nhân Quản trị nhân lực", "Tuyển dụng và quản trị hồ sơ nhân sự.", "079203000004");
            await UpsertEmployeeAsync(db, devUser, "EMP0003", posMap["Lập trình viên .NET"], itLeadEmployeeId, "Full-time", new DateTime(2024, 4, 10), "Kỹ sư Phần mềm", "Phát triển module chấm công, nghỉ phép và phân quyền.", "079203000003");
            await UpsertEmployeeAsync(db, testerUser, "EMP0006", posMap["QA/QC"], itLeadEmployeeId, "Full-time", new DateTime(2024, 6, 15), "Cử nhân CNTT", "Kiểm thử hồi quy và kiểm thử bảo mật mức chức năng.", "079203000006");
            await UpsertEmployeeAsync(db, accountantUser, "EMP0007", posMap["Chuyên viên C&B"], null, "Full-time", new DateTime(2024, 5, 5), "Cử nhân Tài chính", "Theo dõi bảng lương, công nợ và phụ cấp.", "079203000007");
            await UpsertEmployeeAsync(db, supportUser, "EMP0008", posMap["Chuyên viên C&B"], null, "Probation", new DateTime(2025, 11, 1), "Cao đẳng Kế toán", "Hỗ trợ nhập liệu, đối soát công và lưu trữ hồ sơ.", "079203000008");
        }

        private static async Task<int?> UpsertEmployeeAsync(
            AppDbContext db,
            User user,
            string employeeCode,
            int? positionId,
            int? managerId,
            string contractType,
            DateTime hireDate,
            string qualification,
            string workHistory,
            string nationalId)
        {
            var employee = await db.Employees.FirstOrDefaultAsync(e => e.UserId == user.Id);
            if (employee == null)
            {
                employee = new Employee
                {
                    UserId = user.Id,
                    DepartmentId = user.DepartmentId ?? 1,
                    EmployeeCode = employeeCode,
                    FullName = user.FullName ?? user.Username,
                    Email = user.Email,
                    Phone = user.Phone,
                    HireDate = hireDate,
                    IsActive = true,
                    PositionId = positionId,
                    ManagerId = managerId,
                    ContractType = contractType,
                    ContractStartDate = hireDate,
                    ContractEndDate = contractType == "Probation" ? hireDate.AddMonths(2) : null,
                    Qualification = qualification,
                    WorkHistory = workHistory,
                    NationalIdEncrypted = SecurityGate.Encrypt(nationalId)
                };
                db.Employees.Add(employee);
            }
            else
            {
                employee.DepartmentId = user.DepartmentId ?? employee.DepartmentId;
                employee.EmployeeCode = employeeCode;
                employee.FullName = user.FullName ?? user.Username;
                employee.Email = user.Email;
                employee.Phone = user.Phone;
                employee.HireDate = hireDate;
                employee.PositionId = positionId;
                employee.ManagerId = managerId;
                employee.ContractType = contractType;
                employee.ContractStartDate = hireDate;
                employee.ContractEndDate = contractType == "Probation" ? hireDate.AddMonths(2) : null;
                employee.Qualification = qualification;
                employee.WorkHistory = workHistory;
                employee.NationalIdEncrypted = SecurityGate.Encrypt(nationalId);
                employee.IsActive = true;
            }

            await db.SaveChangesAsync();
            return employee.Id;
        }

        private static async Task SeedAttendanceAsync(AppDbContext db)
        {
          // return;
            var users = await db.Users.AsNoTracking().ToListAsync();
            var userIds = users.Select(u => u.Id).ToList();
            var startDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
            var endDate = DateTime.Today;

            foreach (var userId in userIds)
            {
                for (var date = startDate; date <= endDate; date = date.AddDays(1))
                {
                    if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                    {
                        continue;
                    }

                    var exists = await db.Attendances.AnyAsync(a => a.UserId == userId && a.Date.Date == date.Date);
                    if (exists)
                    {
                        continue;
                    }

                    var checkIn = new TimeSpan(8, (userId + date.Day) % 25, 0);
                    var checkOut = new TimeSpan(17, ((userId * 3) + date.Day) % 35, 0);
                    var status = checkIn > new TimeSpan(8, 15, 0) ? "Đi muộn" : "Đúng giờ";

                    if (date == endDate.AddDays(-3) && userId % 4 == 0)
                    {
                        db.Attendances.Add(new Attendance
                        {
                            UserId = userId,
                            Date = date,
                            Status = "Vắng"
                        });
                        continue;
                    }

                    db.Attendances.Add(new Attendance
                    {
                        UserId = userId,
                        Date = date,
                        CheckIn = checkIn,
                        CheckOut = checkOut,
                        Status = status
                    });
                }
            }

            await db.SaveChangesAsync();
        }

        private static async Task SeedLeaveAndAttendanceRequestsAsync(AppDbContext db)
        {
            var employees = await db.Employees.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
            if (employees.Count == 0)
            {
                return;
            }

            var leaveSeeds = new[]
            {
                new LeaveRequest { EmployeeId = employees[2].Id, FromDate = DateTime.Today.AddDays(-12), ToDate = DateTime.Today.AddDays(-11), LeaveType = "Annual", Reason = "Nghỉ phép cá nhân", Status = "Approved", CreatedAt = DateTime.Today.AddDays(-15) },
                new LeaveRequest { EmployeeId = employees[5].Id, FromDate = DateTime.Today.AddDays(2), ToDate = DateTime.Today.AddDays(2), LeaveType = "Sick", Reason = "Khám sức khỏe định kỳ", Status = "Pending", CreatedAt = DateTime.Today.AddDays(-1) },
                new LeaveRequest { EmployeeId = employees[6].Id, FromDate = DateTime.Today.AddDays(-5), ToDate = DateTime.Today.AddDays(-5), LeaveType = "Personal", Reason = "Giải quyết việc gia đình", Status = "Rejected", CreatedAt = DateTime.Today.AddDays(-7) }
            };

            foreach (var item in leaveSeeds)
            {
                var exists = await db.LeaveRequests.AnyAsync(x => x.EmployeeId == item.EmployeeId && x.FromDate.Date == item.FromDate.Date && x.ToDate.Date == item.ToDate.Date && x.LeaveType == item.LeaveType);
                if (!exists)
                {
                    db.LeaveRequests.Add(item);
                }
            }

            var requestSeeds = new[]
            {
                new AttendanceRequest { EmployeeId = employees[2].Id, RequestType = "Overtime", RequestDate = DateTime.Today.AddDays(-6), Hours = 3, Reason = "Fix lỗi release sprint", Status = "Approved", IsPaid = true, CreatedAt = DateTime.Today.AddDays(-6) },
                new AttendanceRequest { EmployeeId = employees[5].Id, RequestType = "WorkFromHome", RequestDate = DateTime.Today.AddDays(1), Hours = 8, Reason = "Kiểm thử từ xa", Status = "Pending", IsPaid = true, CreatedAt = DateTime.Today },
                new AttendanceRequest { EmployeeId = employees[6].Id, RequestType = "BusinessTrip", RequestDate = DateTime.Today.AddDays(-2), Hours = 8, Reason = "Làm việc với đối tác ngân hàng", Status = "Approved", IsPaid = true, CreatedAt = DateTime.Today.AddDays(-3) }
            };

            foreach (var item in requestSeeds)
            {
                var exists = await db.AttendanceRequests.AnyAsync(x => x.EmployeeId == item.EmployeeId && x.RequestType == item.RequestType && x.RequestDate.Date == item.RequestDate.Date);
                if (!exists)
                {
                    db.AttendanceRequests.Add(item);
                }
            }

            await db.SaveChangesAsync();
        }

        private static async Task SeedCompensationAsync(AppDbContext db)
        {
            var employees = await db.Employees.Include(e => e.User).OrderBy(e => e.Id).ToListAsync();
            foreach (var employee in employees)
            {
                var baseSalary = employee.User?.BaseSalary ?? 10000000m;
                var insurance = Math.Round(baseSalary * 0.105m, 2);
                var tax = Math.Round(baseSalary * 0.05m, 2);
                var allowance = employee.DepartmentId == 2 ? 1500000m : 1000000m;
                var bonus = employee.PositionId.HasValue ? 800000m : 300000m;
                var deduction = insurance + tax;
                var netSalary = baseSalary + allowance + bonus - deduction;

                if (!await db.SalaryStructures.AnyAsync(x => x.EmployeeId == employee.Id))
                {
                    db.SalaryStructures.Add(new SalaryStructure
                    {
                        EmployeeId = employee.Id,
                        BasicSalary = baseSalary,
                        Allowance = allowance,
                        Bonus = bonus,
                        Insurance = insurance,
                        Tax = tax,
                        EffectiveFrom = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-2)
                    });
                }

                for (int i = 1; i <= 2; i++)
                {
                    var period = DateTime.Today.AddMonths(-i);
                    var exists = await db.Payrolls.AnyAsync(x => x.EmployeeId == employee.Id && x.Month == period.Month && x.Year == period.Year);
                    if (!exists)
                    {
                        db.Payrolls.Add(new Payroll
                        {
                            EmployeeId = employee.Id,
                            Month = period.Month,
                            Year = period.Year,
                            BasicSalary = baseSalary,
                            Allowance = allowance,
                            Bonus = bonus,
                            Deduction = deduction,
                            NetSalary = netSalary,
                            CreatedAt = new DateTime(period.Year, period.Month, 25)
                        });
                    }
                }
            }

            await db.SaveChangesAsync();
        }

        private static async Task SeedDocumentsAsync(AppDbContext db)
        {
            var employees = await db.Employees.AsNoTracking().OrderBy(e => e.Id).Take(3).ToListAsync();
            foreach (var employee in employees)
            {
                if (!await db.SecureEmployeeDocuments.AnyAsync(x => x.EmployeeId == employee.Id))
                {
                    db.SecureEmployeeDocuments.Add(new SecureEmployeeDocument
                    {
                        EmployeeId = employee.Id,
                        FileName = $"{employee.EmployeeCode}_contract.txt",
                        ContentType = "text/plain",
                        EncryptedContent = SecurityGate.Encrypt($"Demo contract for {employee.FullName} - {employee.EmployeeCode}"),
                        Category = "Contract",
                        UploadedAt = DateTime.Now.AddDays(-employee.Id),
                        UploadedBy = "system-seed"
                    });
                }
            }

            await db.SaveChangesAsync();
        }

        private static async Task SeedLogsAsync(AppDbContext db)
        {
            if (!await db.AuditLogs.AnyAsync())
            {
                db.AuditLogs.AddRange(
                    new AuditLog { UserName = "system", Action = "SEED_INIT", Details = "Khởi tạo dữ liệu demo SecureHRM", IPAddress = "127.0.0.1", Timestamp = DateTime.Now.AddDays(-10) },
                    new AuditLog { UserName = "admin", Action = "POLICY_UPDATE", Details = "Cập nhật cấu hình Zero Trust cho khu vực Payroll", IPAddress = "127.0.0.1", Timestamp = DateTime.Now.AddDays(-3) },
                    new AuditLog { UserName = "hr01", Action = "CREATE_EMPLOYEE", Details = "Tạo hồ sơ nhân sự demo cho phòng IT", IPAddress = "127.0.0.1", Timestamp = DateTime.Now.AddDays(-2) },
                    new AuditLog { UserName = "ketoan", Action = "PAYROLL_PREVIEW", Details = "Xem trước bảng lương tháng hiện tại", IPAddress = "127.0.0.1", Timestamp = DateTime.Now.AddDays(-1) }
                );
            }

            if (!await db.LoginHistories.AnyAsync())
            {
                var users = await db.Users.AsNoTracking().Take(4).ToListAsync();
                foreach (var user in users)
                {
                    db.LoginHistories.Add(new LoginHistory
                    {
                        UserId = user.Id,
                        Username = user.Username,
                        LoginTime = DateTime.Now.AddHours(-user.Id * 6),
                        IPAddress = "127.0.0.1",
                        IsSuccess = true,
                        UserAgent = "SeededBrowser/1.0"
                    });
                }
            }

            await db.SaveChangesAsync();
        }

        private sealed record SeedUser(
            string Username,
            string Password,
            string FullName,
            string Email,
            string Phone,
            string RoleName,
            string DepartmentName,
            decimal BaseSalary);
    }
}
