using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using SecureHRM.Data;
using SecureHRM.Models;
using SecureHRM.Services;
using System.Security.Claims;
using System.Text.Json;


namespace SecureHRM.Controllers
{
    public class HomeController : Controller
    {
        private const int MaxLoginAttemptsPerSession = 5;
        private const int MaxOtpAttempts = 5;
        private readonly AppDbContext _db;
        private readonly EmailService _emailService;
        private readonly IConfiguration _configuration;
        private readonly ILogger<HomeController> _logger;

        public HomeController(AppDbContext db, EmailService emailService, IConfiguration configuration, ILogger<HomeController> logger)
        {
            _db = db;
            _emailService = emailService;
            _configuration = configuration;
            _logger = logger;
        }

        [Authorize]
        public async Task<IActionResult> Index()
        {
            ViewBag.TotalEmp = await _db.Users.CountAsync();
            ViewBag.TotalDept = await _db.Departments.CountAsync();
            ViewBag.WorkingToday = await _db.Attendances.CountAsync(a => a.Date.Date == DateTime.Today);
            ViewBag.TotalSalary = await _db.SalaryStructures.SumAsync(s => s.BaseSalary);
            ViewBag.PendingLeaves = await _db.LeaveRequests.CountAsync(lr => lr.Status == "Pending");
            ViewBag.RecentLogs = await _db.AuditLogs
                .OrderByDescending(l => l.Timestamp)
                .Take(5)
                .ToListAsync();
            ViewBag.UpcomingHolidays = await _db.Holidays
                .Where(h => h.Date >= DateTime.Today)
                .OrderBy(h => h.Date)
                .Take(3)
                .ToListAsync();

            var sevenDays = Enumerable.Range(0, 7)
                .Select(i => DateTime.Today.AddDays(-6 + i))
                .ToList();

            ViewBag.ChartLabels = sevenDays
                .Select(d => d.ToString("dd/MM"))
                .ToList();

            ViewBag.ChartData = sevenDays
                .Select(d => _db.Attendances.Count(a => a.Date.Date == d.Date))
                .ToList();

            return View();
        }

        [HttpGet]
        public IActionResult Login() => View(new LoginInputModel());

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login-policy")]
        public async Task<IActionResult> Login(LoginInputModel model)
        {
            if (!ModelState.IsValid)
            {
                ViewBag.Error = ModelState.Values
                    .SelectMany(v => v.Errors)
                    .FirstOrDefault()?.ErrorMessage;

                return View(model);
            }

            var normalizedUsername = model.Username?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(normalizedUsername))
            {
                ViewBag.Error = "Vui lòng nhập tên đăng nhập.";
                return View(model);
            }

            var sessionLoginAttempts = HttpContext.Session.GetInt32("LoginFailedCount") ?? 0;
            if (sessionLoginAttempts >= MaxLoginAttemptsPerSession)
            {
                ViewBag.Error = "Bạn đã nhập sai quá nhiều lần trong phiên này. Vui lòng thử lại sau.";
                await LogLoginAttemptAsync(normalizedUsername, null, false, "SESSION_LOGIN_LIMIT_REACHED");
                await LogAuditAsync(normalizedUsername, "LOGIN_BLOCKED", "Vượt quá số lần đăng nhập sai trong session.");
                return View(model);
            }

            var captchaResponse = Request.Form["g-recaptcha-response"].ToString();
            var recaptchaSecret = _configuration["Recaptcha:SecretKey"];

            if (string.IsNullOrWhiteSpace(captchaResponse))
            {
                ViewBag.Error = "Vui lòng xác thực reCAPTCHA.";
                return View(model);
            }

            if (!string.IsNullOrWhiteSpace(recaptchaSecret))
            {
                using var httpClient = new HttpClient();
                var form = new Dictionary<string, string>
        {
            { "secret", recaptchaSecret },
            { "response", captchaResponse }
        };

                var response = await httpClient.PostAsync(
                    "https://www.google.com/recaptcha/api/siteverify",
                    new FormUrlEncodedContent(form));

                var json = await response.Content.ReadAsStringAsync();
                var result = JObject.Parse(json);

                if (result["success"]?.Value<bool>() != true)
                {
                    ViewBag.Error = "Xác thực reCAPTCHA thất bại. Vui lòng thử lại.";
                    await LogLoginAttemptAsync(normalizedUsername, null, false, "RECAPTCHA_FAILED");
                    await LogAuditAsync(normalizedUsername, "LOGIN_FAILED", "reCAPTCHA thất bại.");
                    return View(model);
                }
            }

            var user = await _db.Users
                .Include(u => u.Role)
                .FirstOrDefaultAsync(u => u.Username == normalizedUsername);

