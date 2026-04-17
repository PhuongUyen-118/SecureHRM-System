using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecureHRM.Data;

namespace SecureHRM.Controllers
{
    [Authorize]
    public class NotificationController : Controller
    {
        private readonly AppDbContext _db;

        public NotificationController(AppDbContext db)
        {
            _db = db;
        }

        [HttpGet]
        public async Task<IActionResult> Latest(int? lastSeenId)
        {
            var role = User.Claims.FirstOrDefault(x => x.Type.EndsWith("role"))?.Value;

            var query = _db.Notifications.AsNoTracking()
                .Where(x => x.IsActive && (x.AudienceRole == "All" || x.AudienceRole == role));

            var latest = await query.OrderByDescending(x => x.Id).FirstOrDefaultAsync();
            var unreadCount = await query.CountAsync(x => !lastSeenId.HasValue || x.Id > lastSeenId.Value);

            return Json(new
            {
                hasNew = latest != null && (!lastSeenId.HasValue || latest.Id > lastSeenId.Value),
                unreadCount,
                latest = latest == null ? null : new
                {
                    id = latest.Id,
                    title = latest.Title,
                    message = latest.Message,
                    createdAt = latest.CreatedAt.ToString("dd/MM/yyyy HH:mm"),
                    audienceRole = latest.AudienceRole
                }
            });
        }

        [HttpGet]
        public async Task<IActionResult> List()
        {
            var role = User.Claims.FirstOrDefault(x => x.Type.EndsWith("role"))?.Value;

            var items = await _db.Notifications.AsNoTracking()
                .Where(x => x.IsActive && (x.AudienceRole == "All" || x.AudienceRole == role))
                .OrderByDescending(x => x.CreatedAt)
                .Take(20)
                .Select(x => new
                {
                    x.Id,
                    x.Title,
                    x.Message,
                    createdAt = x.CreatedAt.ToString("dd/MM/yyyy HH:mm")
                })
                .ToListAsync();

            return Json(items);
        }
    }
}