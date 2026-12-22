namespace PetelAssistants.Api.Helpers
{
    public static class KindergardenHelpFteHelper
    {
        public const decimal DefaultSixDayExtraPct = 17.85m;
        public const decimal FiveDayFte = 1m;

        public static decimal SixDayFte(decimal extraPct) =>
            Math.Round(1m + extraPct / 100m, 4, MidpointRounding.AwayFromZero);

        public static bool TryResolveFte(
            decimal schoolDaysPerWeek,
            decimal extraPct,
            out decimal fte,
            out string? error)
        {
            if (schoolDaysPerWeek == 5m)
            {
                fte = FiveDayFte;
                error = null;
                return true;
            }

            if (schoolDaysPerWeek == 6m)
            {
                fte = SixDayFte(extraPct);
                error = null;
                return true;
            }

            fte = 0m;
            error = "ימי לימוד בשבוע לעוזרת גננת חייבים להיות 5 או 6";
            return false;
        }

        public static decimal HoursFromFte(decimal fte, decimal fullPositionHours) =>
            Math.Round(fte * fullPositionHours, 2, MidpointRounding.AwayFromZero);

        public static string NormalizeSymbol(string symbol)
        {
            var trimmed = symbol.Trim();
            if (trimmed.EndsWith(".0", StringComparison.Ordinal) &&
                trimmed.Length > 2 &&
                trimmed[..^2].All(char.IsDigit))
                trimmed = trimmed[..^2];
            return trimmed;
        }
    }
}
