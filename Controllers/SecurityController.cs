using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using SecureHRM.Data;
using SecureHRM.Models;

namespace SecureHRM.Controllers
{
    [Authorize]
    public class SecurityController : Controller
    {
        private readonly AppDbContext _db;
        private readonly IConfiguration _configuration;

        private const int MaxPinAttempts = 5;
        private static readonly TimeSpan PinLockoutDuration = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan ZeroTrustSessionDuration = TimeSpan.FromMinutes(10);

        public SecurityController(AppDbContext db, IConfiguration configuration)
        {
            _db = db;
            _configuration = configuration;
        }

        [HttpGet]
        public async Task<IActionResult> VerifyPin(string? returnUrl)
        {
            ViewBag.ReturnUrl = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
                ? returnUrl
                : "/Home/Index";

            var username = User.Identity?.Name;
            if (!string.IsNullOrWhiteSpace(username))
            {
                var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == username);
                if (user != null && user.PinLockoutEndUtc.HasValue && user.PinLockoutEndUtc.Value > DateTime.UtcNow)
                {
                    ViewBag.Error = $"Bạn đã nhập sai PIN quá nhiều lần. Vui lòng thử lại sau {user.PinLockoutEndUtc.Value.ToLocalTime():HH:mm dd/MM/yyyy}.";
                }
            }

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("pin-policy")]
        public async Task<IActionResult> VerifyPin(string pin, string? returnUrl)
        {
            var safeReturnUrl = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
                ? returnUrl
                : "/Home/Index";

            ViewBag.ReturnUrl = safeReturnUrl;

            if (string.IsNullOrWhiteSpace(pin))
            {
                ViewBag.Error = "Vui lòng nhập mã PIN xác thực.";
                return View();
            }


            var username = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(username))
            {
                return RedirectToAction("Login", "Home");
            }

            var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == username);
            if (user == null)
            {
                return RedirectToAction("Login", "Home");
            }

            if (user.PinLockoutEndUtc.HasValue && user.PinLockoutEndUtc.Value > DateTime.UtcNow)
            {
                ViewBag.Error = $"Bạn đã nhập sai PIN quá nhiều lần. Vui lòng thử lại sau {user.PinLockoutEndUtc.Value.ToLocalTime():HH:mm dd/MM/yyyy}.";

                _db.AuditLogs.Add(new AuditLog
                {
                    UserName = username,
                    Action = "ZERO_TRUST_PIN_BLOCKED",
                    Details = "Từ chối xác thực PIN do đang trong thời gian lockout",
                    IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                    Timestamp = DateTime.Now
                });
                await _db.SaveChangesAsync();

                return View();
            }

            var configuredPin = _configuration["SecuritySettings:ZeroTrustPin"];
            if (string.IsNullOrWhiteSpace(configuredPin))
            {
                ViewBag.Error = "Hệ thống chưa cấu hình Zero Trust PIN.";
                return View();
            }

            if (string.Equals(pin, configuredPin, StringComparison.Ordinal))
            {
                user.FailedPinAttempts = 0;
                user.PinLockoutEndUtc = null;
                user.LastFailedPinUtc = null;

                HttpContext.Session.Remove("PinFailedAttempts");
                HttpContext.Session.Remove("PinLockoutEndUtc");

                HttpContext.Session.SetString("ZeroTrust_Session", "Verified");
                HttpContext.Session.SetString("ZeroTrust_Session_ExpiresAtUtc", DateTime.UtcNow.Add(ZeroTrustSessionDuration).ToString("o"));

                _db.AuditLogs.Add(new AuditLog
                {
                    UserName = username,
                    Action = "ZERO_TRUST_PIN_SUCCESS",
                    Details = "Xác thực PIN thành công để truy cập vùng nhạy cảm",
                    IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                    Timestamp = DateTime.Now
                });

                await _db.SaveChangesAsync();
                return Redirect(safeReturnUrl);
            }

            user.FailedPinAttempts++;
            user.LastFailedPinUtc = DateTime.UtcNow;

            var sessionFailedPinAttempts = HttpContext.Session.GetInt32("PinFailedAttempts") ?? 0;
            sessionFailedPinAttempts++;
            HttpContext.Session.SetInt32("PinFailedAttempts", sessionFailedPinAttempts);

            if (user.FailedPinAttempts >= MaxPinAttempts || sessionFailedPinAttempts >= MaxPinAttempts)
            {
                var lockoutEndUtc = DateTime.UtcNow.Add(PinLockoutDuration);
                user.PinLockoutEndUtc = lockoutEndUtc;
                user.FailedPinAttempts = 0;

                HttpContext.Session.SetString("PinLockoutEndUtc", lockoutEndUtc.ToString("o"));
                HttpContext.Session.SetInt32("PinFailedAttempts", 0);

                _db.AuditLogs.Add(new AuditLog
                {
                    UserName = username,
                    Action = "ZERO_TRUST_PIN_LOCKED",
                    Details = $"Khóa xác thực PIN đến {lockoutEndUtc:O} do nhập sai quá {MaxPinAttempts} lần",
                    IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                    Timestamp = DateTime.Now
                });

                await _db.SaveChangesAsync();

                ViewBag.Error = "Bạn đã nhập sai PIN quá nhiều lần. Vui lòng thử lại sau 10 phút.";
                return View();
            }

            _db.AuditLogs.Add(new AuditLog
            {
                UserName = username,
                Action = "ZERO_TRUST_PIN_FAILED",
                Details = $"Nhập sai PIN. Lần sai hiện tại: {user.FailedPinAttempts}",
                IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                Timestamp = DateTime.Now
            });

            await _db.SaveChangesAsync();

            ViewBag.Error = $"PIN không đúng! Bạn còn {MaxPinAttempts - user.FailedPinAttempts} lần thử.";
            return View();
        }
    }
}