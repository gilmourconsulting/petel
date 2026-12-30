namespace PetelAssistants.Api.DTOs.Meitar
{
    public class MeitarGy019ListItemDto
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
        public decimal? DeviationChildren { get; set; }
        public decimal? MandatoryChildrenCount { get; set; }
        public decimal? MandatoryKindergartenPositions { get; set; }
        public decimal? Cost { get; set; }
        public decimal CalculatedAmount { get; set; }
        public decimal? PreviousCalculatedAmount { get; set; }
        public decimal? CalculatedDifference { get; set; }
    }
}
