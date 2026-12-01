namespace PetelAssistants.Api.DTOs
{
    public class ClassAssistantExpandedRow
    {
        public int SourceRowNumber { get; set; }
        public string InstitutionSymbol { get; set; } = string.Empty;
        public string InstitutionName { get; set; } = string.Empty;
        public string GradeLayer { get; set; } = string.Empty;
        public string ClassName { get; set; } = string.Empty;
        public string ClassTypeName { get; set; } = string.Empty;
        public int? ClassClassificationId { get; set; }
        public decimal WeeklyHours { get; set; }
        public decimal? MinistryParticipationPct { get; set; }
        public bool ParseError { get; set; }
        public string? ParseErrorMessage { get; set; }
    }

    public class ClassAssistantPreviewInstitute
    {
        public string Symbol { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int ClassRowCount { get; set; }
        public int ExpandedEntitlementCount { get; set; }
        public decimal ApprovedHours { get; set; }
    }

    public class ClassAssistantFilePreviewResult
    {
        public int InstituteCount { get; set; }
        public int ClassRowCount { get; set; }
        public int ExpandedEntitlementCount { get; set; }
        public List<ClassAssistantPreviewInstitute> Institutes { get; set; } = new();
        public List<ClassAssistantExpandedRow> SampleRows { get; set; } = new();
        public List<string> ParseErrors { get; set; } = new();
    }

    public class ClassAssistantFileProcessingResult
    {
        public int ProcessId { get; set; }
        public int Created { get; set; }
        public int Versioned { get; set; }
        public int Skipped { get; set; }
        public int Errors { get; set; }
        public int Invalid { get; set; }
        public List<string> ErrorList { get; set; } = new();
        public List<string> InvalidList { get; set; } = new();
        public List<EntitlementOrphanDto> Orphans { get; set; } = new();
    }

    public class ClassAssistantFilePreviewRequest
    {
        public IFormFile File { get; set; } = null!;
        public int YearId { get; set; }
    }

    public class ClassAssistantFileUploadRequest
    {
        public IFormFile File { get; set; } = null!;
        public int YearId { get; set; }
    }

    public class ClassAssistantCancelOrphansRequest
    {
        public int YearId { get; set; }
        public List<int> EntitlementIds { get; set; } = new();
    }
}
