using System.ComponentModel.DataAnnotations;

namespace PetelAssistants.Api.DTOs
{
    public class FullPositionHoursDto
    {
        public int Id { get; set; }
        public int HebrewYearId { get; set; }
        public decimal Hours { get; set; }
        public decimal WeeksPerMonth { get; set; }
        public decimal KindergardenHelpSixDayExtraPct { get; set; }
    }

    public class UpsertFullPositionHoursRequest
    {
        [Required]
        [Range(1, int.MaxValue)]
        public int HebrewYearId { get; set; }

        [Range(0.01, double.MaxValue)]
        public decimal Hours { get; set; }

        [Range(0.01, double.MaxValue)]
        public decimal WeeksPerMonth { get; set; }

        [Range(0, double.MaxValue)]
        public decimal KindergardenHelpSixDayExtraPct { get; set; }
    }

    public class ResolvedFullPositionHoursDto
    {
        public int HebrewYearId { get; set; }
        public decimal SharedHours { get; set; }
        public decimal? OverrideHours { get; set; }
        public decimal Hours { get; set; }
        public decimal WeeksPerMonth { get; set; }
        public decimal KindergardenHelpSixDayExtraPct { get; set; }
    }

    public class UpsertEntityFullPositionHoursRequest
    {
        [Range(0.01, double.MaxValue)]
        public decimal Hours { get; set; }
    }
}
