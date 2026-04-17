using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SecureHRM.Filters
{
    public class ZeroTrustAuth : ActionFilterAttribute
    {
        public override void OnActionExecuting(ActionExecutingContext context)
        {
            var verified = context.HttpContext.Session.GetString("ZeroTrust_Session");
            var expiresAt = context.HttpContext.Session.GetString("ZeroTrust_Session_ExpiresAtUtc");

            if (verified != "Verified" ||
                !DateTime.TryParse(expiresAt, out var expiryUtc) ||
                expiryUtc <= DateTime.UtcNow)
            {
                var returnUrl = context.HttpContext.Request.Path + context.HttpContext.Request.QueryString;
                context.Result = new RedirectToActionResult("VerifyPin", "Security", new { returnUrl });
            }

            base.OnActionExecuting(context);
        }
    }
}
