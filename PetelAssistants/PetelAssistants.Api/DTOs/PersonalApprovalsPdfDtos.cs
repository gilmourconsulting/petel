namespace PetelAssistants.Api.DTOs
{
    public static class ApprovalKinds
    {
        public const string StudentHelp = "student_help";
        public const string SchoolHelp = "school_help";

        public const string StudentHelpLabel = "סייעת תלמיד אישית";
        public const string SchoolHelpLabel = "סייעת תגבור מוסדית";

        public static string ToLabel(string? kind) =>
            string.Equals(kind, SchoolHelp, StringComparison.OrdinalIgnoreCase)
                ? SchoolHelpLabel
                : StudentHelpLabel;

        public static string FromLabelOrName(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return StudentHelp;

            var t = raw.Trim();
            if (t.Contains("תגבור", StringComparison.Ordinal) ||
                t.Contains("מוסד", StringComparison.Ordinal) ||
                string.Equals(t, SchoolHelp, StringComparison.OrdinalIgnoreCase))
                return SchoolHelp;

            return StudentHelp;
        }
    }

    public static class ApprovalStatuses
    {
        public const string Active = "אישור";
        public const string Cancelled = "ביטול";

        public static bool IsCancellation(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return false;
            var t = raw.Trim();
            return t.Contains("ביטול", StringComparison.Ordinal) ||
                   t.Contains("בוטל", StringComparison.Ordinal) ||
                   string.Equals(t, "cancel", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(t, "cancelled", StringComparison.OrdinalIgnoreCase);
        }
    }

    public class PersonalApprovalRow
    {
        public int PageNumber { get; set; }
        /// <summary><see cref="ApprovalKinds.StudentHelp"/> or <see cref="ApprovalKinds.SchoolHelp"/>.</summary>
        public string ApprovalKind { get; set; } = ApprovalKinds.StudentHelp;
        /// <summary><see cref="ApprovalStatuses.Active"/> or <see cref="ApprovalStatuses.Cancelled"/>.</summary>
        public string ApprovalStatus { get; set; } = ApprovalStatuses.Active;
        public string? ApprovalDate { get; set; }
        public string? CouncilName { get; set; }
        public string? CouncilSymbol { get; set; }
        public string? StudentFirstName { get; set; }
        public string? StudentLastName { get; set; }
        public string? StudentId { get; set; }
        public string? SupportCode { get; set; }
        public string? Framework { get; set; }
        public string? InstitutionName { get; set; }
        public string? InstitutionSymbol { get; set; }
        public string? Hours { get; set; }
        public string? StartDate { get; set; }
        public string? EndDate { get; set; }
        public decimal? ParticipationPct { get; set; }
        public string? Error { get; set; }
    }

    public class PersonalApprovalsPdfConvertResult
    {
        public bool Success { get; set; }
        public string? Message { get; set; }
        public string? FileName { get; set; }
        public string? ContentBase64 { get; set; }
        public int RowCount { get; set; }
        public int ErrorCount { get; set; }
        public List<string> Errors { get; set; } = new();
    }
}
