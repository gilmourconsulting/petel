using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using PetelAssistants.Api.Tenancy;

namespace PetelAssistants.Api.Models
{
    public static class InstitutionTypes
    {
        public const string School = "school";
        public const string Kindergarten = "kindergarten";
    }

    public static class SchoolLevels
    {
        public const string Elementary = "elementary";
        public const string Middle = "middle";
        public const string Upper = "upper";

        /// <summary>Legacy value; treat as <see cref="Upper"/> after migration.</summary>
        public const string HighSchool = "high_school";

        /// <summary>Ministry שלב חינוך phrase for elementary (Excel / UI).</summary>
        public const string ElementaryDisplay = "יסודי";

        /// <summary>Ministry שלב חינוך phrase for middle school / חט״ב.</summary>
        public const string MiddleDisplay = "חטיבה";

        /// <summary>Ministry שלב חינוך phrase for upper secondary / חטיבה עליונה.</summary>
        public const string UpperDisplay = "חטיבה עליונה";

        /// <summary>Legacy combined label.</summary>
        public const string HighSchoolDisplay = "חט\"ב + עליונה";

        /// <summary>Ministry שלב חינוך phrase for kindergartens (Excel / UI).</summary>
        public const string KindergartenDisplay = "גן ילדים בלבד";

        public static readonly string[] All =
        [
            Elementary,
            Middle,
            Upper
        ];

        public static string? Normalize(string? schoolLevel)
        {
            if (string.IsNullOrWhiteSpace(schoolLevel))
                return null;

            if (schoolLevel.Equals(Elementary, StringComparison.OrdinalIgnoreCase))
                return Elementary;
            if (schoolLevel.Equals(Middle, StringComparison.OrdinalIgnoreCase))
                return Middle;
            if (schoolLevel.Equals(Upper, StringComparison.OrdinalIgnoreCase)
                || schoolLevel.Equals(HighSchool, StringComparison.OrdinalIgnoreCase))
                return Upper;

            return null;
        }

        /// <summary>
        /// MoE class-help band from Hebrew grade (שכבה): א–ו elementary, ז–ט middle, י–יב upper.
        /// Accepts a grade alone or a class name like ג1 / יא2 (trailing digits stripped).
        /// </summary>
        public static string? FromGradeLayer(string? gradeOrClassName)
        {
            if (string.IsNullOrWhiteSpace(gradeOrClassName))
                return null;

            var grade = gradeOrClassName.Trim();
            while (grade.Length > 0 && char.IsDigit(grade[^1]))
                grade = grade[..^1];
            grade = grade.Trim();
            if (grade.Length == 0)
                return null;

            // Longer grades first (יב / יא before י)
            if (grade is "יב" or "יא" or "י")
                return Upper;
            if (grade is "ז" or "ח" or "ט")
                return Middle;
            if (grade is "א" or "ב" or "ג" or "ד" or "ה" or "ו")
                return Elementary;

            return null;
        }

        public static string GetDisplayName(string? schoolLevel, string? institutionType = null)
        {
            if (string.Equals(institutionType, InstitutionTypes.Kindergarten, StringComparison.OrdinalIgnoreCase))
                return KindergartenDisplay;

            return Normalize(schoolLevel) switch
            {
                Elementary => ElementaryDisplay,
                Middle => MiddleDisplay,
                Upper => UpperDisplay,
                _ => "—"
            };
        }
    }

    [Table("institutions")]
    public class Institution : IEntityScoped
    {
        [Key]
        [Column("id")]
        public int Id { get; set; }

        [Required]
        [Column("entity_id")]
        public int EntityId { get; set; }

        [Required]
        [Column("name")]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        /// <summary>Israeli educational institution code (סמל מוסד).</summary>
        [Column("symbol")]
        [MaxLength(20)]
        public string? Symbol { get; set; }

        [Required]
        [Column("institution_type")]
        [MaxLength(20)]
        public string InstitutionType { get; set; } = string.Empty;

        [Column("school_level")]
        [MaxLength(20)]
        public string? SchoolLevel { get; set; }

        [Column("is_special_education")]
        public bool IsSpecialEducation { get; set; }

        /// <summary>True when the institution is outside the authority (registered for personal entitlements).</summary>
        [Column("is_external")]
        public bool IsExternal { get; set; }

        /// <summary>Locality / council name for external institutions (רשות / ישוב).</summary>
        [Column("locality_name")]
        [MaxLength(200)]
        public string? LocalityName { get; set; }

        [Column("is_active")]
        public bool IsActive { get; set; } = true;

        [Column("created_at")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [Column("user_id")]
        public int? UserId { get; set; }

        [Column("updated_at")]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        [Column("update_user")]
        public int? UpdateUser { get; set; }
    }
}
