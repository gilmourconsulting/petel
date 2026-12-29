namespace PetelAssistants.Api.Helpers
{
    public static class MeitarUnitTypeHelper
    {
        public const string Position = "position";
        public const string WeeklyHours = "weekly_hours";
        public const string Hours = "hours";

        public static bool TryNormalize(string? value, out string? normalized, out string? error)
        {
            normalized = null;
            error = null;

            if (string.IsNullOrWhiteSpace(value))
                return true;

            var n = value.Trim().ToLowerInvariant();
            if (n is Position or WeeklyHours or Hours)
            {
                normalized = n;
                return true;
            }

            error = "סוג יחידה חייב להיות position, weekly_hours או hours";
            return false;
        }

        public static decimal ToFte(
            decimal unitCount,
            string? unitType,
            decimal fullPositionHours,
            decimal weeksPerMonth)
        {
            if (unitCount == 0m || string.IsNullOrWhiteSpace(unitType))
                return 0m;

            if (fullPositionHours <= 0m)
                fullPositionHours = 42.5m;
            if (weeksPerMonth <= 0m)
                weeksPerMonth = 4m;

            return unitType.Trim().ToLowerInvariant() switch
            {
                Position => unitCount,
                WeeklyHours => unitCount / fullPositionHours,
                Hours => unitCount / (fullPositionHours * weeksPerMonth),
                _ => 0m
            };
        }

        /// <summary>
        /// Converts Meitar מספר יחידות to weekly hours. Monthly <c>hours</c> units
        /// are divided by weeks per month; weekly hours are never multiplied up.
        /// </summary>
        public static decimal ToWeeklyHours(
            decimal unitCount,
            string? unitType,
            decimal fullPositionHours,
            decimal weeksPerMonth)
        {
            if (unitCount == 0m || string.IsNullOrWhiteSpace(unitType))
                return 0m;

            if (fullPositionHours <= 0m)
                fullPositionHours = 42.5m;
            if (weeksPerMonth <= 0m)
                weeksPerMonth = 4m;

            return unitType.Trim().ToLowerInvariant() switch
            {
                Position => unitCount * fullPositionHours,
                WeeklyHours => unitCount,
                Hours => unitCount / weeksPerMonth,
                _ => 0m
            };
        }
    }
}
