using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PetelAssistants.Api.Tenancy;

namespace PetelAssistants.Api.Models
{
    /// <summary>
    /// Link between a MUTAVIM or GY row and an entitlement. Exactly one source id is set.
    /// Share* is the full share of the row; Allocated* is the change since the previous
    /// calculation of the same line and effective month.
    /// </summary>
    [Table("meitar_entitlement_share_matches")]
    public class MeitarEntitlementShareMatch : IEntityScoped
    {
        [Key]
        [Column("id")]
        public int Id { get; set; }

        [Required]
        [Column("entity_id")]
        public int EntityId { get; set; }

        [Column("meitar_mutavim_id")]
        public int? MeitarMutavimId { get; set; }

        [Column("meitar_gy003_id")]
        public int? MeitarGy003Id { get; set; }

        [Column("meitar_gy019_id")]
        public int? MeitarGy019Id { get; set; }

        [Column("meitar_gy033_id")]
        public int? MeitarGy033Id { get; set; }

        [Required]
        [Column("entitlement_id")]
        public int EntitlementId { get; set; }

        [Required]
        [Column("match_process_id")]
        public int MatchProcessId { get; set; }

        [Column("share_hours")]
        public decimal ShareHours { get; set; }

        [Column("share_fte")]
        public decimal ShareFte { get; set; }

        [Column("share_amount")]
        public decimal ShareAmount { get; set; }

        [Column("allocated_hours")]
        public decimal AllocatedHours { get; set; }

        [Column("allocated_fte")]
        public decimal AllocatedFte { get; set; }

        [Column("allocated_amount")]
        public decimal AllocatedAmount { get; set; }

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Column("user_id")]
        public int? UserId { get; set; }

        [Column("updated_at")]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        [Column("update_user")]
        public int? UpdateUser { get; set; }

        public virtual MeitarMutavim? MeitarMutavim { get; set; }
        public virtual MeitarGy003? MeitarGy003 { get; set; }
        public virtual MeitarGy019? MeitarGy019 { get; set; }
        public virtual MeitarGy033? MeitarGy033 { get; set; }
        public virtual Entitlement? Entitlement { get; set; }
        public virtual MeitarEntitlementMatchProcess? MatchProcess { get; set; }
    }
}
