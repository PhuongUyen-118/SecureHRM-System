using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecureHRM.Data;
using SecureHRM.Models;
using SecureHRM.Helpers;

namespace SecureHRM.Controllers
{
    [Authorize(Roles = "Admin,HR,KeToan")]
    public class SystemAdminController : Controller
    {
        private readonly AppDbContext _db;
        private readonly IWebHostEnvironment _environment;

        public SystemAdminController(AppDbContext db, IWebHostEnvironment environment)
        {
            _db = db;
            _environment = environment;
        }

        public async Task<IActionResult> Roles()
        {
            var roles = await _db.Roles.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
            return View(roles);
        }

        public IActionResult Permissions()
        {
            return View();
        }

        public async Task<IActionResult> Logs()
        {
            var logs = await _db.AuditLogs.AsNoTracking().OrderByDescending(x => x.Timestamp).Take(200).ToListAsync();
            return View(logs);
        }

        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> ReportHistory()
        {
            var items = await _db.ReportHistories
                .AsNoTracking()
                .OrderByDescending(x => x.ExportedAt)
                .ToListAsync();
            return View(items);
        }

        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DownloadReport(int id)
        {
            var item = await _db.ReportHistories.FirstOrDefaultAsync(x => x.Id == id);
            if (item == null)
            {
                TempData["Error"] = "Không tìm thấy lịch sử report.";
                return RedirectToAction(nameof(ReportHistory));
            }

            var safeFileName = Path.GetFileName(item.FilePath);
            var fullPath = Path.Combine(_environment.ContentRootPath, "App_Data", "PrivateReports", safeFileName);
            if (!System.IO.File.Exists(fullPath))
            {
                TempData["Error"] = "File report không còn tồn tại trên hệ thống.";
                return RedirectToAction(nameof(ReportHistory));
            }

            var bytes = await System.IO.File.ReadAllBytesAsync(fullPath);
            await LogAuditAsync("DOWNLOAD_REPORT", $"Tải lại report #{item.Id} - {item.FileName}");
            return File(bytes, "text/csv", item.FileName);
        }

        [Authorize(Roles = "Admin")]
        [HttpGet]
        public async Task<IActionResult> Notifications()
        {
            var model = new NotificationPageViewModel
            {
                Items = await _db.Notifications
                    .AsNoTracking()
                    .OrderByDescending(x => x.CreatedAt)
                    .Take(100)
                    .ToListAsync()
            };
            return View(model);
        }

        [Authorize(Roles = "Admin")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Notifications(NotificationPageViewModel model)
        {
            if (InputValidationHelper.ContainsDangerousHtml(model.Form?.Title) ||
                InputValidationHelper.ContainsDangerousHtml(model.Form?.Message))
            {
                ModelState.AddModelError(string.Empty, "Dữ liệu nhập vào không hợp lệ.");
            }

            if (!ModelState.IsValid)
            {
                model.Items = await _db.Notifications
                    .AsNoTracking()
                    .OrderByDescending(x => x.CreatedAt)
                    .Take(100)
                    .ToListAsync();

                return View(model);
            }

            _db.Notifications.Add(new Notification
            {
                Title = model.Form!.Title.Trim(),
                Message = model.Form.Message.Trim(),
                AudienceRole = string.IsNullOrWhiteSpace(model.Form.AudienceRole) ? "All" : model.Form.AudienceRole,
                CreatedAt = DateTime.Now,
                CreatedBy = User.Identity?.Name ?? "System",
                IsActive = true
            });

            await _db.SaveChangesAsync();
            await LogAuditAsync("CREATE_NOTIFICATION", $"Tạo thông báo mới: {model.Form.Title}");
            TempData["Success"] = "Đã tạo thông báo mới cho hệ thống.";
            return RedirectToAction(nameof(Notifications));
        }

        [Authorize(Roles = "Admin")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleNotification(int id)
        {
            var item = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == id);
            if (item == null)
            {
                TempData["Error"] = "Không tìm thấy thông báo.";
                return RedirectToAction(nameof(Notifications));
            }

            item.IsActive = !item.IsActive;
            await _db.SaveChangesAsync();
            await LogAuditAsync("TOGGLE_NOTIFICATION", $"Đổi trạng thái thông báo #{item.Id} sang {(item.IsActive ? "Active" : "Inactive")}");
            TempData["Success"] = item.IsActive ? "Đã bật thông báo." : "Đã tắt thông báo.";
            return RedirectToAction(nameof(Notifications));
        }

        private async Task LogAuditAsync(string action, string details)
        {
            _db.AuditLogs.Add(new AuditLog
            {
                UserName = User.Identity?.Name ?? "System",
                Action = action,
                Details = details,
                IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                Timestamp = DateTime.Now
            });
            await _db.SaveChangesAsync();
        }
    }
}
