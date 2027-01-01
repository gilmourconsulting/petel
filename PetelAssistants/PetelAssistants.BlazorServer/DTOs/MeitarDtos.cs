namespace PetelAssistants.BlazorServer.DTOs
{
    public class MeitarMutavimListItemDto
    {
        public int Id { get; set; }
        public int ActiveMatchCount { get; set; }
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public string BeneficiaryCode { get; set; } = string.Empty;
        public DateOnly CalcDate { get; set; }
        public DateOnly? EffectiveDate { get; set; }
        public string? TopicCode { get; set; }
        public string? TopicDescription { get; set; }
        public decimal? UnitCount { get; set; }
        public decimal? Cost { get; set; }
        public decimal? ParticipationPercent { get; set; }
        public decimal CalculatedAmount { get; set; }
        public decimal? PreviousCalculatedAmount { get; set; }
        public decimal? CalculatedDifference { get; set; }
    }

    public class MeitarMucarimListItemDto
    {
        public int Id { get; set; }
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public string BeneficiaryCode { get; set; } = string.Empty;
        public DateOnly CalcDate { get; set; }
        public DateOnly? EffectiveDate { get; set; }
        public string? InstitutionCode { get; set; }
        public string? InstitutionName { get; set; }
        public string? TopicCode { get; set; }
        public string? TopicDescription { get; set; }
        public string? Status { get; set; }
        public decimal? UnitCount { get; set; }
        public decimal? Percent { get; set; }
        public decimal? Cost { get; set; }
        public decimal CalculatedAmount { get; set; }
        public decimal? PreviousCalculatedAmount { get; set; }
        public decimal? CalculatedDifference { get; set; }
        public string? UnitDescription { get; set; }
        public int ActiveMatchCount { get; set; }
        public int? MismatchId { get; set; }
        public string? MismatchStatusCode { get; set; }
        public string? MismatchMessage { get; set; }
        public decimal? MismatchExpectedUnits { get; set; }
    }

    public class MeitarMucarimEntitlementMatchResultDto
    {
        public int ProcessId { get; set; }
        public int DisabledCount { get; set; }
        public int MatchedCount { get; set; }
        public int UnmatchedLineCount { get; set; }
        public int NewMismatchCount { get; set; }
        public int VoidedMismatchCount { get; set; }
    }

    public class DataMismatchApprovalDto
    {
        public int Id { get; set; }
        public string StatusCode { get; set; } = string.Empty;
    }

    public class MeitarMucarimEntitlementMatchListItemDto
    {
        public int Id { get; set; }
        public int MeitarMucarimId { get; set; }
        public int EntitlementId { get; set; }
        public int HebrewYearId { get; set; }
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public DateOnly? EffectiveDate { get; set; }
        public string? TopicCode { get; set; }
        public string? TopicDescription { get; set; }
        public string? InstitutionCode { get; set; }
        public string? InstitutionName { get; set; }
        public decimal CalculatedAmount { get; set; }
        public decimal? CalculatedDifference { get; set; }
        public decimal? UnitCount { get; set; }
        public int AssistantTypeId { get; set; }
        public string? AssistantTypeName { get; set; }
        public string? EntitlementInstitutionName { get; set; }
        public string? ClassName { get; set; }
        public decimal Hours { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }
    }

    public class MeitarSharatimListItemDto
    {
        public int Id { get; set; }
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public DateOnly CalcDate { get; set; }
        public DateOnly EffectiveDate { get; set; }
        public string? InstitutionCode { get; set; }
        public string? InstitutionName { get; set; }
        public string? TopicCode { get; set; }
        public int ClassCount { get; set; }
    }

    public class MeitarCheshbonitListItemDto
    {
        public int Id { get; set; }
        public int PeriodYear { get; set; }
        public int PeriodMonth { get; set; }
        public string BeneficiaryCode { get; set; } = string.Empty;
        public DateOnly CalcDate { get; set; }
        public DateOnly? EffectiveDate { get; set; }
        public string? AccountingUnit { get; set; }
        public string? TopicCode { get; set; }
        public string? TopicDescription { get; set; }
        public decimal? TotalDue { get; set; }
        public decimal? PaidAmount { get; set; }
        public decimal? PaymentDifference { get; set; }
        public decimal? DebtBalance { get; set; }
        public decimal? MonthlyExecutionBalance { get; set; }
        public string? Notes { get; set; }
    }

    public class MeitarGy003ListItemDto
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
        public decimal? ChildrenCount { get; set; }
        public decimal? Cost { get; set; }
        public decimal? Percent { get; set; }
        public decimal? DiscountPercent { get; set; }
        public decimal? ParentParticipation { get; set; }
        public decimal? AuthorityParticipation { get; set; }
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

    public class UnmappedMeitarTopicDto
    {
        public string? TopicCode { get; set; }
        public string? TopicDescription { get; set; }
        public int RowCount { get; set; }
        public decimal TotalAmount { get; set; }
    }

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
