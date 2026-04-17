namespace SecureHRM.Middleware
{
    public class XssMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<XssMiddleware> _logger;

        public XssMiddleware(RequestDelegate next, ILogger<XssMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task Invoke(HttpContext context)
        {
            if (context.Request.QueryString.HasValue)
            {
                var urlDecoded = System.Net.WebUtility.UrlDecode(context.Request.QueryString.Value);
                if (!string.IsNullOrWhiteSpace(urlDecoded) &&
                    (urlDecoded.Contains("<script", StringComparison.OrdinalIgnoreCase) ||
                     urlDecoded.Contains("javascript:", StringComparison.OrdinalIgnoreCase)))
                {
                    _logger.LogWarning("Potential XSS pattern detected in query string from {IP}.", context.Connection.RemoteIpAddress?.ToString());
                    context.Items["PotentialXssDetected"] = "query";
                }
            }

            if (context.Request.HasFormContentType)
            {
                var form = await context.Request.ReadFormAsync();
                foreach (var key in form.Keys)
                {
                    var value = form[key].ToString();
                    if (!string.IsNullOrWhiteSpace(value) &&
                        (value.Contains("<script", StringComparison.OrdinalIgnoreCase) ||
                         value.Contains("javascript:", StringComparison.OrdinalIgnoreCase)))
                    {
                        _logger.LogWarning("Potential XSS pattern detected in form field {Field} from {IP}.", key, context.Connection.RemoteIpAddress?.ToString());
                        context.Items["PotentialXssDetected"] = key;
                        break;
                    }
                }
            }

            await _next(context);
        }
    }
}
