using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PetelAssistants.Api.Models
{
    [Table("approval_type_wordings")]
    public class ApprovalTypeWording
    {
        [Key]
        [Column("id")]
        public int Id { get; set; }

        [Required]
        [Column("wording")]
        [MaxLength(200)]
        public string Wording { get; set; } = string.Empty;

        [Required]
        [Column("match_mode")]
        [MaxLength(20)]
        public string MatchMode { get; set; } = "contains";

        [Required]
        [Column("assistant_type_id")]
        public int AssistantTypeId { get; set; }

        [Column("is_cancellation")]
        public bool IsCancellation { get; set; }

        /// <summary>JSON array of system field keys, e.g. ["pupil_id_number","hours"].</summary>
        [Required]
        [Column("required_fields")]
        public string RequiredFields { get; set; } = "[]";

        [Column("excel_label")]
        [MaxLength(150)]
        public string? ExcelLabel { get; set; }

        [Column("sort_order")]
        public int SortOrder { get; set; } = 100;

        [Column("is_active")]
        public bool IsActive { get; set; } = true;

        [ForeignKey(nameof(AssistantTypeId))]
        public AssistantType? AssistantType { get; set; }
    }
}
