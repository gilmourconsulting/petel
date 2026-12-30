namespace PetelAssistants.Api.DTOs.Meitar
{
    public class MeitarGy033ListItemDto
    {
        public int Id { get; set; }
        public int ActiveMatchCount { get; set; }
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public string BeneficiaryCode { get; set; } = string.Empty;
        public DateOnly CalcDate { get; set; }
        public DateOnly? EffectiveDate { get; set; }
        public string? SettlementCode { get; set; }
        public string? CalcCode { get; set; }
        public string? GrantEligibility { get; set; }
        public string? TopicCode { get; set; }
        public string? SubtopicDescription { get; set; }
        public decimal? ReportedPositions { get; set; }
        public decimal? KindergartenTeachersCount { get; set; }
        public decimal? TotalPriorityTeachers { get; set; }
        public decimal? Cost { get; set; }
        public decimal? TotalPositions { get; set; }
        public decimal? PositionsPercentOfek { get; set; }
        public decimal? PositionsPercentNonOfek { get; set; }
        public decimal? OfekSeniority { get; set; }
        public decimal? NonOfekSeniority { get; set; }
        public string? RecoveryDaysProfile { get; set; }
        public decimal? AgeHours { get; set; }
        public string? Rank { get; set; }
        public decimal CalculatedAmount { get; set; }
        public decimal? PreviousCalculatedAmount { get; set; }
        public decimal? CalculatedDifference { get; set; }
    }
}
