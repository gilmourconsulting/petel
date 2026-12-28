using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PetelAssistants.Api.Tenancy;

namespace PetelAssistants.Api.Models
{
    [Table("user_screen_prefs")]
    public class UserScreenPref : IEntityScoped
    {
        [Key]
        [Column("id")]
        public int Id { get; set; }

        [Required]
        [Column("entity_id")]
        public int EntityId { get; set; }

        [Required]
        [Column("user_id")]
        public int UserId { get; set; }

        [Required]
        [Column("screen_key")]
        [MaxLength(40)]
        public string ScreenKey { get; set; } = string.Empty;

        [Column("month_year")]
        public int MonthYear { get; set; }

        [Column("month")]
        public int Month { get; set; }

        [Required]
        [Column("series_mode")]
        [MaxLength(20)]
        public string SeriesMode { get; set; } = "monthly";

        [Column("saved_at")]
        public DateTime SavedAt { get; set; } = DateTime.UtcNow;

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Column("updated_at")]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        [Column("update_user")]
        public int? UpdateUser { get; set; }

        public virtual User? User { get; set; }
    }
}
