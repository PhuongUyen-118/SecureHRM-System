using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecureHRM.Data;
using SecureHRM.Models;
using SecureHRM.Services;

namespace SecureHRM.Controllers
{
    [Authorize]
    public class HumanResourcesController : Controller
    {
        private readonly AppDbContext _db;
        private readonly EmailService _emailService;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;

        public HumanResourcesController(AppDbContext db, IConfiguration configuration, IWebHostEnvironment environment, EmailService emailService)
        {
            _db = db;
            _configuration = configuration;
            _environment = environment;
            _emailService = emailService;
        }

        [Authorize(Roles = "Admin,HR,KeToan")]
        public IActionResult EmployeeList()
        {
            var list = _db.Users
                .Include(u => u.Department)
                .Include(u => u.Role)
                .Include(u => u.EmployeeProfile)
                .OrderByDescending(u => u.Id)
                .ToList();

            return View(list);
        }

        [Authorize(Roles = "Admin,HR")]
        public IActionResult Create()
        {
            PopulateSelections();
            return View(new UserUpsertViewModel());
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(UserUpsertViewModel model)
        {
            if (!ModelState.IsValid)
            {
                PopulateSelections();
                return View(model);
            }

            if (await _db.Users.AnyAsync(u => u.Username == model.Username.Trim()))
            {
                ModelState.AddModelError(nameof(model.Username), $"Tài khoản '{model.Username}' đã tồn tại.");
                PopulateSelections();
                return View(model);
            }

            var tempPassword = PasswordSecurity.GenerateTemporaryPassword();
            var user = new User
            {
                Username = model.Username.Trim(),
                FullName = model.FullName.Trim(),
                Phone = model.Phone?.Trim(),
                Email = model.Email?.Trim(),
                DepartmentId = model.DepartmentId,
                RoleId = model.RoleId!.Value,
                Password = string.Empty,
                PasswordHash = PasswordSecurity.HashPassword(tempPassword),
                EncryptedSalary = SecurityGate.Encrypt((model.RawSalary ?? 0).ToString())

            };

            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            var employee = new Employee
            {
                FullName = user.FullName,
                Email = user.Email,
                Phone = user.Phone,

                DepartmentId = user.DepartmentId.Value,

                HireDate = DateTime.Now,
                IsActive = true,

                UserId = user.Id 
            };


            _db.Employees.Add(employee);
            await _db.SaveChangesAsync();
            await EnsureEmployeeProfileAsync(user);


            await AddAuditLog("CREATE_USER", $"Thêm nhân sự mới: {user.Username} - {user.FullName}");
            TempData["Success"] = $"Đã tạo tài khoản {user.Username}. Quản trị viên cần chuyển mật khẩu tạm cho nhân sự qua kênh an toàn.";
            return RedirectToAction(nameof(EmployeeList));
        }



        [Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> Edit(int id)
        {
            var user = await _db.Users.FindAsync(id);
            if (user == null) return NotFound();

            PopulateSelections();
            return View(new UserUpsertViewModel
            {
                Id = user.Id,
                Username = user.Username,
                FullName = user.FullName ?? string.Empty,
                Phone = user.Phone,
                Email = user.Email,
                RoleId = user.RoleId,
                DepartmentId = user.DepartmentId,
                RawSalary = user.BaseSalary
            });
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(UserUpsertViewModel model)
        {
            if (!ModelState.IsValid)
            {
                PopulateSelections();
                return View(model);
            }

            var existing = await _db.Users.FindAsync(model.Id);
            if (existing == null) return NotFound();

            existing.FullName = model.FullName.Trim();
            existing.Phone = model.Phone?.Trim();
            existing.Email = model.Email?.Trim();
            existing.RoleId = model.RoleId!.Value;
            existing.DepartmentId = model.DepartmentId;
            if (model.RawSalary.HasValue) existing.EncryptedSalary = SecurityGate.Encrypt(model.RawSalary.Value.ToString());

            await EnsureEmployeeProfileAsync(existing);
            await _db.SaveChangesAsync();
            await AddAuditLog("UPDATE_USER", $"Cập nhật hồ sơ nhân sự: {existing.Username} - {existing.FullName}");
            TempData["Success"] = "Cập nhật hồ sơ thành công.";
            return RedirectToAction(nameof(EmployeeList));
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var user = await _db.Users.FindAsync(id);
            if (user != null)
            {
                user.EmployeeProfile ??= await _db.Employees.FirstOrDefaultAsync(e => e.UserId == user.Id);
                if (user.EmployeeProfile != null)
                {
                    user.EmployeeProfile.IsActive = false;
                }
                user.LockoutEndUtc = DateTime.UtcNow.AddYears(10);
                await _db.SaveChangesAsync();
                await AddAuditLog("DEACTIVATE_USER", $"Vô hiệu hóa nhân sự: {user.Username} - {user.FullName}");
            }

            TempData["Success"] = "Đã vô hiệu hóa nhân viên.";
            return RedirectToAction(nameof(EmployeeList));
        }

        public IActionResult Attendance()
        {
            var username = User.Identity?.Name ?? string.Empty;
            var user = _db.Users.FirstOrDefault(u => u.Username == username);
            if (user == null) return View(new List<Attendance>());

            var list = _db.Attendances
                .Where(a => a.UserId == user.Id && a.Date.Month == DateTime.Now.Month && a.Date.Year == DateTime.Now.Year)
                .OrderByDescending(a => a.Date)
                .ToList();

            ViewBag.TotalPresent = list.Count;
            ViewBag.TotalLate = list.Count(x => x.Status == "Đi muộn");
            ViewBag.TotalCompleted = list.Count(x => x.CheckOut != null);
            return View(list);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CheckIn()
        {
            var username = User.Identity?.Name ?? string.Empty;
            var user = _db.Users.FirstOrDefault(u => u.Username == username);
            if (user == null) return RedirectToAction("Logout", "Home");

            if (!IsAllowedOfficeIp())
            {
                TempData["Error"] = "Chức năng check-in chỉ được phép tại IP văn phòng đã cấu hình.";
                return RedirectToAction(nameof(Attendance));
            }

            var today = DateTime.Today;
            var existing = _db.Attendances.FirstOrDefault(a => a.UserId == user.Id && a.Date.Date == today);
            if (existing == null)
            {
                var checkInTime = DateTime.Now;
                _db.Attendances.Add(new Attendance
                {
                    UserId = user.Id,
                    Date = checkInTime,
                    CheckIn = checkInTime.TimeOfDay,
                    Status = checkInTime.TimeOfDay > new TimeSpan(8, 5, 0) ? "Đi muộn" : "Đang làm"
                });
                await _db.SaveChangesAsync();
                await AddAuditLog("CHECKIN", $"{user.Username} check-in lúc {DateTime.Now:HH:mm}");
                TempData["Success"] = "Check-in thành công.";
            }
            else
            {
                TempData["Error"] = "Bạn đã check-in hôm nay.";
            }

            return RedirectToAction(nameof(Attendance));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CheckOut()
        {
            var username = User.Identity?.Name ?? string.Empty;
            var user = _db.Users.FirstOrDefault(u => u.Username == username);
            if (user == null) return RedirectToAction("Logout", "Home");

            var today = DateTime.Today;
            var existing = _db.Attendances.FirstOrDefault(a => a.UserId == user.Id && a.Date.Date == today);
            if (existing != null && existing.CheckOut == null)
            {
                existing.CheckOut = DateTime.Now.TimeOfDay;
                existing.Status = existing.Status == "Đi muộn" ? "Đi muộn" : "Hoàn thành";
                await _db.SaveChangesAsync();
                await AddAuditLog("CHECKOUT", $"{user.Username} check-out lúc {DateTime.Now:HH:mm}");
                TempData["Success"] = "Check-out thành công.";
            }
            else
            {
                TempData["Error"] = "Không tìm thấy bản ghi check-in phù hợp.";
            }

            return RedirectToAction(nameof(Attendance));
        }

        public async Task<IActionResult> LeaveRequests()
        {
            var currentUser = await GetCurrentUserAsync();
            if (currentUser == null) return RedirectToAction("Logout", "Home");

            await EnsureEmployeeProfileAsync(currentUser);
            bool canApprove = User.IsInRole("Admin") || User.IsInRole("KeToan") || User.IsInRole("HR");
            var employeeProfile = await _db.Employees.AsNoTracking().FirstAsync(e => e.UserId == currentUser.Id);

            var query = _db.LeaveRequests
                .AsNoTracking()
                .Include(l => l.Employee).ThenInclude(e => e.Department)
                .AsQueryable();

            if (!canApprove) query = query.Where(l => l.EmployeeId == employeeProfile.Id);

            var items = await query.OrderByDescending(l => l.CreatedAt)
                .Select(l => new LeaveRequestListItemViewModel
                {
                    Id = l.Id,
                    EmployeeName = l.Employee.FullName,
                    DepartmentName = l.Employee.Department.Name,
                    FromDate = l.FromDate,
                    ToDate = l.ToDate,
                    LeaveType = l.LeaveType,
                    Reason = l.Reason,
                    Status = l.Status,
                    CreatedAt = l.CreatedAt
                }).ToListAsync();

            return View(new LeaveRequestPageViewModel
            {
                CanApprove = canApprove,
                Items = items,
                Form = new LeaveRequestCreateViewModel { FromDate = DateTime.Today, ToDate = DateTime.Today, LeaveType = "Annual" }
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> LeaveRequests(LeaveRequestPageViewModel page)
        {
            var model = page.Form;
            var currentUser = await GetCurrentUserAsync();
            if (currentUser == null) return RedirectToAction("Logout", "Home");

            await EnsureEmployeeProfileAsync(currentUser);
            var employeeProfile = await _db.Employees.FirstAsync(e => e.UserId == currentUser.Id);
            if (model.ToDate.Date < model.FromDate.Date)
            {
                ModelState.AddModelError("Form.ToDate", "Ngày kết thúc phải lớn hơn hoặc bằng ngày bắt đầu.");
            }

            if (!ModelState.IsValid) return await RebuildLeaveRequestView(currentUser, model);

            _db.LeaveRequests.Add(new LeaveRequest
            {
                EmployeeId = employeeProfile.Id,
                FromDate = model.FromDate.Date,
                ToDate = model.ToDate.Date,
                LeaveType = model.LeaveType,
                Reason = model.Reason?.Trim(),
                Status = "Pending",
                CreatedAt = DateTime.Now
            });

            await _db.SaveChangesAsync();
            await AddAuditLog("CREATE_LEAVE", $"{currentUser.Username} tạo đơn nghỉ {model.LeaveType} từ {model.FromDate:dd/MM/yyyy} đến {model.ToDate:dd/MM/yyyy}");
            TempData["Success"] = "Đã gửi đơn nghỉ phép thành công.";
            return RedirectToAction(nameof(LeaveRequests));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR,KeToan")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApproveLeave(int id)
        {
            // Tìm đơn nghỉ phép kèm thông tin nhân viên để lấy Email
            var leave = await _db.LeaveRequests.Include(l => l.Employee).FirstOrDefaultAsync(l => l.Id == id);

            if (leave == null)
            {
                TempData["Error"] = "Không tìm thấy đơn nghỉ phép.";
                return RedirectToAction(nameof(LeaveRequests));
            }

            leave.Status = "Approved";
            // Xóa lý do cũ nếu có (trong trường hợp trước đó từng bị từ chối)
            leave.Note = null;

            await _db.SaveChangesAsync();
            await AddAuditLog("APPROVE_LEAVE", $"Phê duyệt đơn #{leave.Id} của {leave.Employee.FullName}");

            // Gửi email thông báo (Dùng EmailService từ DI)
            string subject = "[SecureHRM] Thông báo phê duyệt nghỉ phép";
            string body = $"Chào {leave.Employee.FullName}, đơn nghỉ phép của bạn từ ngày {leave.StartDate:dd/MM/yyyy} đã được PHÊ DUYỆT.";
            await _emailService.SendEmailAsync(leave.Employee.Email, subject, body);

            TempData["Success"] = "Đã phê duyệt và gửi thông báo.";
            return RedirectToAction(nameof(LeaveRequests));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR,KeToan")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RejectLeave(int id, string reason) // Thêm tham số reason
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                TempData["Error"] = "Vui lòng nhập lý do từ chối.";
                return RedirectToAction(nameof(LeaveRequests));
            }

            var leave = await _db.LeaveRequests.Include(l => l.Employee).FirstOrDefaultAsync(l => l.Id == id);

            if (leave == null)
            {
                TempData["Error"] = "Không tìm thấy đơn nghỉ phép.";
                return RedirectToAction(nameof(LeaveRequests));
            }

            leave.Status = "Rejected";
            leave.Note = reason; 

            await _db.SaveChangesAsync();
            await AddAuditLog("REJECT_LEAVE", $"Từ chối đơn #{leave.Id} của {leave.Employee.FullName}. Lý do: {reason}");

            // Gửi email thông báo từ chối kèm lý do
            string subject = "[SecureHRM] Thông báo từ chối nghỉ phép";
            string body = $@"
                <p>Chào {leave.Employee.FullName},</p>
                <p>Đơn nghỉ phép của bạn đã bị <strong>TỪ CHỐI</strong>.</p>
                <p><strong>Lý do:</strong> {reason}</p>";

            await _emailService.SendEmailAsync(leave.Employee.Email, subject, body);

            TempData["Success"] = "Đã từ chối đơn nghỉ phép và gửi thông báo.";
            return RedirectToAction(nameof(LeaveRequests));
        }

        public async Task<IActionResult> AttendanceRequests()
        {
            var currentUser = await GetCurrentUserAsync();
            if (currentUser == null) return RedirectToAction("Logout", "Home");

            await EnsureEmployeeProfileAsync(currentUser);
            bool canApprove = User.IsInRole("Admin") || User.IsInRole("HR") || User.IsInRole("KeToan");
            var employeeProfile = await _db.Employees.AsNoTracking().FirstAsync(e => e.UserId == currentUser.Id);

            var query = _db.AttendanceRequests
                .AsNoTracking()
                .Include(x => x.Employee).ThenInclude(e => e.Department)
                .AsQueryable();
            if (!canApprove) query = query.Where(x => x.EmployeeId == employeeProfile.Id);

            var items = await query.OrderByDescending(x => x.CreatedAt)
                .Select(x => new AttendanceRequestItemViewModel
                {
                    Id = x.Id,
                    EmployeeName = x.Employee.FullName,
                    DepartmentName = x.Employee.Department.Name,
                    RequestType = x.RequestType,
                    RequestDate = x.RequestDate,
                    Hours = x.Hours,
                    IsPaid = x.IsPaid,
                    Reason = x.Reason,
                    Status = x.Status,
                    CreatedAt = x.CreatedAt
                }).ToListAsync();

            return View(new AttendanceRequestPageViewModel
            {
                CanApprove = canApprove,
                Items = items,
                Form = new AttendanceRequestCreateViewModel { RequestDate = DateTime.Today, RequestType = "Overtime" }
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AttendanceRequests(AttendanceRequestPageViewModel page)
        {
           
            var currentUser = await GetCurrentUserAsync();
            if (currentUser == null) return RedirectToAction("Logout", "Home");

            await EnsureEmployeeProfileAsync(currentUser);
            var employeeProfile = await _db.Employees.FirstAsync(e => e.UserId == currentUser.Id);
            if (!ModelState.IsValid)
            {
                TempData["Error"] = "Thông tin đơn OT/đi muộn chưa hợp lệ.";
                return RedirectToAction(nameof(AttendanceRequests));
            }

            _db.AttendanceRequests.Add(new AttendanceRequest
            {
                EmployeeId = employeeProfile.Id,
                RequestType = page.Form.RequestType,
                RequestDate = page.Form.RequestDate.Date,
                Hours = page.Form.Hours,
                IsPaid = page.Form.IsPaid,
                Reason = page.Form.Reason?.Trim(),
                Status = "Pending",
                CreatedAt = DateTime.Now
            });
            await _db.SaveChangesAsync();
            await AddAuditLog("CREATE_ATTENDANCE_REQUEST", $"{currentUser.Username} tạo đơn {page.Form.RequestType} ngày {page.Form.RequestDate:dd/MM/yyyy}");
            TempData["Success"] = "Đã gửi đơn thành công.";
            return RedirectToAction(nameof(MyOvertime));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR,KeToan")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApproveAttendanceRequest(int id)
        {
            var request = await _db.AttendanceRequests.Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == id);
            if (request == null)
            {
                TempData["Error"] = "Không tìm thấy đơn.";
                return RedirectToAction(nameof(AttendanceRequests));
            }

            request.Status = "Approved";
            await _db.SaveChangesAsync();
            await AddAuditLog("APPROVE_ATTENDANCE_REQUEST", $"Phê duyệt đơn {request.RequestType} #{request.Id} của {request.Employee.FullName}");
            TempData["Success"] = "Đã phê duyệt đơn.";
            return RedirectToAction(nameof(Overtime));
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR,KeToan")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RejectAttendanceRequest(int id, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                TempData["Error"] = "Vui lòng nhập lý do từ chối.";
                return RedirectToAction(nameof(Overtime));
            }

            // Tìm đơn kèm thông tin nhân viên để lấy Email
            var request = await _db.AttendanceRequests
                .Include(x => x.Employee)
                .FirstOrDefaultAsync(x => x.Id == id);

            if (request == null)
            {
                TempData["Error"] = "Không tìm thấy đơn.";
                return RedirectToAction(nameof(Overtime));
            }

            request.Status = "Rejected";
            request.Reason = $"[TỪ CHỐI] {reason} (Ghi chú cũ: {request.Reason})"; // Lưu lý do vào database

            await _db.SaveChangesAsync();
            await AddAuditLog("REJECT_ATTENDANCE_REQUEST", $"Từ chối đơn OT #{request.Id} của {request.Employee.FullName}. Lý do: {reason}");

            
            string subject = "[SecureHRM] Thông báo từ chối yêu cầu tăng ca";
            string body = $@"
            <p>Chào <b>{request.Employee.FullName}</b>,</p>
            <p>Yêu cầu tăng ca ngày <b>{request.RequestDate:dd/MM/yyyy}</b> của bạn đã bị <b>TỪ CHỐI</b>.</p>
            <p><b>Lý do từ chối:</b> {reason}</p>
            <p>Trân trọng!</p>";

            await _emailService.SendEmailAsync(request.Employee.Email, subject, body);

            TempData["Success"] = "Đã từ chối đơn và gửi email thông báo cho nhân viên.";
            return RedirectToAction(nameof(Overtime));
        }

        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Departments()
        {
            var list = await _db.Departments.AsNoTracking().Include(d => d.Users).OrderBy(d => d.Name).ToListAsync();
            ViewBag.DepartmentForm = new DepartmentManageViewModel();
            return View(list);
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveDepartment(DepartmentManageViewModel model)
        {
            if (!ModelState.IsValid)
            {
                var list = await _db.Departments.AsNoTracking().Include(d => d.Users).OrderBy(d => d.Name).ToListAsync();
                ViewBag.DepartmentForm = model;
                return View("Departments", list);
            }

            string normalized = model.Name.Trim();
            bool exists = await _db.Departments.AnyAsync(d => d.Name == normalized && d.Id != model.Id);
            if (exists)
            {
                TempData["Error"] = "Tên phòng ban đã tồn tại.";
                return RedirectToAction(nameof(Departments));
            }

            if (model.Id == 0)
            {
                _db.Departments.Add(new Department { Name = normalized });
                TempData["Success"] = "Đã thêm phòng ban mới.";
                await AddAuditLog("CREATE_DEPARTMENT", $"Tạo phòng ban: {normalized}");
            }
            else
            {
                var department = await _db.Departments.FindAsync(model.Id);
                if (department == null)
                {
                    TempData["Error"] = "Không tìm thấy phòng ban.";
                    return RedirectToAction(nameof(Departments));
                }
                department.Name = normalized;
                TempData["Success"] = "Đã cập nhật phòng ban.";
                await AddAuditLog("UPDATE_DEPARTMENT", $"Cập nhật phòng ban #{department.Id}: {normalized}");
            }

            await _db.SaveChangesAsync();
            return RedirectToAction(nameof(Departments));
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteDepartment(int id)
        {
            var department = await _db.Departments.Include(d => d.Users).FirstOrDefaultAsync(d => d.Id == id);
            if (department == null)
            {
                TempData["Error"] = "Không tìm thấy phòng ban.";
                return RedirectToAction(nameof(Departments));
            }

            if (department.Users.Any())
            {
                TempData["Error"] = "Không thể xóa phòng ban đang có nhân sự.";
                return RedirectToAction(nameof(Departments));
            }

            _db.Departments.Remove(department);
            await _db.SaveChangesAsync();
            await AddAuditLog("DELETE_DEPARTMENT", $"Xóa phòng ban: {department.Name}");
            TempData["Success"] = "Đã xóa phòng ban.";
            return RedirectToAction(nameof(Departments));
        }

        [Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> Positions()
        {
            ViewBag.PositionForm = new PositionManageViewModel();
            ViewBag.Departments = await _db.Departments.AsNoTracking().OrderBy(x => x.Name).ToListAsync();
            var list = await _db.Positions.AsNoTracking().Include(x => x.Department).OrderBy(x => x.Name).ToListAsync();
            return View(list);
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SavePosition(PositionManageViewModel model)
        {
            if (model.Id == 0)
            {
                _db.Positions.Add(new Position { Name = model.Name.Trim(), Description = model.Description?.Trim(), DepartmentId = model.DepartmentId });
                await AddAuditLog("CREATE_POSITION", $"Tạo chức vụ: {model.Name}");
            }
            else
            {
                var position = await _db.Positions.FindAsync(model.Id);
                if (position == null)
                {
                    TempData["Error"] = "Không tìm thấy chức vụ.";
                    return RedirectToAction(nameof(Positions));
                }
                position.Name = model.Name.Trim();
                position.Description = model.Description?.Trim();
                position.DepartmentId = model.DepartmentId;
                await AddAuditLog("UPDATE_POSITION", $"Cập nhật chức vụ: {position.Name}");
            }

            await _db.SaveChangesAsync();
            TempData["Success"] = "Đã lưu chức vụ.";
            return RedirectToAction(nameof(Positions));
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeletePosition(int id)
        {
            var position = await _db.Positions.Include(x => x.Employees).FirstOrDefaultAsync(x => x.Id == id);
            if (position == null)
            {
                TempData["Error"] = "Không tìm thấy chức vụ.";
                return RedirectToAction(nameof(Positions));
            }
            if (position.Employees.Any())
            {
                TempData["Error"] = "Không thể xóa chức vụ đang gắn với nhân viên.";
                return RedirectToAction(nameof(Positions));
            }
            _db.Positions.Remove(position);
            await _db.SaveChangesAsync();
            await AddAuditLog("DELETE_POSITION", $"Xóa chức vụ: {position.Name}");
            TempData["Success"] = "Đã xóa chức vụ.";
            return RedirectToAction(nameof(Positions));
        }

        [Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> EmployeeProfile(int id)
        {
            var user = await _db.Users.Include(u => u.EmployeeProfile).FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return NotFound();

            await EnsureEmployeeProfileAsync(user);
            var employee = await _db.Employees.FirstAsync(e => e.UserId == user.Id);
            PopulateEmployeeProfileSelections(employee.Id);

            return View(new EmployeeProfileManageViewModel
            {
                UserId = user.Id,
                EmployeeId = employee.Id,
                EmployeeCode = employee.EmployeeCode,
                FullName = employee.FullName,
                DepartmentId = employee.DepartmentId,
                PositionId = employee.PositionId,
                ManagerId = employee.ManagerId,
                ContractType = employee.ContractType,
                ContractStartDate = employee.ContractStartDate,
                ContractEndDate = employee.ContractEndDate,
                Qualification = employee.Qualification,
                WorkHistory = employee.WorkHistory,
                NationalId = employee.NationalId,
                AvatarPath = user.AvatarPath
            });
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveEmployeeProfile(EmployeeProfileManageViewModel model)
        {
            var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == model.EmployeeId && e.UserId == model.UserId);
            if (employee == null)
            {
                TempData["Error"] = "Không tìm thấy hồ sơ nhân viên.";
                return RedirectToAction(nameof(EmployeeList));
            }

            employee.EmployeeCode = string.IsNullOrWhiteSpace(model.EmployeeCode) ? employee.EmployeeCode : model.EmployeeCode.Trim();
            employee.FullName = model.FullName.Trim();
            employee.DepartmentId = model.DepartmentId;
            employee.PositionId = model.PositionId;
            employee.ManagerId = model.ManagerId;
            employee.ContractType = model.ContractType?.Trim();
            employee.ContractStartDate = model.ContractStartDate;
            employee.ContractEndDate = model.ContractEndDate;
            employee.Qualification = model.Qualification?.Trim();
            employee.WorkHistory = model.WorkHistory?.Trim();
            employee.NationalId = model.NationalId?.Trim();

            var user = await _db.Users.FindAsync(model.UserId);
            if (user != null)
            {
                user.FullName = employee.FullName;
                user.DepartmentId = employee.DepartmentId;

                if (model.RemoveAvatar)
                {
                    DeleteAvatarFile(user.AvatarPath);
                    user.AvatarPath = null;
                }

                if (model.AvatarFile != null && model.AvatarFile.Length > 0)
                {
                    var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp" };
                    var extension = Path.GetExtension(model.AvatarFile.FileName).ToLowerInvariant();

                    if (!allowedExtensions.Contains(extension))
                    {
                        TempData["Error"] = "Avatar chỉ hỗ trợ định dạng JPG, PNG hoặc WEBP.";
                        return RedirectToAction(nameof(EmployeeProfile), new { id = model.UserId });
                    }

                    if (model.AvatarFile.Length > 2 * 1024 * 1024)
                    {
                        TempData["Error"] = "Avatar tối đa 2MB.";
                        return RedirectToAction(nameof(EmployeeProfile), new { id = model.UserId });
                    }

                    if (!IsAllowedAvatarFile(model.AvatarFile))
                    {
                        TempData["Error"] = "Nội dung tệp avatar không hợp lệ.";
                        return RedirectToAction(nameof(EmployeeProfile), new { id = model.UserId });
                    }

                    var savedAvatarPath = await SaveAvatarAsync(model.AvatarFile);
                    DeleteAvatarFile(user.AvatarPath);
                    user.AvatarPath = savedAvatarPath;
                }
            }

            await _db.SaveChangesAsync();
            await AddAuditLog("UPDATE_EMPLOYEE_PROFILE", $"Cập nhật hồ sơ chi tiết cho nhân viên #{employee.Id}");
            TempData["Success"] = "Đã cập nhật hồ sơ nhân sự chi tiết.";
            return RedirectToAction(nameof(EmployeeProfile), new { id = model.UserId });
        }

        [Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> SecureDocuments(int? employeeId)
        {
            var employees = await _db.Employees.AsNoTracking().OrderBy(x => x.FullName).ToListAsync();
            var selectedId = employeeId ?? employees.FirstOrDefault()?.Id ?? 0;
            ViewBag.Employees = employees;
            ViewBag.UploadForm = new SecureDocumentUploadViewModel { EmployeeId = selectedId, Category = "Contract" };

            var docs = await _db.SecureEmployeeDocuments
                .AsNoTracking()
                .Include(x => x.Employee)
                .Where(x => selectedId == 0 || x.EmployeeId == selectedId)
                .OrderByDescending(x => x.UploadedAt)
                .ToListAsync();
            return View(docs);
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UploadSecureDocument(SecureDocumentUploadViewModel model)
        {
            if (model.File == null || model.File.Length == 0)
            {
                TempData["Error"] = "Vui lòng chọn tệp cần tải lên.";
                return RedirectToAction(nameof(SecureDocuments), new { employeeId = model.EmployeeId });
            }

            const long maxFileSize = 5 * 1024 * 1024;
            var allowedExtensions = new[] { ".pdf", ".docx", ".xlsx", ".png", ".jpg", ".jpeg" };
            var extension = Path.GetExtension(model.File.FileName).ToLowerInvariant();

            if (model.File.Length > maxFileSize)
            {
                TempData["Error"] = "Tệp vượt quá dung lượng 5MB.";
                return RedirectToAction(nameof(SecureDocuments), new { employeeId = model.EmployeeId });
            }

            if (!allowedExtensions.Contains(extension))
            {
                TempData["Error"] = "Định dạng tệp không được hỗ trợ.";
                return RedirectToAction(nameof(SecureDocuments), new { employeeId = model.EmployeeId });
            }

            var employeeExists = await _db.Employees.AnyAsync(x => x.Id == model.EmployeeId);
            if (!employeeExists)
            {
                TempData["Error"] = "Không tìm thấy nhân viên để gắn tài liệu.";
                return RedirectToAction(nameof(SecureDocuments), new { employeeId = model.EmployeeId });
            }

            using var ms = new MemoryStream();
            await model.File.CopyToAsync(ms);
            var encrypted = SecurityGate.Encrypt(Convert.ToBase64String(ms.ToArray()));

            _db.SecureEmployeeDocuments.Add(new SecureEmployeeDocument
            {
                EmployeeId = model.EmployeeId,
                FileName = Path.GetFileName(model.File.FileName),
                ContentType = string.IsNullOrWhiteSpace(model.File.ContentType) ? "application/octet-stream" : model.File.ContentType,
                EncryptedContent = encrypted,
                Category = string.IsNullOrWhiteSpace(model.Category) ? "General" : model.Category.Trim(),
                UploadedAt = DateTime.Now,
                UploadedBy = User.Identity?.Name
            });
            await _db.SaveChangesAsync();
            await AddAuditLog("UPLOAD_SECURE_DOCUMENT", $"Tải lên tài liệu bảo mật cho employee #{model.EmployeeId}: {model.File.FileName}");
            TempData["Success"] = "Đã lưu tài liệu ở dạng mã hóa.";
            return RedirectToAction(nameof(SecureDocuments), new { employeeId = model.EmployeeId });
        }

           

        [Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> DownloadSecureDocument(int id)
        {
            var doc = await _db.SecureEmployeeDocuments.Include(x => x.Employee).FirstOrDefaultAsync(x => x.Id == id);
            if (doc == null) return NotFound();

            await AddAuditLog("VIEW_SECURE_DOCUMENT", $"Xem/tải tài liệu bảo mật #{doc.Id} - {doc.FileName}");

            try
            {
                var decryptedBase64 = SecurityGate.Decrypt(doc.EncryptedContent);
                var buffer = Convert.FromBase64String(decryptedBase64);
                return File(buffer, doc.ContentType, doc.FileName);
            }
            catch
            {
                TempData["Error"] = "Không thể giải mã tài liệu đã chọn.";
                await AddAuditLog("DOCUMENT_DECRYPT_FAILED", $"Lỗi giải mã tài liệu bảo mật #{doc.Id} - {doc.FileName}");
                return RedirectToAction(nameof(SecureDocuments), new { employeeId = doc.EmployeeId });
            }
        }

        [Authorize(Roles = "Admin,HR,KeToan")]
        public async Task<IActionResult> Holidays()
        {
            var list = await _db.Holidays.AsNoTracking().OrderBy(h => h.Date).ToListAsync();
            ViewBag.HolidayForm = new HolidayManageViewModel { Date = DateTime.Today, IsPaidLeave = true };
            return View(list);
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveHoliday(HolidayManageViewModel model)
        {
            if (!ModelState.IsValid)
            {
                var holidays = await _db.Holidays.AsNoTracking().OrderBy(h => h.Date).ToListAsync();
                ViewBag.HolidayForm = model;
                return View("Holidays", holidays);
            }

            if (model.Id == 0)
            {
                _db.Holidays.Add(new Holiday { Name = model.Name.Trim(), Date = model.Date.Date, IsPaidLeave = model.IsPaidLeave });
                await AddAuditLog("CREATE_HOLIDAY", $"Thêm ngày lễ: {model.Name} - {model.Date:dd/MM/yyyy}");
                TempData["Success"] = "Đã thêm ngày nghỉ / ngày lễ.";
            }
            else
            {
                var holiday = await _db.Holidays.FindAsync(model.Id);
                if (holiday == null)
                {
                    TempData["Error"] = "Không tìm thấy ngày lễ.";
                    return RedirectToAction(nameof(Holidays));
                }
                holiday.Name = model.Name.Trim();
                holiday.Date = model.Date.Date;
                holiday.IsPaidLeave = model.IsPaidLeave;
                await AddAuditLog("UPDATE_HOLIDAY", $"Cập nhật ngày lễ #{holiday.Id}: {holiday.Name}");
                TempData["Success"] = "Đã cập nhật ngày nghỉ / ngày lễ.";
            }

            await _db.SaveChangesAsync();
            return RedirectToAction(nameof(Holidays));
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteHoliday(int id)
        {
            var holiday = await _db.Holidays.FindAsync(id);
            if (holiday == null)
            {
                TempData["Error"] = "Không tìm thấy ngày lễ.";
                return RedirectToAction(nameof(Holidays));
            }

            _db.Holidays.Remove(holiday);
            await _db.SaveChangesAsync();
            await AddAuditLog("DELETE_HOLIDAY", $"Xóa ngày lễ: {holiday.Name} - {holiday.Date:dd/MM/yyyy}");
            TempData["Success"] = "Đã xóa ngày nghỉ / ngày lễ.";
            return RedirectToAction(nameof(Holidays));
        }

        [Authorize(Roles = "Admin,HR,KeToan")]
        public async Task<IActionResult> WorkSummary(int? month, int? year)
        {
            int m = month ?? DateTime.Today.Month;
            int y = year ?? DateTime.Today.Year;

            var employees = await _db.Employees.AsNoTracking().Include(x => x.Department).ToListAsync();
            var attendances = await _db.Attendances.AsNoTracking().Where(x => x.Date.Month == m && x.Date.Year == y).ToListAsync();
            var leaves = await _db.LeaveRequests.AsNoTracking().Where(x => x.Status == "Approved" && (x.FromDate.Month == m || x.ToDate.Month == m) && (x.FromDate.Year == y || x.ToDate.Year == y)).ToListAsync();
            var ots = await _db.AttendanceRequests.AsNoTracking().Where(x => x.Status == "Approved" && x.RequestType == "Overtime" && x.RequestDate.Month == m && x.RequestDate.Year == y).ToListAsync();

            var model = employees.Select(e => new
            {
                Employee = e,
                PresentDays = attendances.Count(a => a.UserId == (e.UserId ?? 0)),
                PaidLeaveDays = leaves.Where(l => l.EmployeeId == e.Id && l.LeaveType != "Unpaid").Sum(l => (l.ToDate.Date - l.FromDate.Date).Days + 1),
                UnpaidLeaveDays = leaves.Where(l => l.EmployeeId == e.Id && l.LeaveType == "Unpaid").Sum(l => (l.ToDate.Date - l.FromDate.Date).Days + 1),
                OvertimeHours = ots.Where(o => o.EmployeeId == e.Id).Sum(o => o.Hours)
            }).OrderBy(x => x.Employee.FullName).ToList();

            ViewBag.Month = m;
            ViewBag.Year = y;
            return View(model);
        }

        [Authorize(Roles = "Admin,HR")]
        public async Task<IActionResult> OrganizationChart()
        {
            var departments = await _db.Departments.AsNoTracking().Include(d => d.Employees).Include(d => d.Positions).OrderBy(d => d.Name).ToListAsync();
            return View(departments);
        }

        [Authorize(Roles = "Admin")]
        public IActionResult SystemLog()
        {
            var logs = _db.AuditLogs.OrderByDescending(l => l.Timestamp).ToList();
            return View(logs);
        }

        private void PopulateSelections()
        {
            ViewBag.Departments = _db.Departments.OrderBy(x => x.Name).ToList();
            ViewBag.Roles = _db.Roles.OrderBy(x => x.RoleName).ToList();
        }

        private async Task<string> SaveAvatarAsync(IFormFile file)
        {
            var avatarFolder = Path.Combine(_environment.WebRootPath, "uploads", "avatars");
            Directory.CreateDirectory(avatarFolder);

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            var safeFileName = $"avatar_{Guid.NewGuid():N}{extension}";
            var filePath = Path.Combine(avatarFolder, safeFileName);

            using var stream = new FileStream(filePath, FileMode.Create);
            await file.CopyToAsync(stream);

            return $"/uploads/avatars/{safeFileName}";
        }

        private void DeleteAvatarFile(string? avatarPath)
        {
            if (string.IsNullOrWhiteSpace(avatarPath)) return;
            var relativePath = avatarPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var fullPath = Path.Combine(_environment.WebRootPath, relativePath);
            if (System.IO.File.Exists(fullPath))
            {
                System.IO.File.Delete(fullPath);
            }
        }


        private static bool IsAllowedAvatarFile(IFormFile file)
        {
            var allowedContentTypes = new[] { "image/jpeg", "image/png", "image/webp" };
            if (!allowedContentTypes.Contains(file.ContentType))
            {
                return false;
            }

            using var stream = file.OpenReadStream();
            var header = new byte[12];
            var bytesRead = stream.Read(header, 0, header.Length);

            return HasJpegSignature(header, bytesRead) ||
                   HasPngSignature(header, bytesRead) ||
                   HasWebpSignature(header, bytesRead);
        }

        private static bool HasJpegSignature(byte[] header, int bytesRead) =>
            bytesRead >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;

        private static bool HasPngSignature(byte[] header, int bytesRead) =>
            bytesRead >= 8 &&
            header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
            header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A;

        private static bool HasWebpSignature(byte[] header, int bytesRead) =>
            bytesRead >= 12 &&
            header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46 &&
            header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50;

        private void PopulateEmployeeProfileSelections(int currentEmployeeId)
        {
            ViewBag.Departments = _db.Departments.OrderBy(x => x.Name).ToList();
            ViewBag.Positions = _db.Positions.OrderBy(x => x.Name).ToList();
            ViewBag.Managers = _db.Employees.Where(x => x.Id != currentEmployeeId).OrderBy(x => x.FullName).ToList();
        }

        private async Task EnsureEmployeeProfileAsync(User user)
        {
            var profile = await _db.Employees.FirstOrDefaultAsync(e => e.UserId == user.Id);
            if (profile == null)
            {
                profile = new Employee
                {
                    EmployeeCode = $"EMP{user.Id:D4}",
                    FullName = user.FullName ?? user.Username,
                    Email = user.Email,
                    Phone = user.Phone,
                    HireDate = DateTime.Now,
                    IsActive = true,
                    DepartmentId = user.DepartmentId ?? 1,
                    UserId = user.Id
                };
                _db.Employees.Add(profile);
                await _db.SaveChangesAsync();
            }
            else
            {
                profile.FullName = user.FullName ?? user.Username;
                profile.Email = user.Email;
                profile.Phone = user.Phone;
                profile.DepartmentId = user.DepartmentId ?? profile.DepartmentId;
                await _db.SaveChangesAsync();
            }
        }

        private async Task<User?> GetCurrentUserAsync()
        {
            var username = User.Identity?.Name ?? string.Empty;
            return await _db.Users.Include(u => u.Department).FirstOrDefaultAsync(u => u.Username == username);
        }

        private bool IsAllowedOfficeIp()
        {
            var allowedIps = _configuration.GetSection("SecuritySettings:AllowedOfficeIps").Get<string[]>() ?? Array.Empty<string>();
            if (!allowedIps.Any()) return true;
            var currentIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            return !string.IsNullOrWhiteSpace(currentIp) && allowedIps.Contains(currentIp);
        }

        private async Task AddAuditLog(string action, string details)
        {
            _db.AuditLogs.Add(new AuditLog
            {
                UserName = User.Identity?.Name ?? "System",
                Action = action,
                Details = details,
                IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown",
                Timestamp = DateTime.Now
            });
            await _db.SaveChangesAsync();
        }

        private async Task<IActionResult> RebuildLeaveRequestView(User currentUser, LeaveRequestCreateViewModel form)
        {
            await EnsureEmployeeProfileAsync(currentUser);
            var employeeProfile = await _db.Employees.AsNoTracking().FirstAsync(e => e.UserId == currentUser.Id);
            bool canApprove = User.IsInRole("Admin") || User.IsInRole("KeToan") || User.IsInRole("HR");
            var query = _db.LeaveRequests.AsNoTracking().Include(l => l.Employee).ThenInclude(e => e.Department).AsQueryable();
            if (!canApprove) query = query.Where(l => l.EmployeeId == employeeProfile.Id);

            var items = await query.OrderByDescending(l => l.CreatedAt)
                .Select(l => new LeaveRequestListItemViewModel
                {
                    Id = l.Id,
                    EmployeeName = l.Employee.FullName,
                    DepartmentName = l.Employee.Department.Name,
                    FromDate = l.FromDate,
                    ToDate = l.ToDate,
                    LeaveType = l.LeaveType,
                    Reason = l.Reason,
                    Status = l.Status,
                    CreatedAt = l.CreatedAt
                }).ToListAsync();

            return View("LeaveRequests", new LeaveRequestPageViewModel { CanApprove = canApprove, Items = items, Form = form });
        }

        [Authorize(Roles = "Admin,HR,KeToan")]
        public async Task<IActionResult> Contracts()
        {
            var employees = await _db.Employees
                .AsNoTracking()
                .Include(x => x.Department)
                .Include(x => x.SecureDocuments)
                .OrderBy(x => x.FullName)
                .ToListAsync();

            var items = employees.Select(employee =>
            {
                var latestContract = employee.SecureDocuments
                    .Where(d => d.Category == "Contract")
                    .OrderByDescending(d => d.UploadedAt)
                    .FirstOrDefault();

                return new ContractListItemViewModel
                {
                    EmployeeId = employee.Id,
                    UserId = employee.UserId,
                    EmployeeName = employee.FullName,
                    DepartmentName = employee.Department?.Name,
                    ContractType = employee.ContractType,
                    ContractStartDate = employee.ContractStartDate,
                    ContractEndDate = employee.ContractEndDate,
                    HasAttachment = latestContract != null,
                    DocumentId = latestContract?.Id,
                    DocumentName = latestContract?.FileName
                };
            }).ToList();

            var model = new ContractManagementPageViewModel
            {
                Items = items,
                FixedTermCount = items.Count(x => !string.IsNullOrWhiteSpace(x.ContractType) && !x.ContractType!.Contains("Vô thời hạn", StringComparison.OrdinalIgnoreCase)),
                IndefiniteCount = items.Count(x => !string.IsNullOrWhiteSpace(x.ContractType) && x.ContractType!.Contains("Vô thời hạn", StringComparison.OrdinalIgnoreCase)),
                ExpiringSoonCount = items.Count(x => x.ContractEndDate.HasValue && x.ContractEndDate.Value.Date >= DateTime.Today && x.ContractEndDate.Value.Date <= DateTime.Today.AddDays(30)),
                Form = new ContractUploadViewModel()
            };

            ViewBag.Employees = employees;
            return View(model);
        }

        [HttpPost]
        [Authorize(Roles = "Admin,HR")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UploadContract(ContractManagementPageViewModel model)
        {
            // 👉 Lấy form con
            var form = model.Form;

            if (form == null)
            {
                TempData["Error"] = "Dữ liệu form không hợp lệ.";
                return RedirectToAction(nameof(Contracts));
            }

            Console.WriteLine($"EmployeeId nhận được: {form.EmployeeId}");

            // ✅ Validate cơ bản
            if (!ModelState.IsValid)
            {
                TempData["Error"] = "Dữ liệu hợp đồng chưa hợp lệ. Vui lòng kiểm tra lại.";
                return RedirectToAction(nameof(Contracts));
            }

            if (form.EmployeeId <= 0)
            {
                TempData["Error"] = "Vui lòng chọn nhân viên hợp lệ.";
                return RedirectToAction(nameof(Contracts));
            }

            // ✅ Tìm nhân viên
            var employee = await _db.Employees
                .Include(x => x.Department)
                .FirstOrDefaultAsync(x => x.Id == form.EmployeeId);

            if (employee == null)
            {
                TempData["Error"] = $"Không tìm thấy nhân viên với ID = {form.EmployeeId}";
                return RedirectToAction(nameof(Contracts));
            }

            // ✅ Cập nhật hợp đồng
            employee.ContractType = form.ContractType?.Trim();
            employee.ContractStartDate = form.StartDate.Date;
            employee.ContractEndDate = form.EndDate?.Date;

            // ✅ Xử lý file
            if (form.ContractFile != null && form.ContractFile.Length > 0)
            {
                const long maxSize = 5 * 1024 * 1024;
                var allowedExt = new[] { ".pdf", ".doc", ".docx" };
                var ext = Path.GetExtension(form.ContractFile.FileName).ToLowerInvariant();

                if (form.ContractFile.Length > maxSize || !allowedExt.Contains(ext))
                {
                    TempData["Error"] = "Tệp hợp đồng phải là PDF/DOC/DOCX và không vượt quá 5MB.";
                    return RedirectToAction(nameof(Contracts));
                }

                using var ms = new MemoryStream();
                await form.ContractFile.CopyToAsync(ms);

                var encrypted = SecurityGate.Encrypt(
                    Convert.ToBase64String(ms.ToArray())
                );

                _db.SecureEmployeeDocuments.Add(new SecureEmployeeDocument
                {
                    EmployeeId = employee.Id,
                    FileName = Path.GetFileName(form.ContractFile.FileName),
                    ContentType = string.IsNullOrWhiteSpace(form.ContractFile.ContentType)
                        ? "application/octet-stream"
                        : form.ContractFile.ContentType,
                    EncryptedContent = encrypted,
                    Category = "Contract",
                    UploadedAt = DateTime.Now,
                    UploadedBy = User.Identity?.Name
                });
            }

            await _db.SaveChangesAsync();

            await AddAuditLog(
                "UPDATE_CONTRACT",
                $"Cập nhật hợp đồng lao động cho {employee.FullName} (#{employee.Id})"
            );

            TempData["Success"] = $"Đã cập nhật thông tin hợp đồng cho {employee.FullName}.";

            return RedirectToAction(nameof(Contracts));
        }

        [Authorize(Roles = "Admin,HR,KeToan")]
        public async Task<IActionResult> Profiles()
        {
            var list = await _db.Users
                .Include(u => u.Department)
                .Include(u => u.EmployeeProfile)
                .OrderBy(u => u.FullName)
                .ToListAsync();

            return View(list);
        }

        [Authorize(Roles = "Admin,HR,KeToan")]
        public async Task<IActionResult> Overtime()
        {
            var items = await _db.AttendanceRequests
                .AsNoTracking()
                .Include(a => a.Employee)
                .Where(a => a.RequestType == "Overtime")
                .OrderByDescending(a => a.RequestDate)
                .ToListAsync();

            return View(items);
        }

        [Authorize(Roles = "Admin,HR,KeToan")]
        public async Task<IActionResult> Timesheet(int? month, int? year)
        {
            month ??= DateTime.Now.Month;
            year ??= DateTime.Now.Year;

            ViewBag.Month = month;
            ViewBag.Year = year;

            var rows = await _db.Attendances
                .AsNoTracking()
                .Include(a => a.User)
                .Where(a => a.Date.Month == month && a.Date.Year == year)
                .OrderByDescending(a => a.Date)
                .ToListAsync();

            return View(rows);
        }

        public async Task<IActionResult> MyProfile()
        {
            var currentUser = await GetCurrentUserAsync();
            if (currentUser == null) return RedirectToAction("Logout", "Home");

            var employee = await _db.Employees
                .Include(e => e.Department)
                .Include(e => e.Position)
                .Include(e => e.Manager)
                .FirstOrDefaultAsync(e => e.UserId == currentUser.Id);

            if (employee == null) return NotFound();

            ViewBag.DepartmentName = employee.Department?.Name ?? "Chưa phân bổ";
            ViewBag.PositionName = employee.Position?.Name ?? "Chưa thiết lập";
            ViewBag.ManagerName = employee.Manager?.FullName ?? "N/A";

            return View(new EmployeeProfileManageViewModel
            {
                UserId = currentUser.Id,
                EmployeeId = employee.Id,
                EmployeeCode = employee.EmployeeCode,
                FullName = employee.FullName,
                ContractType = employee.ContractType,
                ContractStartDate = employee.ContractStartDate,
                ContractEndDate = employee.ContractEndDate,
                Qualification = employee.Qualification,
                WorkHistory = employee.WorkHistory,
                NationalId = employee.NationalId,
                AvatarPath = currentUser.AvatarPath
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveMyProfile(EmployeeProfileManageViewModel model)
        {
            var currentUser = await GetCurrentUserAsync();
            if (currentUser == null || currentUser.Id != model.UserId)
            {
                TempData["Error"] = "Thao tác không hợp lệ.";
                return RedirectToAction("Index", "Home");
            }

            var employee = await _db.Employees.FirstOrDefaultAsync(e => e.UserId == currentUser.Id);
            if (employee == null) return NotFound();

            employee.Qualification = model.Qualification?.Trim();
            employee.WorkHistory = model.WorkHistory?.Trim();
            employee.NationalId = model.NationalId?.Trim();

            if (model.RemoveAvatar)
            {
                DeleteAvatarFile(currentUser.AvatarPath);
                currentUser.AvatarPath = null;
            }

            if (model.AvatarFile != null && model.AvatarFile.Length > 0)
            {
              
                var extension = Path.GetExtension(model.AvatarFile.FileName).ToLowerInvariant();
                if (model.AvatarFile.Length <= 2 * 1024 * 1024 && IsAllowedAvatarFile(model.AvatarFile))
                {
                    var savedPath = await SaveAvatarAsync(model.AvatarFile);
                    DeleteAvatarFile(currentUser.AvatarPath);
                    currentUser.AvatarPath = savedPath;
                }
            }

            await _db.SaveChangesAsync();
            await AddAuditLog("SELF_UPDATE_PROFILE", $"Nhân viên {currentUser.Username} tự cập nhật hồ sơ cá nhân.");

            TempData["Success"] = "Cập nhật hồ sơ cá nhân thành công!";
            return RedirectToAction(nameof(MyProfile));
        }

        public async Task<IActionResult> MyOvertime()
        {
            var currentUser = await GetCurrentUserAsync();
            if (currentUser == null) return RedirectToAction("Logout", "Home");

            var employeeProfile = await _db.Employees.AsNoTracking().FirstAsync(e => e.UserId == currentUser.Id);

            // Lấy danh sách OT của chính nhân viên này
            var items = await _db.AttendanceRequests
                .AsNoTracking()
                .Where(x => x.EmployeeId == employeeProfile.Id && x.RequestType == "Overtime")
                .OrderByDescending(x => x.CreatedAt)
                .ToListAsync();

            return View(items);
        }
    }
}
