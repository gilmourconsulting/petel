using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PetelAssistants.Api.Tenancy;

namespace PetelAssistants.Api.Models
{
    [Table("meitar_gy003")]
    public class MeitarGy003 : IEntityScoped
    {
        [Key]
        [Column("id")]
        public int Id { get; set; }

        [Required]
        [Column("entity_id")]
        public int EntityId { get; set; }

        [Required]
        [Column("period_year")]
        public int PeriodYear { get; set; }

        [Required]
        [Column("period_month")]
        public int PeriodMonth { get; set; }

        [Required]
        [Column("beneficiary_code")]
        [MaxLength(50)]
        public string BeneficiaryCode { get; set; } = string.Empty;

        [Required]
        [Column("calc_date")]
        public DateOnly CalcDate { get; set; }

        [Column("effective_date")]
        public DateOnly? EffectiveDate { get; set; }

        [Column("settlement_code")]
        [MaxLength(50)]
        public string? SettlementCode { get; set; }

        [Column("calc_code")]
        [MaxLength(50)]
        public string? CalcCode { get; set; }

        [Column("grant_eligibility")]
        [MaxLength(100)]
        public string? GrantEligibility { get; set; }

        [Column("topic_code")]
        [MaxLength(50)]
        public string? TopicCode { get; set; }

        [Column("subtopic_description")]
        [MaxLength(500)]
        public string? SubtopicDescription { get; set; }

        [Column("children_count")]
        public decimal? ChildrenCount { get; set; }

        [Column("cost")]
        public decimal? Cost { get; set; }

        [Column("percent")]
        public decimal? Percent { get; set; }

        [Column("discount_percent")]
        public decimal? DiscountPercent { get; set; }

        [Column("parent_participation")]
        public decimal? ParentParticipation { get; set; }

        [Column("authority_participation")]
        public decimal? AuthorityParticipation { get; set; }

        [Column("total_positions")]
        public decimal? TotalPositions { get; set; }

        [Column("positions_percent_ofek")]
        public decimal? PositionsPercentOfek { get; set; }

        [Column("positions_percent_non_ofek")]
        public decimal? PositionsPercentNonOfek { get; set; }

        [Column("ofek_seniority")]
        public decimal? OfekSeniority { get; set; }

        [Column("non_ofek_seniority")]
        public decimal? NonOfekSeniority { get; set; }

        [Column("recovery_days_profile")]
        [MaxLength(100)]
        public string? RecoveryDaysProfile { get; set; }

        [Column("age_hours")]
        public decimal? AgeHours { get; set; }

        [Column("rank")]
        [MaxLength(50)]
        public string? Rank { get; set; }

        [Required]
        [Column("calculated_amount")]
        public decimal CalculatedAmount { get; set; }

        [Column("previous_calculated_amount")]
        public decimal? PreviousCalculatedAmount { get; set; }

        [Column("calculated_difference")]
        public decimal? CalculatedDifference { get; set; }

        [Required]
        [Column("process_id")]
        public int ProcessId { get; set; }

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Column("user_id")]
        public int? UserId { get; set; }

        [Column("updated_at")]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        [Column("update_user")]
        public int? UpdateUser { get; set; }

        public virtual MeitarRetrieveProcess? Process { get; set; }
    }
}
