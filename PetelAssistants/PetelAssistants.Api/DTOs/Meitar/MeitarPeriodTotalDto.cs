namespace PetelAssistants.Api.DTOs.Meitar
{
    public class MeitarPeriodTotalDto
    {
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public int CalcYear { get; set; }
        public int CalcMonth { get; set; }
        public int EffectiveYear { get; set; }
        public int EffectiveMonth { get; set; }
        public int? AssistantTypeId { get; set; }
        public string AssistantTypeName { get; set; } = string.Empty;
        public string? TopicCode { get; set; }
        public string? TopicName { get; set; }
        public int RowCount { get; set; }
        public decimal Amount { get; set; }
        public decimal Hours { get; set; }
        public decimal Fte { get; set; }
        public bool IsInvoiceSnapshot { get; set; }
    }
}
