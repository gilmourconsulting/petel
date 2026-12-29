namespace PetelAssistants.BlazorServer.DTOs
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
        public int HebrewYearId { get; set; }
        public decimal Hours { get; set; }
        public decimal WeeksPerMonth { get; set; }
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
        public decimal Hours { get; set; }
    }
}
