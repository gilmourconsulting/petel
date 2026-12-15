using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PetelAssistants.Api.Tenancy;

namespace PetelAssistants.Api.Models
{
    public static class DataMismatchSources
    {
        public const string Salary = "salary";
        public const string Mucarim = "mucarim";
    }

    public static class DataMismatchCheckCodes
    {
        public const string UnitsMismatch = "units_mismatch";
    }

    public static class DataMismatchStatusCodes
    {
        public const string New = "new";
        public const string Approved = "approved";
        public const string Settled = "settled";
        public const string Note = "note";
        public const string Void = "void";
    }

    [Table("data_mismatches")]
    public class DataMismatch : IEntityScoped
    {
        [Key]
        [Column("id")]
        public int Id { get; set; }

        [Required]
        [Column("entity_id")]
        public int EntityId { get; set; }

        [Required]
        [Column("source")]
        [MaxLength(30)]
        public string Source { get; set; } = string.Empty;

        [Required]
        [Column("check_code")]
        [MaxLength(50)]
        public string CheckCode { get; set; } = string.Empty;

        [Required]
        [Column("message")]
        [MaxLength(500)]
        public string Message { get; set; } = string.Empty;

        [Required]
        [Column("period_year")]
        public int PeriodYear { get; set; }

        [Required]
        [Column("period_month")]
        public int PeriodMonth { get; set; }

        [Column("actual_value")]
        public decimal? ActualValue { get; set; }

        [Column("expected_value")]
        public decimal? ExpectedValue { get; set; }

        [Column("is_current")]
        public bool IsCurrent { get; set; } = true;

        [Required]
        [Column("status_id")]
        public int StatusId { get; set; }

        [Column("notes")]
        public string? Notes { get; set; }

        [Column("salary_id")]
        public int? SalaryId { get; set; }

        [Column("salary_process_id")]
        public int? SalaryProcessId { get; set; }

        [Column("meitar_mucarim_id")]
        public int? MeitarMucarimId { get; set; }

        [Column("match_process_id")]
        public int? MatchProcessId { get; set; }

        [Column("national_id")]
        [MaxLength(500)]
        public string? NationalId { get; set; }

        [Column("department_id")]
        [MaxLength(50)]
        public string? DepartmentId { get; set; }

        [Column("department_name")]
        [MaxLength(200)]
        public string? DepartmentName { get; set; }

        [Column("position_percentage")]
        public decimal? PositionPercentage { get; set; }

        [Column("total_salary")]
        public decimal? TotalSalary { get; set; }

        [Column("matched_person_id")]
        public int? MatchedPersonId { get; set; }

        [Column("matched_allocation_id")]
        public int? MatchedAllocationId { get; set; }

        [Column("mapped_assistant_type_id")]
        public int? MappedAssistantTypeId { get; set; }

        [Column("allocation_assistant_type_id")]
        public int? AllocationAssistantTypeId { get; set; }

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Column("user_id")]
        public int? UserId { get; set; }

        [Column("updated_at")]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        [Column("update_user")]
        public int? UpdateUser { get; set; }

        public virtual Salary? Salary { get; set; }
        public virtual SalaryUploadProcess? SalaryProcess { get; set; }
        public virtual MeitarMucarim? MeitarMucarim { get; set; }
        public virtual MeitarEntitlementMatchProcess? MatchProcess { get; set; }
        public virtual Person? MatchedPerson { get; set; }
        public virtual EntitlementAllocation? MatchedAllocation { get; set; }
    }
}
