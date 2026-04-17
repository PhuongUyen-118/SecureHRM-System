using ExcelDataReader;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecureHRM.Data;
using SecureHRM.Models;
using SecureHRM.Services;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace SecureHRM.Controllers
{
    [Authorize(Roles = "Admin,KeToan,HR,NhanVien")]
    public class PayrollController : Controller
    {
        private readonly AppDbContext _db;
        private readonly EmailService _emailService;
        private readonly IWebHostEnvironment _environment;
        private readonly IConfiguration _configuration;
        private readonly AppDbContext _context;


        public PayrollController(AppDbContext db, AppDbContext context, EmailService emailService, IWebHostEnvironment environment, IConfiguration configuration)
        {
            _db = db;
            _emailService = emailService;
            _environment = environment;
            _configuration = configuration;
            _context = context;
        }

        [Authorize(Roles = "Admin,KeToan,HR")]
        public async Task<IActionResult> Index(int? month, int? year)
        {
            // 1. Kiểm tra bảo mật Zero Trust (PIN)
            if (!HasValidZeroTrustSession())
            {
                return RedirectToAction("VerifyPin", "Security", new { returnUrl = $"/Payroll/Index?month={month}&year={year}" });
            }

            // 2. Xác định tháng và năm hiển thị
            int m = month ?? DateTime.Now.Month;
            int y = year ?? DateTime.Now.Year;

            ViewBag.Month = m;
            ViewBag.Year = y;

            var config = await GetFormulaConfigAsync();

            // Lấy hồ sơ nhân viên làm gốc
            var employees = await _db.Employees
                .Include(e => e.User)
                .Include(e => e.Department)
                .Include(e => e.Position)
                .AsNoTracking()
                .ToListAsync();

            // Lấy dữ liệu bảng lương đã lưu trong DB để lấy Status
            var dbPayrolls = await _db.Payrolls
                .Where(p => p.Month == m && p.Year == y)
                .AsNoTracking()
                .ToListAsync();

            // Lấy các dữ liệu liên quan để tính toán (OT, Nghỉ phép, Chấm công)
            var approvedOt = await _db.AttendanceRequests.AsNoTracking()
                .Where(x => x.Status == "Approved" && x.RequestType == "Overtime" && x.RequestDate.Month == m && x.RequestDate.Year == y)
                .ToListAsync();

            var approvedLeaves = await _db.LeaveRequests.AsNoTracking()
                .Where(x => x.Status == "Approved" && (x.FromDate.Month == m || x.ToDate.Month == m) && (x.FromDate.Year == y || x.ToDate.Year == y))
                .ToListAsync();

            var attendances = await _db.Attendances.AsNoTracking()
                .Where(a => a.Date.Month == m && a.Date.Year == y)
                .ToListAsync();

            // 4. Xử lý logic tính toán cho từng dòng lương
            var payrolls = employees.Select(e =>
            {
                // Lấy thông tin Payroll đã lưu trong DB (nếu có)
                var savedRecord = dbPayrolls.FirstOrDefault(p => p.EmployeeId == e.Id);

                // TRẠNG THÁI: Ưu tiên lấy từ bảng Payrolls (Do Kế toán trình hoặc Admin duyệt)
                string status = savedRecord?.Status ?? "New";

                // Logic tính lương (giữ nguyên các công thức của bạn)
                int? userId = e.UserId;
                int workDays = userId.HasValue ? attendances.Count(a => a.UserId == userId.Value) : 0;
                int unpaidLeaveDays = approvedLeaves.Where(x => x.EmployeeId == e.Id && x.LeaveType == "Unpaid").Sum(x => (x.ToDate.Date - x.FromDate.Date).Days + 1);

                decimal payableDays = Math.Max(0, workDays - unpaidLeaveDays);
                decimal baseSal = e.User?.BaseSalary ?? 0;

                decimal grossBase = config.StandardWorkDays == 0 ? 0 : (baseSal / config.StandardWorkDays) * payableDays;
                decimal overtimeHours = approvedOt.Where(x => x.EmployeeId == e.Id).Sum(x => x.Hours);
                decimal hourlyRate = config.StandardWorkDays == 0 ? 0 : baseSal / config.StandardWorkDays / 8m;
                decimal overtimeAmount = overtimeHours * hourlyRate * config.OvertimeRate;
                decimal attendanceBonus = payableDays >= config.StandardWorkDays ? config.AttendanceBonus : 0;

                decimal totalIncome = grossBase + config.LunchAllowance + config.FuelAllowance + attendanceBonus + overtimeAmount;
                decimal deductions = baseSal * (config.BhxhRate + config.BhytRate + config.BhtnRate);
                decimal pit = Math.Max(0, (totalIncome - deductions) * config.PitRate);
                decimal finalSalary = totalIncome - deductions - pit;

                return new PayrollViewModel
                {
                    EmpId = e.Id, // ID từ bảng Employees
                    Name = e.FullName ?? (e.User?.FullName ?? "Không tên"),
                    Department = e.Department?.Name ?? "---",
                    Role = e.Position?.Name ?? "---",
                    BaseSalary = baseSal,
                    WorkDays = workDays,
                    FinalSalary = Math.Round(finalSalary, 0),
                    Status = status // Trạng thái thực tế từ DB
                };
            }).OrderByDescending(p => p.FinalSalary).ToList();

            ViewBag.FormulaName = config.Name;
            return View(payrolls);
        }

        [Authorize(Roles = "NhanVien")]
        public async Task<IActionResult> MyPayslip(int? month, int? year)
        {
            if (!HasValidZeroTrustSession())
            {
                return RedirectToAction("VerifyPin", "Security", new { returnUrl = $"/Payroll/MyPayslip?month={month}&year={year}" });
            }

            var username = User.Identity?.Name ?? string.Empty;
            var user = await _db.Users
                .Include(u => u.Department)
                .Include(u => u.Role)
                .Include(u => u.EmployeeProfile)
                .FirstOrDefaultAsync(u => u.Username == username);

            if (user == null) return RedirectToAction("Login", "Home");

            int m = month ?? DateTime.Now.Month;
            int y = year ?? DateTime.Now.Year;

            var config = await GetFormulaConfigAsync();
            var attendances = await _db.Attendances.CountAsync(a => a.UserId == user.Id && a.Date.Month == m && a.Date.Year == y);

            var employeeId = user.EmployeeProfile?.Id
                ?? await _db.Employees.Where(e => e.UserId == user.Id).Select(e => e.Id).FirstOrDefaultAsync();

            var otHours = await _db.AttendanceRequests
                .Where(x => x.Status == "Approved"
                         && x.RequestType == "Overtime"
                         && x.EmployeeId == employeeId
                         && x.RequestDate.Month == m
                         && x.RequestDate.Year == y)
                .SumAsync(x => (decimal?)x.Hours) ?? 0m;

            var hourlyRate = config.StandardWorkDays == 0 ? 0 : user.BaseSalary / config.StandardWorkDays / 8m;
            var grossBase = config.StandardWorkDays == 0 ? 0 : (user.BaseSalary / config.StandardWorkDays) * attendances;
            var overtimeAmount = otHours * hourlyRate * config.OvertimeRate;
            var lunchAllowance = config.LunchAllowance;
            var fuelAllowance = config.FuelAllowance;
            var attendanceBonus = attendances >= config.StandardWorkDays ? config.AttendanceBonus : 0m;
            var totalIncome = grossBase + lunchAllowance + fuelAllowance + overtimeAmount + attendanceBonus;
            var insurance = user.BaseSalary * (config.BhxhRate + config.BhytRate + config.BhtnRate);
            var pit = Math.Max(0, (totalIncome - insurance) * config.PitRate);
            var net = totalIncome - insurance - pit;

            var payroll = new Payroll
            {
                EmployeeId = employeeId,
                Month = m,
                Year = y,
                BasicSalary = grossBase,
                Allowance = lunchAllowance + fuelAllowance + overtimeAmount,
                Bonus = attendanceBonus,
                Deduction = insurance + pit,
                NetSalary = net,
                CreatedAt = DateTime.Now
            };

            ViewBag.EmployeeName = user.FullName ?? user.Username;
            ViewBag.EmployeeCode = user.Username;
            ViewBag.Department = user.Department?.Name ?? "---";
            ViewBag.RoleName = user.Role?.RoleName ?? "---";
            ViewBag.Month = m;
            ViewBag.Year = y;
            ViewBag.WorkDays = attendances;
            ViewBag.OvertimeHours = otHours;
            ViewBag.HourlyRate = hourlyRate;
            ViewBag.LunchAllowance = lunchAllowance;
            ViewBag.FuelAllowance = fuelAllowance;
            ViewBag.OvertimeAmount = overtimeAmount;
            ViewBag.AttendanceBonus = attendanceBonus;
            ViewBag.TotalIncome = totalIncome;
            ViewBag.Insurance = insurance;
            ViewBag.Pit = pit;
            ViewBag.NetSalary = net;

            return View(payroll);
        }

        [Authorize(Roles = "NhanVien")]
        public async Task<IActionResult> ExportPayslipPdf(int? month, int? year)
        {
            if (!HasValidZeroTrustSession())
            {
                return RedirectToAction("VerifyPin", "Security", new { returnUrl = $"/Payroll/ExportPayslipPdf?month={month}&year={year}" });
            }

            var username = User.Identity?.Name ?? string.Empty;
            var user = await _db.Users
                .Include(u => u.Department)
                .Include(u => u.Role)
                .Include(u => u.EmployeeProfile)
                .FirstOrDefaultAsync(u => u.Username == username);

            if (user == null) return RedirectToAction("Login", "Home");

            int m = month ?? DateTime.Now.Month;
            int y = year ?? DateTime.Now.Year;

            var config = await GetFormulaConfigAsync();
            var attendances = await _db.Attendances.CountAsync(a => a.UserId == user.Id && a.Date.Month == m && a.Date.Year == y);

            var employeeId = user.EmployeeProfile?.Id
                ?? await _db.Employees.Where(e => e.UserId == user.Id).Select(e => e.Id).FirstOrDefaultAsync();

            var otHours = await _db.AttendanceRequests
                .Where(x => x.Status == "Approved"
                         && x.RequestType == "Overtime"
                         && x.EmployeeId == employeeId
                         && x.RequestDate.Month == m
                         && x.RequestDate.Year == y)
                .SumAsync(x => (decimal?)x.Hours) ?? 0m;

            var hourlyRate = config.StandardWorkDays == 0 ? 0 : user.BaseSalary / config.StandardWorkDays / 8m;
            var grossBase = config.StandardWorkDays == 0 ? 0 : (user.BaseSalary / config.StandardWorkDays) * attendances;
            var overtimeAmount = otHours * hourlyRate * config.OvertimeRate;
            var lunchAllowance = config.LunchAllowance;
            var fuelAllowance = config.FuelAllowance;
            var attendanceBonus = attendances >= config.StandardWorkDays ? config.AttendanceBonus : 0m;
            var totalIncome = grossBase + lunchAllowance + fuelAllowance + overtimeAmount + attendanceBonus;
            var insurance = user.BaseSalary * (config.BhxhRate + config.BhytRate + config.BhtnRate);
            var pit = Math.Max(0, (totalIncome - insurance) * config.PitRate);
            var net = totalIncome - insurance - pit;

            var statementNo = $"PSL-{y}{m.ToString().PadLeft(2, '0')}-{user.Username}";
            var generatedDate = DateTime.Now.ToString("dd/MM/yyyy");
            var totalDeduction = insurance + pit;
            var employeeName = user.FullName ?? user.Username;
            var department = user.Department?.Name ?? "---";
            var roleName = user.Role?.RoleName ?? "---";

            QuestPDF.Settings.License = LicenseType.Community;

            var pdfBytes = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(28);
                    page.PageColor(Colors.White);
                    page.DefaultTextStyle(x => x.FontSize(10).FontFamily("Arial"));

                    page.Content().Column(col =>
                    {
                        col.Item().Border(1).BorderColor("#D7DCE2").Column(main =>
                        {
                            // Header
                            main.Item().Padding(20).BorderBottom(2).BorderColor("#111827").Row(row =>
                            {
                                row.RelativeItem().Column(left =>
                                {
                                    left.Item().Text("SecureHRM").FontSize(22).Bold().FontColor("#111827");
                                    left.Item().PaddingTop(4).Text("Payroll & Employee Services").FontSize(10).FontColor("#4B5563");
                                    left.Item().Text("Internal Compensation Statement").FontSize(10).FontColor("#4B5563");
                                });

                                row.ConstantItem(220).AlignRight().Column(right =>
                                {
                                    right.Item().AlignRight().Text("Payslip").FontSize(28).Bold().FontColor("#111827");
                                    right.Item().PaddingTop(6).AlignRight().Text($"Reference: {statementNo}").FontSize(10).FontColor("#374151");
                                    right.Item().AlignRight().Text($"Generated: {generatedDate}").FontSize(10).FontColor("#374151");
                                });
                            });

                            // Meta 2 columns
                            main.Item().Row(row =>
                            {
                                row.RelativeItem().BorderBottom(1).BorderColor("#D1D5DB").Padding(20).Column(c =>
                                {
                                    c.Item().Text("EMPLOYEE INFORMATION").FontSize(9).Bold().FontColor("#6B7280");
                                    c.Item().PaddingTop(8).Text(employeeName).FontSize(16).Bold().FontColor("#111827");
                                    c.Item().Text($"Employee ID: {user.Username}").FontSize(10).FontColor("#111827");
                                    c.Item().Text($"Department: {department}").FontSize(10).FontColor("#111827");
                                    c.Item().Text($"Role: {roleName}").FontSize(10).FontColor("#111827");
                                });

                                row.RelativeItem().BorderLeft(1).BorderBottom(1).BorderColor("#D1D5DB").Padding(20).Column(c =>
                                {
                                    c.Item().Text("STATEMENT DETAILS").FontSize(9).Bold().FontColor("#6B7280");
                                    c.Item().PaddingTop(8).Text($"Payroll Period: {m}/{y}").FontSize(10).FontColor("#111827");
                                    c.Item().Text($"Workdays: {attendances}").FontSize(10).FontColor("#111827");
                                    c.Item().Text($"Overtime: {otHours:0.##} giờ").FontSize(10).FontColor("#111827");
                                });
                            });

                            // Table
                            main.Item().PaddingHorizontal(20).PaddingTop(10).Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.ConstantColumn(90);
                                    columns.RelativeColumn();
                                    columns.ConstantColumn(120);
                                });

                                table.Header(header =>
                                {
                                    header.Cell().BorderBottom(2).BorderColor("#111827").PaddingVertical(8)
                                        .Text("CODE").Bold().FontSize(9);

                                    header.Cell().BorderBottom(2).BorderColor("#111827").PaddingVertical(8)
                                        .Text("DESCRIPTION").Bold().FontSize(9);

                                    header.Cell().BorderBottom(2).BorderColor("#111827").PaddingVertical(8).AlignRight()
                                        .Text("AMOUNT").Bold().FontSize(9);
                                });

                                void AddRow(string code, string title, string note, decimal amount, bool negative = false)
                                {
                                    table.Cell().BorderBottom(1).BorderColor("#E5E7EB").PaddingVertical(10)
                                        .Text(code).FontSize(10).FontColor("#111827");

                                    table.Cell().BorderBottom(1).BorderColor("#E5E7EB").PaddingVertical(10).Column(c =>
                                    {
                                        c.Item().Text(title).Bold().FontSize(10).FontColor("#111827");
                                        c.Item().PaddingTop(2).Text(note).FontSize(9).FontColor("#6B7280");
                                    });

                                    table.Cell().BorderBottom(1).BorderColor("#E5E7EB").PaddingVertical(10).AlignRight()
                                        .Text(negative ? $"- {amount:N0} VNĐ" : $"{amount:N0} VNĐ")
                                        .FontSize(10)
                                        .Bold()
                                        .FontColor(negative ? "#991B1B" : "#111827");
                                }

                                AddRow("BASIC", "Lương cơ bản", "Tính theo ngày công thực tế trong kỳ lương.", grossBase);
                                AddRow("ALW-LUNCH", "Phụ cấp ăn trưa", "Khoản phụ cấp cố định theo cấu hình hiện hành.", lunchAllowance);
                                AddRow("ALW-FUEL", "Phụ cấp xăng xe", "Khoản hỗ trợ chi phí đi lại trong tháng.", fuelAllowance);
                                AddRow("OT", "Tiền tăng ca", $"{otHours:0.##} giờ OT đã được phê duyệt.", overtimeAmount);
                                AddRow("BONUS", "Thưởng chuyên cần", "Áp dụng nếu đạt điều kiện chuyên cần trong kỳ.", attendanceBonus);
                                AddRow("INS", "Bảo hiểm", "Bao gồm BHXH, BHYT và BHTN theo tỷ lệ cấu hình.", insurance, true);
                                AddRow("PIT", "Thuế TNCN", "Thuế thu nhập cá nhân tạm tính trong kỳ.", pit, true);
                            });

                            // Bottom summary
                            main.Item().Padding(20).Row(row =>
                            {
                                row.RelativeItem().Column(left =>
                                {
                                    left.Item().Text("Employee acknowledgement:").FontSize(10).Bold().FontColor("#111827");
                                    left.Item().PaddingTop(6).Height(70).Border(1).BorderColor("#D1D5DB");
                                    left.Item().PaddingTop(8).Text(
                                        "Phiếu lương này được tạo tự động từ dữ liệu chấm công, tăng ca, phụ cấp và cấu hình lương hiện hành trong hệ thống SecureHRM.")
                                        .FontSize(8)
                                        .FontColor("#6B7280");
                                });

                                row.ConstantItem(250).PaddingLeft(20).Column(right =>
                                {
                                    right.Item().BorderTop(2).BorderColor("#111827").PaddingTop(8).Column(t =>
                                    {
                                        void TotalRow(string name, decimal value)
                                        {
                                            t.Item().Row(r =>
                                            {
                                                r.RelativeItem().Text(name).FontSize(10).FontColor("#374151");
                                                r.ConstantItem(120).AlignRight().Text($"{value:N0} VNĐ").FontSize(10).Bold().FontColor("#111827");
                                            });
                                        }

                                        TotalRow("Total Income", totalIncome);
                                        TotalRow("Insurance Deduction", insurance);
                                        TotalRow("Personal Income Tax", pit);
                                        TotalRow("Total Deductions", totalDeduction);

                                        t.Item().PaddingTop(10).BorderTop(1).BorderColor("#111827").PaddingTop(10).Row(r =>
                                        {
                                            r.RelativeItem().Text("NET PAY").FontSize(11).Bold().FontColor("#1D4ED8");
                                            r.ConstantItem(120).AlignRight().Text($"{net:N0} VNĐ").FontSize(20).Bold().FontColor("#111827");
                                        });
                                    });
                                });
                            });

                            // Footer
                            main.Item().PaddingHorizontal(20).PaddingBottom(20).Text(
                                "This statement is confidential and intended solely for internal payroll reference. Please contact HR or Payroll Administration if you identify any discrepancy in the data shown above.")
                                .FontSize(8)
                                .FontColor("#6B7280");
                        });
                    });
                });
            }).GeneratePdf();

            var fileName = $"Payslip_{username}_{m}_{y}.pdf";

            await LogStatus(user.Id, "EXPORT_PAYSLIP", $"Xuất phiếu lương PDF tháng {m}/{y}");
            return File(pdfBytes, "application/pdf", fileName);
        }

        [Authorize(Roles = "Admin,KeToan")]
        public async Task<IActionResult> Formula()
        {
            var config = await GetFormulaConfigAsync();
            return View(new PayrollFormulaViewModel
            {
                Id = config.Id,
                Name = config.Name,
                StandardWorkDays = config.StandardWorkDays,
                LunchAllowance = config.LunchAllowance,
                FuelAllowance = config.FuelAllowance,
                AttendanceBonus = config.AttendanceBonus,
                OvertimeRate = config.OvertimeRate,
                BhxhRate = config.BhxhRate,
                BhytRate = config.BhytRate,
                BhtnRate = config.BhtnRate,
                PitRate = config.PitRate,
                IsDefault = config.IsDefault
            });
        }

        [HttpPost]
        [Authorize(Roles = "Admin,KeToan")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Formula(PayrollFormulaViewModel model)
        {
            var config = await GetFormulaConfigAsync();
            config.Name = model.Name;
            config.StandardWorkDays = model.StandardWorkDays;
            config.LunchAllowance = model.LunchAllowance;
            config.FuelAllowance = model.FuelAllowance;
            config.AttendanceBonus = model.AttendanceBonus;
            config.OvertimeRate = model.OvertimeRate;
            config.BhxhRate = model.BhxhRate;
            config.BhytRate = model.BhytRate;
            config.BhtnRate = model.BhtnRate;
            config.PitRate = model.PitRate;
            config.IsDefault = model.IsDefault;
            await _db.SaveChangesAsync();
            await LogStatus(0, "UPDATE_PAYROLL_FORMULA", $"Cập nhật cấu hình lương: {config.Name}");
            TempData["Success"] = "Đã cập nhật công thức lương.";
            return RedirectToAction(nameof(Formula));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "KeToan")]
        public async Task<IActionResult> SubmitToBoss(int empId, int? month, int? year)
        {
            if (!HasValidZeroTrustSession())
                return Json(new { success = false, message = "Phiên xác thực nhạy cảm đã hết hạn. Vui lòng xác thực PIN lại." });

            // 1. Xác định tháng/năm cần xử lý. Nếu frontend không truyền lên thì fallback về tháng hiện tại
            int m = month.GetValueOrDefault(DateTime.Now.Month);
            int y = year.GetValueOrDefault(DateTime.Now.Year);

            // 2. CẬP NHẬT TRẠNG THÁI TRONG BẢNG PAYROLLS (Bắt buộc)
            var payroll = await _db.Payrolls
                .FirstOrDefaultAsync(p => p.EmployeeId == empId && p.Month == m && p.Year == y);

            if (payroll == null)
                return Json(new { success = false, message = "Chưa khởi tạo dữ liệu lương tháng này cho nhân viên!" });

            payroll.Status = "Pending"; // Đổi sang Chờ duyệt

            // 3. Ghi Log và Thông báo (Giữ nguyên logic của bạn)
            await LogStatus(empId, "PAYROLL_SUBMIT", "Trình ký lương");

            var user = await _db.Users.FindAsync(empId);
            _db.Notifications.Add(new Notification
            {
                Title = "Yêu cầu duyệt lương",
                Message = $"Kế toán {User.Identity?.Name} vừa trình bảng lương của nhân sự {user?.FullName ?? "vô danh"}. Vui lòng kiểm tra và phê duyệt.",
                AudienceRole = "Admin",
                IsActive = true,
                CreatedAt = DateTime.Now,
                CreatedBy = User.Identity?.Name
            });

            // 4. Lưu tất cả thay đổi
            await _db.SaveChangesAsync();

            return Json(new { success = true, message = "Đã gửi trình phê duyệt và cập nhật trạng thái." });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Admin,KeToan")]
        public async Task<IActionResult> InitializePayroll(int month, int year)
        {
            try
            {
                // 1. Chỉ lấy những nhân viên đang làm việc (IsActive = 1)
                // Dùng .AsNoTracking() để truy vấn nhanh hơn vì ta không sửa đổi bảng Employee
                var employees = await _db.Employees
                    .Where(e => e.IsActive)
                    .AsNoTracking()
                    .ToListAsync();

                if (!employees.Any())
                    return Json(new { success = false, message = "Không tìm thấy nhân viên nào đang hoạt động." });

                // 2. Lấy danh sách ID nhân viên đã có lương tháng này để so sánh một lần (tối ưu hơn chạy AnyAsync trong vòng lặp)
                var existingEmployeeIds = await _db.Payrolls
                    .Where(p => p.Month == month && p.Year == year)
                    .Select(p => p.EmployeeId)
                    .ToListAsync();

                int count = 0;
                foreach (var emp in employees)
                {
                    // 3. Nếu ID nhân viên chưa có trong danh sách đã tồn tại thì mới thêm
                    if (!existingEmployeeIds.Contains(emp.Id))
                    {
                        var newPayroll = new Payroll
                        {
                            EmployeeId = emp.Id,
                            Month = month,
                            Year = year,
                            // Lấy lương từ User (vì Employee không có BaseSalary như bạn check)
                            BasicSalary = emp.User?.BaseSalary ?? 0,
                            Allowance = 0,
                            Bonus = 0,
                            Deduction = 0,
                            NetSalary = 0,
                            Status = "New",
                            CreatedAt = DateTime.Now
                        };
                        _db.Payrolls.Add(newPayroll);
                        count++;
                    }
                }

                if (count > 0)
                {
                    await _db.SaveChangesAsync();
                    return Json(new { success = true, message = $"Thành công! Đã khởi tạo bảng lương cho {count} nhân viên mới." });
                }

                return Json(new { success = true, message = "Tất cả nhân viên đã được khởi tạo bảng lương trước đó." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Lỗi hệ thống: " + (ex.InnerException?.Message ?? ex.Message) });
            }
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApproveSalary(int empId, int? month, int? year)
        {
            // Xác định tháng/năm cần duyệt. Nếu frontend không truyền thì fallback về tháng hiện tại
            int m = month.GetValueOrDefault(DateTime.Now.Month);
            int y = year.GetValueOrDefault(DateTime.Now.Year);

            // Tìm đúng bản ghi trong bảng Payrolls theo EmployeeId + tháng/năm
            var payroll = await _db.Payrolls
                .FirstOrDefaultAsync(p => p.EmployeeId == empId && p.Month == m && p.Year == y);

            if (payroll == null) return Json(new { success = false, message = "Không tìm thấy dữ liệu bảng lương để duyệt!" });

            payroll.Status = "Approved"; // Cập nhật trạng thái thành Đã duyệt

            // Ghi Log trạng thái (Dùng EmployeeId)
            await LogStatus(empId, "PAYROLL_APPROVE", "Phê duyệt bảng lương");

            await _db.SaveChangesAsync();
            return Json(new { success = true, message = "Đã phê duyệt bảng lương thành công!" });
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RejectSalary(int empId, string reason, int month, int year)
        {
            if (string.IsNullOrWhiteSpace(reason))
                return Json(new { success = false, message = "Lý do không được để trống" });

            // 1. Tìm bảng lương theo EmployeeId (Khớp với logic Index mới)
            var payroll = await _context.Payrolls
                .FirstOrDefaultAsync(p => p.EmployeeId == empId && p.Month == month && p.Year == year);

            if (payroll == null)
                return Json(new { success = false, message = "Lỗi: Không tìm thấy dòng lương của nhân viên này trong DB." });

            // 2. Cập nhật trạng thái
            payroll.Status = "Rejected";
            payroll.Note = reason;

            // 3. Ghi Log trạng thái (Để Audit và hiển thị nếu cần)
            await LogStatus(empId, "PAYROLL_REJECT", "Từ chối: " + reason);

            // 4. Lấy thông tin Employee kèm User để gửi Email chính xác
            var employee = await _context.Employees
                .Include(e => e.User)
                .FirstOrDefaultAsync(e => e.Id == empId);

            // 5. Lưu thay đổi
            await _context.SaveChangesAsync();

            // 6. Gửi Email thông báo cho Kế toán

            if (employee != null && _emailService != null)
            {
                try
                {
                    string employeeName = employee.FullName ?? (employee.User?.FullName ?? "Nhân viên");
                    string subject = "Thông báo: Bảng lương bị từ chối";
                    string body = $@"<h3>Bảng lương tháng {month}/{year} của {employeeName} bị từ chối</h3>
                         <p>Lý do: {reason}</p>";

                    // Gửi email
                    await _emailService.SendEmailAsync("ketoan@securehrm.local", subject, body);
                }
                catch (Exception ex)
                {
                    // Ghi lại lỗi vào Console để bạn biết tại sao không gửi được
                    Console.WriteLine("LỖI GỬI EMAIL: " + ex.Message);
                    // Bạn có thể trả về thông báo để biết là lương đã từ chối nhưng mail lỗi
                    return Json(new { success = true, message = "Đã từ chối lương nhưng không gửi được Email: " + ex.Message });
                }
            }

            return Json(new { success = true, message = "Đã từ chối và gửi email thành công!" });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "KeToan")]
        public async Task<IActionResult> SendPayslip(int empId, int month, int year)
        {
            if (!HasValidZeroTrustSession()) return Json(new { success = false, message = "Phiên xác thực nhạy cảm đã hết hạn. Vui lòng xác thực PIN lại." });

            var user = await _db.Users.Include(u => u.Department).Include(u => u.Role).Include(u => u.EmployeeProfile).FirstOrDefaultAsync(u => u.Id == empId);
            if (user == null || string.IsNullOrWhiteSpace(user.Email)) return Json(new { success = false, message = "Nhân viên chưa có email hợp lệ." });

            var config = await GetFormulaConfigAsync();
            int workDays = await _db.Attendances.CountAsync(a => a.UserId == empId && a.Date.Month == month && a.Date.Year == year);
            var employeeId = user.EmployeeProfile?.Id ?? await _db.Employees.Where(e => e.UserId == user.Id).Select(e => e.Id).FirstOrDefaultAsync();
            decimal otHours = await _db.AttendanceRequests.Where(x => x.Status == "Approved" && x.RequestType == "Overtime" && x.EmployeeId == employeeId && x.RequestDate.Month == month && x.RequestDate.Year == year).SumAsync(x => (decimal?)x.Hours) ?? 0m;
            decimal hourlyRate = config.StandardWorkDays == 0 ? 0 : user.BaseSalary / config.StandardWorkDays / 8m;
            decimal grossBase = config.StandardWorkDays == 0 ? 0 : (user.BaseSalary / config.StandardWorkDays) * workDays;
            decimal overtimeAmount = otHours * hourlyRate * config.OvertimeRate;
            decimal totalIncome = grossBase + config.LunchAllowance + config.FuelAllowance + overtimeAmount + (workDays >= config.StandardWorkDays ? config.AttendanceBonus : 0);
            decimal insurance = user.BaseSalary * (config.BhxhRate + config.BhytRate + config.BhtnRate);
            decimal pit = Math.Max(0, (totalIncome - insurance) * config.PitRate);
            decimal net = totalIncome - insurance - pit;

            string passwordHint = "4 số cuối CCCD";
            string body = $@"<div style='font-family:Arial,sans-serif'>
                <h2>Phiếu lương tháng {month}/{year}</h2>
                <p>Nhân viên: <b>{System.Net.WebUtility.HtmlEncode(user.FullName ?? user.Username)}</b></p>
                <p>Bộ phận: {System.Net.WebUtility.HtmlEncode(user.Department?.Name ?? "---")}</p>
                <p>Ngày công: {workDays} | OT: {otHours} giờ</p>
                <p>Tổng thu nhập: <b>{totalIncome:N0} VNĐ</b></p>
                <p>Bảo hiểm: {insurance:N0} VNĐ | PIT: {pit:N0} VNĐ</p>
                <p>Thực lĩnh: <b style='color:#d32f2f'>{net:N0} VNĐ</b></p>
                <hr />
                <p>Lưu ý: trong bản nâng cấp này hệ thống đã chuẩn bị luồng gửi phiếu lương bảo mật qua email. Mật khẩu mở file nên cấu hình theo {passwordHint} của nhân viên khi tích hợp thư viện PDF ở môi trường build đầy đủ.</p>
                </div>";

            await _emailService.SendEmailAsync(user.Email, $"[SecureHRM] Phiếu lương tháng {month}/{year}", body);
            await LogStatus(empId, "SEND_EMAIL", $"Gửi phiếu lương cho {user.Email}");
            return Json(new { success = true, message = "Đã gửi phiếu lương qua email." });
        }

        [Authorize(Roles = "Admin,KeToan")]
        public async Task<IActionResult> ExportReport(int? month, int? year)
        {
            if (!HasValidZeroTrustSession())
            {
                return RedirectToAction("VerifyPin", "Security", new { returnUrl = "/Payroll/ExportReport" });
            }

            int m = month ?? DateTime.Now.Month;
            int y = year ?? DateTime.Now.Year;
            var config = await GetFormulaConfigAsync();
            var users = await _db.Users.AsNoTracking().Include(u => u.Department).ToListAsync();
            var attendances = await _db.Attendances.Where(a => a.Date.Month == m && a.Date.Year == y).ToListAsync();
            var sb = new StringBuilder();
            sb.AppendLine("Mã NV,Họ Tên,Phòng Ban,Lương Cơ Bản,Ngày Công,Thực Lĩnh");
            foreach (var u in users)
            {
                int workDays = attendances.Count(a => a.UserId == u.Id);
                decimal finalSalary = config.StandardWorkDays == 0 ? 0 : (u.BaseSalary / config.StandardWorkDays) * workDays;
                sb.AppendLine($"{u.Username},{u.FullName},{u.Department?.Name},{u.BaseSalary},{workDays},{Math.Round(finalSalary, 0)}");
            }

            byte[] buffer = Encoding.UTF8.GetBytes(sb.ToString());
            byte[] bom = Encoding.UTF8.GetPreamble();
            var result = new byte[bom.Length + buffer.Length];
            Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
            Buffer.BlockCopy(buffer, 0, result, bom.Length, buffer.Length);

            var reportsRoot = GetPrivateReportsFolder();
            Directory.CreateDirectory(reportsRoot);
            var fileName = $"BangLuong_{m}_{y}_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            var fullPath = Path.Combine(reportsRoot, fileName);
            await System.IO.File.WriteAllBytesAsync(fullPath, result);

            _db.ReportHistories.Add(new ReportHistory
            {
                ExportedAt = DateTime.Now,
                ExportedBy = User.Identity?.Name ?? "System",
                FilePath = fileName,
                ReportType = "Payroll CSV",
                FileName = fileName
            });

            _db.Notifications.Add(new Notification
            {
                Title = "Có report mới được xuất",
                Message = $"{User.Identity?.Name ?? "System"} vừa xuất báo cáo lương tháng {m}/{y}.",
                AudienceRole = "Admin",
                CreatedAt = DateTime.Now,
                CreatedBy = User.Identity?.Name ?? "System",
                IsActive = true
            });

            await _db.SaveChangesAsync();
            await LogStatus(0, "EXPORT_PAYROLL", $"Xuất CSV tháng {m}/{y}; file={fileName}");
            return File(result, "text/csv", fileName);
        }

        [HttpGet]
        [Authorize(Roles = "Admin,KeToan")]
        public IActionResult Import()
        {
            if (!HasValidZeroTrustSession())
            {
                return RedirectToAction("VerifyPin", "Security", new { returnUrl = "/Payroll/Import" });
            }
            return View();
        }

        [HttpPost]
        [Authorize(Roles = "Admin,KeToan")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Import(IFormFile file)
        {
            if (!HasValidZeroTrustSession()) return RedirectToAction("VerifyPin", "Security", new { returnUrl = "/Payroll/Import" });
            if (file == null || file.Length == 0)
            {
                ViewBag.Error = "Vui lòng chọn file!";
                return View();
            }

            if (file.Length > 5 * 1024 * 1024)
            {
                ViewBag.Error = "File Excel không được vượt quá 5MB.";
                return View();
            }

            var extension = Path.GetExtension(file.FileName);
            if (!new[] { ".xlsx", ".xls" }.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                ViewBag.Error = "Chỉ chấp nhận file Excel .xlsx hoặc .xls.";
                return View();
            }

            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                using var stream = file.OpenReadStream();
                using var reader = ExcelReaderFactory.CreateReader(stream);
                int imported = 0;
                while (reader.Read())
                {
                    if (reader.Depth == 0) continue;
                    var username = reader.GetValue(0)?.ToString()?.Trim();
                    var salaryText = reader.GetValue(1)?.ToString();

                    if (string.IsNullOrWhiteSpace(username) || !decimal.TryParse(salaryText, out var salary) || salary < 0)
                    {
                        continue;
                    }

                    var user = await _db.Users.FirstOrDefaultAsync(x => x.Username == username);
                    if (user == null) continue;
                    user.BaseSalary = salary;
                    imported++;
                }

                await _db.SaveChangesAsync();
                await LogStatus(0, "IMPORT_PAYROLL", $"Import {imported} dòng lương từ Excel");
                TempData["Success"] = $"Đã import {imported} bản ghi lương.";
                return RedirectToAction(nameof(Index));
            }
            catch
            {
                ViewBag.Error = "Không thể đọc file Excel. Vui lòng kiểm tra định dạng và nội dung tệp.";
                return View();
            }
        }

        [Authorize(Roles = "Admin,KeToan")]
        public async Task<IActionResult> AuditTrail()
        {
            if (!HasValidZeroTrustSession())
            {
                return RedirectToAction("VerifyPin", "Security", new { returnUrl = "/Payroll/AuditTrail" });
            }

            var logs = await _db.AuditLogs.AsNoTracking()
                .Where(x => x.Action.Contains("PAYROLL") || x.Action.Contains("SEND_EMAIL") || x.Action.Contains("VIEW_SECURE_DOCUMENT"))
                .OrderByDescending(x => x.Timestamp)
                .ToListAsync();
            return View(logs);
        }

        private string GetPrivateReportsFolder()
        {
            return Path.Combine(_environment.ContentRootPath, "App_Data", "PrivateReports");
        }

        private bool HasValidZeroTrustSession()
        {
            var verified = HttpContext.Session.GetString("ZeroTrust_Session");
            var expiresAt = HttpContext.Session.GetString("ZeroTrust_Session_ExpiresAtUtc");
            return verified == "Verified" && DateTime.TryParse(expiresAt, out var expiryUtc) && expiryUtc > DateTime.UtcNow;
        }

        private async Task<SalaryFormulaConfig> GetFormulaConfigAsync()
        {
            var config = await _db.SalaryFormulaConfigs.OrderByDescending(x => x.IsDefault).ThenByDescending(x => x.EffectiveFrom).FirstOrDefaultAsync();
            if (config != null) return config;
            config = new SalaryFormulaConfig();
            _db.SalaryFormulaConfigs.Add(config);
            await _db.SaveChangesAsync();
            return config;
        }

        private async Task LogStatus(int empId, string action, string description)
        {
            // Lấy tên đăng nhập của người đang thực hiện thao tác (Admin hoặc Kế toán)
            string performer = User.Identity?.Name ?? "System";

            _db.AuditLogs.Add(new AuditLog
            {
                UserName = performer,
                Action = action,
                // SỬA ĐỔI: Dùng dấu phẩy sau empId để khớp với logic tìm kiếm (Contains) trong Index
                Details = $"empId={empId}, {description}",
                IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                Timestamp = DateTime.Now
            });

            // Lưu thay đổi vào database
            await _db.SaveChangesAsync();
        }

        [Authorize(Roles = "Admin,KeToan,HR,NhanVien")]
        public IActionResult Payslip(int? month, int? year)
        {
            if (User.IsInRole("NhanVien"))
            {
                return RedirectToAction("MyPayslip", new { month, year });
            }

            if (User.IsInRole("Admin") || User.IsInRole("KeToan") || User.IsInRole("HR"))
            {
                return RedirectToAction("Index", new { month, year });
            }

            return RedirectToAction("AccessDenied", "Home");
        }
    }

    public class PayrollViewModel
    {
        public int EmpId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public decimal BaseSalary { get; set; }
        public int WorkDays { get; set; }
        public decimal FinalSalary { get; set; }
        public string Status { get; set; } = "New";
        public string? Note { get; set; }
    }
}
  
