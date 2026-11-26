namespace PetelAssistants.Api.Helpers
{
    public static class PositionTypeHelper
    {
        public const string Weekly = "weekly";
        public const string Monthly = "monthly";
        public const string Daily = "daily";
        public const string Percentage = "percentage";

        public static bool IsPercentage(string? value)
            => string.Equals(value, Percentage, StringComparison.OrdinalIgnoreCase);

        public static bool IsHoursBased(string? value)
            => string.Equals(value, Weekly, StringComparison.OrdinalIgnoreCase)
               || string.Equals(value, Monthly, StringComparison.OrdinalIgnoreCase)
               || string.Equals(value, Daily, StringComparison.OrdinalIgnoreCase);

        public static bool TryNormalize(string? value, out string? normalized, out string? error)
        {
            normalized = null;
            error = null;

            if (string.IsNullOrWhiteSpace(value))
                return true;

            var n = value.Trim().ToLowerInvariant();
            if (n is Weekly or Monthly or Daily or Percentage)
            {
                normalized = n;
                return true;
            }

            error = "סוג משרה חייב להיות weekly, monthly, daily או percentage";
            return false;
        }

        public static string ToHebrew(string? value) => value switch
        {
            Weekly => "שבועי",
            Monthly => "חודשי",
            Daily => "יומי",
            Percentage => "אחוז משרה",
            _ => "—"
        };
    }
}