            if (user == null)
            {
                HttpContext.Session.SetInt32("LoginFailedCount", sessionLoginAttempts + 1);
                await LogLoginAttemptAsync(normalizedUsername, null, false, "INVALID_CREDENTIALS");
                await LogAuditAsync(normalizedUsername, "LOGIN_FAILED", "Sai tên đăng nhập hoặc mật khẩu.");
                ViewBag.Error = "Tài khoản hoặc mật khẩu không đúng!";
                return View(model);
            }

            if (user.LockoutEndUtc.HasValue && user.LockoutEndUtc.Value > DateTime.UtcNow)
            {
                ViewBag.Error = $"Tài khoản đang bị khóa đến {user.LockoutEndUtc.Value.ToLocalTime():HH:mm dd/MM/yyyy}.";
                await LogLoginAttemptAsync(normalizedUsername, user.Id, false, "ACCOUNT_LOCKED");
                await LogAuditAsync(normalizedUsername, "LOGIN_BLOCKED", "Tài khoản đang trong thời gian lockout.");
                return View(model);
            }

            var passwordValid = await VerifyAndUpgradePasswordAsync(user, model.Password);
            if (!passwordValid)
            {
                user.FailedLoginAttempts++;
                user.LastFailedLoginUtc = DateTime.UtcNow;

                HttpContext.Session.SetInt32("LoginFailedCount", sessionLoginAttempts + 1);

                if (user.FailedLoginAttempts >= 5)
                {
                    user.LockoutEndUtc = DateTime.UtcNow.AddMinutes(15);
                    user.FailedLoginAttempts = 0;

                    await LogLoginAttemptAsync(normalizedUsername, user.Id, false, "ACCOUNT_LOCKED");
                    await LogAuditAsync(normalizedUsername, "ACCOUNT_LOCKED", "Khóa tài khoản 15 phút do đăng nhập sai 5 lần.");
                }
                else
                {
                    await LogLoginAttemptAsync(normalizedUsername, user.Id, false, "INVALID_CREDENTIALS");
                    await LogAuditAsync(normalizedUsername, "LOGIN_FAILED", $"Sai mật khẩu lần {user.FailedLoginAttempts}.");
                }

                await _db.SaveChangesAsync();

                ViewBag.Error = "Tài khoản hoặc mật khẩu không đúng!";
                return View(model);
            }

            user.FailedLoginAttempts = 0;
            user.LockoutEndUtc = null;
            user.LastFailedLoginUtc = null;
            await _db.SaveChangesAsync();

            HttpContext.Session.Remove("LoginFailedCount");

            if (string.IsNullOrWhiteSpace(user.Email))
            {
                ViewBag.Error = "Tài khoản chưa có email để nhận mã MFA. Vui lòng liên hệ quản trị viên.";
                await LogAuditAsync(user.Username, "LOGIN_BLOCKED", "Từ chối đăng nhập do chưa cấu hình email MFA.");
                return View(model);
            }

            var otp = Random.Shared.Next(100000, 999999).ToString();

            var pendingLogin = new PendingLoginState
            {
                Username = user.Username,
                OtpHash = PasswordSecurity.HashPassword(otp),
                ExpiresAtUtc = DateTime.UtcNow.AddMinutes(5),
                FailedAttempts = 0
            };

            HttpContext.Session.SetString("PendingLoginState", JsonSerializer.Serialize(pendingLogin));
            HttpContext.Session.SetInt32("OtpFailedAttempts", 0);
            HttpContext.Session.Remove("OtpLockoutEndUtc");

            var safeName = System.Net.WebUtility.HtmlEncode(user.FullName ?? user.Username);
            var emailBody =
                $"<h3>Mã xác thực đăng nhập (MFA) của bạn là: <b style='color:red'>{otp}</b></h3>" +
                $"<p>Xin chào {safeName}, mã OTP chỉ có hiệu lực trong 5 phút và không được chia sẻ cho bất kỳ ai.</p>";

            try
            {
                await _emailService.SendEmailAsync(user.Email, "SecureHRM - Mã Xác Thực MFA", emailBody);
                await LogLoginAttemptAsync(normalizedUsername, user.Id, true, "PASSWORD_OK_OTP_SENT");
                await LogAuditAsync(user.Username, "LOGIN_PASSWORD_OK", "Đăng nhập bước 1 thành công, đã gửi OTP.");
                return RedirectToAction(nameof(VerifyOTP));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Không gửi được OTP cho người dùng {Username}", user.Username);
                HttpContext.Session.Remove("PendingLoginState");
                HttpContext.Session.Remove("OtpFailedAttempts");
                HttpContext.Session.Remove("OtpLockoutEndUtc");

                ViewBag.Error = "Không thể gửi mã OTP. Vui lòng kiểm tra cấu hình email hệ thống.";
                await LogAuditAsync(user.Username, "MFA_SEND_FAILED", "Không gửi được OTP qua email.");
                return View(model);
            }
        }


