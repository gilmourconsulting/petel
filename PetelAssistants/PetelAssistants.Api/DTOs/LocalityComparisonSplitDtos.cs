namespace PetelAssistants.Api.DTOs
{
    public class LocalityComparisonSplitDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string DepartmentId { get; set; } = string.Empty;
        public string InstitutionSymbol { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }

    public class SaveLocalityComparisonSplitRequest
    {
        public string Name { get; set; } = string.Empty;
        public string DepartmentId { get; set; } = string.Empty;
        public string InstitutionSymbol { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    public class LocalitySplitTypeAmountDto
    {
        public int? AssistantTypeId { get; set; }
        public decimal Amount { get; set; }
        public decimal Fte { get; set; }
        public decimal Hours { get; set; }
        public int RowCount { get; set; }
    }

    public class LocalitySplitTopicAmountDto
    {
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public int CalcYear { get; set; }
        public int CalcMonth { get; set; }
        public int? AssistantTypeId { get; set; }
        public string? TopicCode { get; set; }
        public decimal Amount { get; set; }
        public decimal Fte { get; set; }
        public decimal Hours { get; set; }
        public int RowCount { get; set; }
    }

    public class LocalitySplitHubTotalDto
    {
        public int SplitId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string DepartmentId { get; set; } = string.Empty;
        public string InstitutionSymbol { get; set; } = string.Empty;
        public int? SalaryAssistantTypeId { get; set; }
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public decimal SalaryAmount { get; set; }
        public decimal SalaryFte { get; set; }
        public decimal SalaryHours { get; set; }
        public int SalaryRowCount { get; set; }
        public decimal MeitarAmount { get; set; }
        public decimal MeitarFte { get; set; }
        public decimal MeitarHours { get; set; }
        public int MeitarRowCount { get; set; }
        public decimal BudgetAmount { get; set; }
        public decimal BudgetFte { get; set; }
        public decimal BudgetHours { get; set; }
        public List<LocalitySplitTypeAmountDto> SalaryByType { get; set; } = new();
        public List<LocalitySplitTypeAmountDto> MeitarByType { get; set; } = new();
        public List<LocalitySplitTypeAmountDto> BudgetByType { get; set; } = new();
        public List<LocalitySplitTopicAmountDto> MeitarTopics { get; set; } = new();
    }
}
