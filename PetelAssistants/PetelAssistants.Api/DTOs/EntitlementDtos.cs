namespace PetelAssistants.Api.DTOs
{
    public class YearDetailDto
    {
        public int Id { get; set; }
        public string YearName { get; set; } = string.Empty;
        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public bool IsCurrent { get; set; }
        public bool IsPrevious { get; set; }
        public bool IsActive { get; set; }
    }

    public class UpdateHebrewYearRequest
    {
        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public bool IsCurrent { get; set; }
        public bool IsPrevious { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public class AssistantTypeDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public int SortOrder { get; set; }
        public bool IsActive { get; set; }
        public string? Level { get; set; }
        public string? LevelDisplayName { get; set; }
        public string? PositionType { get; set; }
        public decimal? PositionHours { get; set; }
        public decimal? MinistryParticipationPct { get; set; }
    }

    public class CreateAssistantTypeRequest
    {
        public string Name { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public int SortOrder { get; set; }
        public string? Level { get; set; }
        public string? PositionType { get; set; }
        public decimal? PositionHours { get; set; }
        public decimal? MinistryParticipationPct { get; set; }
    }

    public class UpdateAssistantTypeRequest
    {
        public string DisplayName { get; set; } = string.Empty;
        public string? Description { get; set; }
        public int SortOrder { get; set; }
        public bool IsActive { get; set; } = true;
        public string? Level { get; set; }
        public string? PositionType { get; set; }
        public decimal? PositionHours { get; set; }
        public decimal? MinistryParticipationPct { get; set; }
    }

    public class OrgUnitDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Symbol { get; set; }
        public string OrgUnitType { get; set; } = string.Empty;
        public string? OrgUnitTypeDescription { get; set; }
        public string? SchoolLevel { get; set; }
        public bool IsSpecialEducation { get; set; }
        public bool IsExternal { get; set; }
        public string? LocalityName { get; set; }
        public bool IsActive { get; set; }
        public decimal SchoolDaysPerWeek { get; set; }
        public decimal WeeklyHours { get; set; }
        public bool HasExtendedSchoolDay { get; set; }
    }

    public class CreateOrgUnitRequest
    {
        public string Name { get; set; } = string.Empty;
        public string? Symbol { get; set; }
        public string OrgUnitType { get; set; } = string.Empty;
        public string? SchoolLevel { get; set; }
        public bool IsSpecialEducation { get; set; }
        public bool IsExternal { get; set; }
        public string? LocalityName { get; set; }
    }

    public class UpdateOrgUnitRequest
    {
        public string Name { get; set; } = string.Empty;
        public string? Symbol { get; set; }
        public string? OrgUnitType { get; set; }
        public string? SchoolLevel { get; set; }
        public bool IsSpecialEducation { get; set; }
        public bool IsExternal { get; set; }
        public string? LocalityName { get; set; }
    }

    public class OrgUnitCopyStatusDto
    {
        public bool CanCopy { get; set; }
        public int? PreviousYearId { get; set; }
        public string? PreviousYearName { get; set; }
        public bool HasRoster { get; set; }
    }

    public class MinistryParticipationOptionDto
    {
        public int Id { get; set; }
        public decimal Percentage { get; set; }
        public int DisplayOrder { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public class AssistantLevelDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public int SortOrder { get; set; }
        public bool IsActive { get; set; }
    }

    public class ClassClassificationDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int? ForeignId { get; set; }
        public int SortOrder { get; set; }
        public bool IsActive { get; set; }
    }

    public class EntitlementAllocationDto
    {
        public int Id { get; set; }
        public int EntitlementId { get; set; }
        public int PersonId { get; set; }
        public string PersonFullName { get; set; } = string.Empty;
        public int HebrewYearId { get; set; }
        public string? HebrewYearName { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }
        public decimal Hours { get; set; }
        public string HoursUnit { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public string? AssistantTypeName { get; set; }
        public string? SchoolName { get; set; }
    }

    public class CreateEntitlementAllocationRequest
    {
        public int PersonId { get; set; }
        public decimal Hours { get; set; }
        public string HoursUnit { get; set; } = string.Empty;
        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
    }

    public class EntitlementListItemDto
    {
        public int Id { get; set; }
        public int MasterEntitlementId { get; set; }
        public int Version { get; set; }
        public int HebrewYearId { get; set; }
        public string HebrewYearName { get; set; } = string.Empty;
        public int AssistantTypeId { get; set; }
        public string AssistantTypeName { get; set; } = string.Empty;
        public string? AssistantTypeLevel { get; set; }
        public string? AssistantTypeCode { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }
        public DateOnly? ApprovalDate { get; set; }
        public decimal Hours { get; set; }
        public string HoursUnit { get; set; } = string.Empty;
        public decimal? PositionPercentage { get; set; }
        public decimal MinistryParticipationPct { get; set; }
        public int? InstitutionId { get; set; }
        public string? SchoolName { get; set; }
        public string? OrgUnitType { get; set; }
        public string? SchoolLevel { get; set; }
        public string? ClassName { get; set; }
        public int? ClassClassificationId { get; set; }
        public string? ClassClassificationName { get; set; }
        // Personal entitlement fields (null for institutional)
        public string? PupilIdNumber { get; set; }
        public string? PupilFirstName { get; set; }
        public string? PupilLastName { get; set; }
        public bool IsCancelled { get; set; }
        public bool IsActive { get; set; }
        public bool IsValid { get; set; } = true;
        public string? InvalidReasons { get; set; }
        public string? InvalidReasonsDisplay { get; set; }
        public string? SourceInstitutionSymbol { get; set; }
        public string? SourceInstitutionName { get; set; }
        public string? SourceCouncilName { get; set; }
        public string? SourceSupportCode { get; set; }
        public bool IsExternalInstitution { get; set; }
        public string? InstitutionLocalityName { get; set; }
        public string? ValidityResolvedReason { get; set; }
        public DateTime? ValidityResolvedAt { get; set; }
        // Allocation status
        public decimal AllocatedHours { get; set; }
        public string AllocationStatus { get; set; } = "none"; // "none" | "partial" | "full"
    }

    public class ResolveEntitlementValidityRequest
    {
        public string Reason { get; set; } = string.Empty;
        public string? PupilIdNumber { get; set; }
        public bool ApproveInvalidPupilId { get; set; }
        public bool ApproveSupportCode { get; set; }
        /// <summary>Link to an existing year-roster institution (mutually exclusive with <see cref="CreateExternalInstitution"/>).</summary>
        public int? InstitutionId { get; set; }
        /// <summary>When true, create an external institution and link it.</summary>
        public bool CreateExternalInstitution { get; set; }
        public string? ExternalInstitutionName { get; set; }
        public string? ExternalInstitutionSymbol { get; set; }
        public string? ExternalLocalityName { get; set; }
        public string? ExternalOrgUnitType { get; set; }
        public string? ExternalSchoolLevel { get; set; }
        public bool ExternalIsSpecialEducation { get; set; }
    }

    public class EntitlementDetailDto : EntitlementListItemDto
    {
    }

    public class CreateEntitlementRequest
    {
        public int HebrewYearId { get; set; }
        public int AssistantTypeId { get; set; }
        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public DateOnly? ApprovalDate { get; set; }
        public decimal Hours { get; set; }
        public string HoursUnit { get; set; } = string.Empty;
        public decimal? PositionPercentage { get; set; }
        public decimal MinistryParticipationPct { get; set; }
        public int? InstitutionId { get; set; }
        public string? ClassName { get; set; }
        public int? ClassClassificationId { get; set; }
        // Personal entitlement fields (required when assistant type level == "personal")
        public string? PupilIdNumber { get; set; }
        public string? PupilFirstName { get; set; }
        public string? PupilLastName { get; set; }
    }

    /// <summary>
    /// Only versionable fields — immutable fields (type, institution, hours, pupil id, class name) cannot change.
    /// </summary>
    public class UpdateEntitlementRequest
    {
        public DateOnly StartDate { get; set; }
        public DateOnly EndDate { get; set; }
        public decimal MinistryParticipationPct { get; set; }
        public int? ClassClassificationId { get; set; }
        public string? PupilFirstName { get; set; }
        public string? PupilLastName { get; set; }
    }

    public class SecondHelpKindergartenStatusDto
    {
        public int InstitutionId { get; set; }
        public string InstitutionName { get; set; } = string.Empty;
        public string? Symbol { get; set; }
        public bool HasEntitlement { get; set; }
        public int? EntitlementId { get; set; }
        public bool HasActiveAllocation { get; set; }
    }

    public class ApplySecondHelpEntitlementsRequest
    {
        public int YearId { get; set; }
        public List<int> AddInstitutionIds { get; set; } = new();
        public List<int> CancelEntitlementIds { get; set; } = new();
    }

    public class ApplySecondHelpEntitlementsResultDto
    {
        public int AddedCount { get; set; }
        public int CancelledCount { get; set; }
        public int SkippedCount { get; set; }
        public List<string> Errors { get; set; } = new();
    }

    public class KindergardenHelpKindergartenStatusDto
    {
        public int InstitutionId { get; set; }
        public string InstitutionName { get; set; } = string.Empty;
        public string? Symbol { get; set; }
        /// <summary>null = without; 50 or 100 when entitled.</summary>
        public decimal? PositionPercentage { get; set; }
        public int? EntitlementId { get; set; }
        public bool HasActiveAllocation { get; set; }
    }

    public class ApplyKindergardenHelpEntitlementsRequest
    {
        public int YearId { get; set; }
        public List<int> Set50InstitutionIds { get; set; } = new();
        public List<int> Set100InstitutionIds { get; set; } = new();
        public List<int> CancelEntitlementIds { get; set; } = new();
    }

    public class ApplyKindergardenHelpEntitlementsResultDto
    {
        public int AddedCount { get; set; }
        public int UpdatedCount { get; set; }
        public int CancelledCount { get; set; }
        public int SkippedCount { get; set; }
        public List<string> Errors { get; set; } = new();
    }

    public class KindergardenTeacherStatusDto
    {
        public int KindergartenCount { get; set; }
        public int EntitlementCount { get; set; }
        public bool HasDiscrepancy { get; set; }
        public int MissingCount { get; set; }
        public int ExtraCount { get; set; }
    }

    public class SyncKindergardenTeacherEntitlementsRequest
    {
        public int YearId { get; set; }
    }

    public class SyncKindergardenTeacherEntitlementsResultDto
    {
        public int AddedCount { get; set; }
        public int CancelledCount { get; set; }
        public int SkippedCount { get; set; }
        public List<string> Errors { get; set; } = new();
    }
}
