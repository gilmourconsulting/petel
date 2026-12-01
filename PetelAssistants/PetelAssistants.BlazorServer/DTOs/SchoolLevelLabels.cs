namespace PetelAssistants.BlazorServer.DTOs
{
    /// <summary>
    /// Display labels for institution school_level codes (stored as English; shown as ministry שלב חינוך phrases).
    /// </summary>
    public static class SchoolLevelLabels
    {
        public const string Elementary = "elementary";
        public const string Middle = "middle";
        public const string Upper = "upper";
        public const string HighSchool = "high_school"; // legacy
        public const string KindergartenType = "kindergarten";

        public const string ElementaryDisplay = "יסודי";
        public const string MiddleDisplay = "חטיבה";
        public const string UpperDisplay = "חטיבה עליונה";
        public const string HighSchoolDisplay = "חט\"ב + עליונה"; // legacy
        public const string KindergartenDisplay = "גן ילדים בלבד";

        public static string? Normalize(string? schoolLevel)
        {
            if (string.IsNullOrWhiteSpace(schoolLevel))
                return null;
            if (schoolLevel.Equals(Elementary, StringComparison.OrdinalIgnoreCase))
                return Elementary;
            if (schoolLevel.Equals(Middle, StringComparison.OrdinalIgnoreCase))
                return Middle;
            if (schoolLevel.Equals(Upper, StringComparison.OrdinalIgnoreCase)
                || schoolLevel.Equals(HighSchool, StringComparison.OrdinalIgnoreCase))
                return Upper;
            return null;
        }

        public static string GetDisplayName(string? schoolLevel, string? orgUnitType = null)
        {
            if (string.Equals(orgUnitType, KindergartenType, StringComparison.OrdinalIgnoreCase))
                return KindergartenDisplay;

            return Normalize(schoolLevel) switch
            {
                Elementary => ElementaryDisplay,
                Middle => MiddleDisplay,
                Upper => UpperDisplay,
                _ => "—"
            };
        }

        /// <summary>Short table labels: גן / יסודי / חטיבה / עליונה.</summary>
        public static string GetShortDisplayName(string? schoolLevel, string? orgUnitType = null)
        {
            if (string.Equals(orgUnitType, KindergartenType, StringComparison.OrdinalIgnoreCase))
                return "גן";

            return Normalize(schoolLevel) switch
            {
                Elementary => "יסודי",
                Middle => "חטיבה",
                Upper => "עליונה",
                _ => "—"
            };
        }
    }
}
