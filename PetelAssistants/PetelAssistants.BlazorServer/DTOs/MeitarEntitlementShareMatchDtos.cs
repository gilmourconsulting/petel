namespace PetelAssistants.BlazorServer.DTOs
{
    public class MeitarShareMatchResultDto
    {
        public int MatchedCount { get; set; }
        public int RemovedCount { get; set; }
        public int UnmatchedLineCount { get; set; }
    }

    public class MeitarShareMatchLineDto
    {
        public string Source { get; set; } = string.Empty;
        public int LineId { get; set; }
        public string? TopicCode { get; set; }
        public string? TopicDescription { get; set; }
        public DateOnly? EffectiveDate { get; set; }
        public decimal CalculatedAmount { get; set; }
        public decimal? CalculatedDifference { get; set; }
        /// <summary>Weekly hours of a MUTAVIM row; null when the row has no convertible units.</summary>
        public decimal? LineHours { get; set; }
        public decimal? UnallocatedHours { get; set; }
        public decimal UnallocatedAmount { get; set; }
        public List<MeitarShareMatchItemDto> Items { get; set; } = new();
    }

    public class MeitarShareMatchItemDto
    {
        public int Id { get; set; }
        public string Source { get; set; } = string.Empty;
        public int LineId { get; set; }
        public int EntitlementId { get; set; }
        public int HebrewYearId { get; set; }
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public DateOnly CalcDate { get; set; }
        public DateOnly? EffectiveDate { get; set; }
        public string? TopicCode { get; set; }
        public string? TopicDescription { get; set; }
        public decimal CalculatedAmount { get; set; }
        public decimal? CalculatedDifference { get; set; }
        public string? AssistantTypeName { get; set; }
        public string? EntitlementInstitutionName { get; set; }
        public string? ClassName { get; set; }
        public decimal Hours { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }
        public decimal ShareHours { get; set; }
        public decimal ShareFte { get; set; }
        public decimal ShareAmount { get; set; }
        public decimal AllocatedHours { get; set; }
        public decimal AllocatedFte { get; set; }
        public decimal AllocatedAmount { get; set; }
    }
}
