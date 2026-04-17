using System.Text.RegularExpressions;

namespace SecureHRM.Helpers
{
    public static class InputValidationHelper
    {
        private static readonly Regex DangerousPattern = new Regex(
            @"<\s*script|javascript:|on\w+\s*=|<\s*iframe|<\s*img|<\s*svg|<\s*object|<\s*embed|<\s*link|<\s*meta",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool ContainsDangerousHtml(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return false;

            return DangerousPattern.IsMatch(input);
        }
    }
}