        [HttpGet]
        public IActionResult VerifyOTP()
        {
            var pending = GetPendingLoginState();
            if (pending == null)
            {
                return RedirectToAction(nameof(Login));
            }

            ViewBag.OtpExpiresAtUtc = pending.ExpiresAtUtc.ToString("o");

            var otpLockoutValue = HttpContext.Session.GetString("OtpLockoutEndUtc");
            if (!string.IsNullOrEmpty(otpLockoutValue) &&
                DateTime.TryParse(otpLockoutValue, out var otpLockoutEndUtc) &&
                otpLockoutEndUtc > DateTime.UtcNow)
            {
                ViewBag.Error = $"Bạn đã nhập sai OTP quá nhiều lần. Vui lòng thử lại sau {otpLockoutEndUtc.ToLocalTime():HH:mm dd/MM/yyyy}.";
            }

            return View(new VerifyOtpInputModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("otp-policy")]
        public async Task<IActionResult> VerifyOTP(VerifyOtpInputModel model)
        {
            if (!ModelState.IsValid)
            {
                ViewBag.Error = ModelState.Values
                    .SelectMany(v => v.Errors)
                    .FirstOrDefault()?.ErrorMessage;

                return View(model);
            }

            var pending = GetPendingLoginState();
            if (pending == null)
            {
                TempData["Error"] = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";
                return RedirectToAction(nameof(Login));
            }

            var otpLockoutValue = HttpContext.Session.GetString("OtpLockoutEndUtc");
            if (!string.IsNullOrEmpty(otpLockoutValue) &&
                DateTime.TryParse(otpLockoutValue, out var otpLockoutEndUtc) &&
                otpLockoutEndUtc > DateTime.UtcNow)
            {
                ViewBag.Error = $"Bạn đã nhập sai OTP quá nhiều lần. Vui lòng thử lại sau {otpLockoutEndUtc.ToLocalTime():HH:mm dd/MM/yyyy}.";
                await LogAuditAsync(pending.Username, "MFA_LOCKED", "OTP đang trong thời gian lockout.");
                return View(model);
            }

            if (pending.ExpiresAtUtc < DateTime.UtcNow)
            {
                await LogAuditAsync(pending.Username, "MFA_EXPIRED", "OTP đã hết hạn.");
                ClearPendingLoginState();
                HttpContext.Session.Remove("OtpFailedAttempts");
                HttpContext.Session.Remove("OtpLockoutEndUtc");

                TempData["Error"] = "Mã OTP đã hết hạn. Vui lòng đăng nhập lại.";
                return RedirectToAction(nameof(Login));
            }

            if (!PasswordSecurity.VerifyHashedPassword(pending.OtpHash, model.Otp))
            {
                pending.FailedAttempts++;
                SavePendingLoginState(pending);

                var failedOtpAttempts = HttpContext.Session.GetInt32("OtpFailedAttempts") ?? 0;
                failedOtpAttempts++;
                HttpContext.Session.SetInt32("OtpFailedAttempts", failedOtpAttempts);

                await LogAuditAsync(
                    pending.Username,
                    "MFA_FAILED",
                    $"OTP không hợp lệ. Pending failed attempts: {pending.FailedAttempts}, Session failed attempts: {failedOtpAttempts}.");

                if (pending.FailedAttempts >= MaxOtpAttempts || failedOtpAttempts >= MaxOtpAttempts)
                {
                    var lockoutEndUtc = DateTime.UtcNow.AddMinutes(10);
                    HttpContext.Session.SetString("OtpLockoutEndUtc", lockoutEndUtc.ToString("o"));

                    await LogAuditAsync(
                        pending.Username,
                        "MFA_LOCKED",
                        $"Khóa OTP đến {lockoutEndUtc:o} do nhập sai quá {MaxOtpAttempts} lần.");

                    ViewBag.Error = "Bạn đã nhập sai OTP quá nhiều lần. Vui lòng thử lại sau 10 phút.";
                    return View(model);
                }

                ViewBag.Error = $"Mã OTP không hợp lệ. Bạn còn {MaxOtpAttempts - pending.FailedAttempts} lần thử.";
                return View(model);
            }

            var user = await _db.Users
                .Include(u => u.Role)
                .FirstOrDefaultAsync(u => u.Username == pending.Username);

            if (user == null)
            {
                ClearPendingLoginState();
                HttpContext.Session.Remove("OtpFailedAttempts");
                HttpContext.Session.Remove("OtpLockoutEndUtc");

                TempData["Error"] = "Tài khoản không tồn tại.";
                return RedirectToAction(nameof(Login));
            }

            var claims = new List<Claim>
    {
        new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
        new Claim(ClaimTypes.Name, user.Username ?? ""),
        new Claim(ClaimTypes.Role, user.Role?.RoleName ?? "NhanVien"),
        new Claim("FullName", user.FullName ?? ""),
        new Claim("AvatarPath", user.AvatarPath ?? "")
    };

            var identity = new ClaimsIdentity(
                claims,
                CookieAuthenticationDefaults.AuthenticationScheme);

            var principal = new ClaimsPrincipal(identity);

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                principal);

            ClearPendingLoginState();
            HttpContext.Session.Remove("OtpFailedAttempts");
            HttpContext.Session.Remove("OtpLockoutEndUtc");

            await LogLoginAttemptAsync(user.Username, user.Id, true, "LOGIN_SUCCESS");
            await LogAuditAsync(user.Username, "MFA_SUCCESS", "Đăng nhập MFA thành công.");

            return RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Logout()
        {
            await LogAuditAsync(User.Identity?.Name, "LOGOUT", "Người dùng đăng xuất.");
            await HttpContext.SignOutAsync();
            HttpContext.Session.Clear();
            return RedirectToAction(nameof(Login));
        }

        [Authorize]
        [HttpGet]
        public IActionResult VerifySecurity(string? returnUrl = null)
        {
            return RedirectToAction("VerifyPin", "Security", new
            {
                returnUrl = string.IsNullOrWhiteSpace(returnUrl) ? "/Payroll/Index" : returnUrl
            });
        }

        [Authorize]
        [HttpPost]
        public IActionResult VerifySecurity(VerifyPinInputModel model, string? returnUrl = null)
        {
            return RedirectToAction("VerifyPin", "Security", new
            {
                returnUrl = string.IsNullOrWhiteSpace(returnUrl) ? "/Payroll/Index" : returnUrl
            });
        }

        public IActionResult AccessDenied() => View();

        private PendingLoginState? GetPendingLoginState()
        {
            var raw = HttpContext.Session.GetString("PendingLoginState");
            return string.IsNullOrWhiteSpace(raw) ? null : JsonSerializer.Deserialize<PendingLoginState>(raw);
        }

        private void SavePendingLoginState(PendingLoginState state)
        {
            HttpContext.Session.SetString("PendingLoginState", JsonSerializer.Serialize(state));
        }

        private void ClearPendingLoginState()
        {
            HttpContext.Session.Remove("PendingLoginState");
        }

        private async Task<bool> VerifyAndUpgradePasswordAsync(User user, string password)
        {
            if (!string.IsNullOrWhiteSpace(user.PasswordHash) && PasswordSecurity.VerifyHashedPassword(user.PasswordHash, password))
            {
                return true;
            }

            var legacyEncryptedPassword = user.Password;
            var legacyPlainPassword = string.Empty;
            try
            {
                legacyPlainPassword = SecurityGate.TryDecrypt(legacyEncryptedPassword, out var decryptedPassword) ? decryptedPassword : string.Empty;
            }
            catch
            {
                legacyPlainPassword = string.Empty;
            }

            if (legacyPlainPassword == password || legacyEncryptedPassword == password)
            {
                user.PasswordHash = PasswordSecurity.HashPassword(password);
                user.Password = string.Empty;
                await _db.SaveChangesAsync();
                await LogAuditAsync(user.Username, "PASSWORD_HASH_UPGRADE", "Đã nâng cấp mật khẩu cũ sang mật khẩu băm an toàn.");
                return true;
            }

            return false;
        }

        private async Task LogLoginAttemptAsync(string? username, int? userId, bool isSuccess, string action)
        {
            _db.LoginHistories.Add(new LoginHistory
            {
                UserId = userId,
                Username = username,
                IsSuccess = isSuccess,
                IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                UserAgent = Request.Headers.UserAgent.ToString(),
                LoginTime = DateTime.Now
            });

            _db.AuditLogs.Add(new AuditLog
            {
                UserName = username,
                Action = action,
                Details = isSuccess ? "Đăng nhập thành công." : "Đăng nhập thất bại.",
                IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                Timestamp = DateTime.Now
            });

            await _db.SaveChangesAsync();
        }

        private async Task LogAuditAsync(string? username, string action, string detail)
        {
            _db.AuditLogs.Add(new AuditLog
            {
                UserName = username,
                Action = action,
                Details = detail,
                IPAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
                Timestamp = DateTime.Now
            });

            await _db.SaveChangesAsync();
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult TooManyRequests()
        {
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return View();
        }   
    }
}
