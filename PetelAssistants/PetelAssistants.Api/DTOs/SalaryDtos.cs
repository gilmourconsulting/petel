namespace PetelAssistants.Api.DTOs
{
    public class SalaryListItemDto
    {
        public int Id { get; set; }
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public string NationalId { get; set; } = string.Empty;
        public string DepartmentId { get; set; } = string.Empty;
        public string? DepartmentName { get; set; }
        public decimal PositionPercentage { get; set; }
        public decimal TotalSalary { get; set; }
        public int? MatchedPersonId { get; set; }
        public string? MatchedPersonName { get; set; }
        public bool HasAllocationForPeriod { get; set; }
        public bool HasIdWarning { get; set; }
        public int ProcessId { get; set; }
    }

    public class SalaryRecheckResult
    {
        public int NewlyMatchedPersons { get; set; }
        public int AllocationsAdded { get; set; }
        public int AllocationsRemoved { get; set; }
    }

    public class SalaryMonthTotalDto
    {
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public decimal TotalSalary { get; set; }
        public int RowCount { get; set; }
    }

    public class DevAutoAllocatePreviewDto
    {
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public int TotalUnallocatedPayments { get; set; }
        public int TotalEligiblePayments { get; set; }
        public int TotalCandidateEntitlements { get; set; }
        public int Pass1Count { get; set; }
        public int Pass2Count { get; set; }
        public int Pass3Count { get; set; }
        public int TotalPlannedAllocations { get; set; }
        public int UnmatchedCount { get; set; }
        public int SkippedCount { get; set; }
        public List<DevAutoAllocateMatchItemDto> PlannedMatches { get; set; } = new();
        public List<DevAutoAllocateSkippedItemDto> SkippedItems { get; set; } = new();
    }

    public class DevAutoAllocateMatchItemDto
    {
        public int Pass { get; set; }
        public string PassLabel { get; set; } = string.Empty;
        public int SalaryId { get; set; }
        public int PersonId { get; set; }
        public string NationalId { get; set; } = string.Empty;
        public string PersonName { get; set; } = string.Empty;
        public string DepartmentId { get; set; } = string.Empty;
        public string? DepartmentName { get; set; }
        public int AssistantTypeId { get; set; }
        public string AssistantTypeName { get; set; } = string.Empty;
        public bool IsPercentageBased { get; set; }
        public decimal PaidPositionPercentage { get; set; }
        public decimal? PaidHours { get; set; }
        public int EntitlementId { get; set; }
        public string? InstitutionName { get; set; }
        public string? ClassName { get; set; }
        public string? PupilName { get; set; }
        public DateOnly EntitlementStartDate { get; set; }
        public DateOnly EntitlementEndDate { get; set; }
        public decimal EntitlementHours { get; set; }
        public string EntitlementHoursUnit { get; set; } = string.Empty;
        public decimal? EntitlementPositionPercentage { get; set; }
        public decimal AllocatedHours { get; set; }
    }

    public class DevAutoAllocateSkippedItemDto
    {
        public int SalaryId { get; set; }
        public int PersonId { get; set; }
        public string NationalId { get; set; } = string.Empty;
        public string PersonName { get; set; } = string.Empty;
        public string DepartmentId { get; set; } = string.Empty;
        public string? DepartmentName { get; set; }
        public int? AssistantTypeId { get; set; }
        public string? AssistantTypeName { get; set; }
        public decimal PaidPositionPercentage { get; set; }
        public decimal? PaidHours { get; set; }
        public string ReasonCode { get; set; } = string.Empty;
        public string ReasonMessage { get; set; } = string.Empty;
    }

    public class DevAutoAllocateApplyResultDto
    {
        public int CreatedAllocationsCount { get; set; }
        public int Pass1Count { get; set; }
        public int Pass2Count { get; set; }
        public int Pass3Count { get; set; }
        public int UnmatchedCount { get; set; }
        public int SkippedCount { get; set; }
        public SalaryRecheckResult Recheck { get; set; } = new();
        public List<DevAutoAllocateMatchItemDto> PlannedMatches { get; set; } = new();
        public List<DevAutoAllocateSkippedItemDto> SkippedItems { get; set; } = new();
    }
}
