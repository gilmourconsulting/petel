using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.Helpers;

namespace PetelAssistants.Api.Services
{
    public sealed record YearHoursParams(
        decimal Hours,
        decimal WeeksPerMonth,
        decimal KindergardenHelpSixDayExtraPct);

    public sealed class ResolvedFullPositionHours
    {
        public int HebrewYearId { get; init; }
        public decimal SharedHours { get; init; }
        public decimal? OverrideHours { get; init; }
        public decimal Hours { get; init; }
        public decimal WeeksPerMonth { get; init; }
        public decimal KindergardenHelpSixDayExtraPct { get; init; }
    }

    /// <summary>
    /// Effective weekly full-position hours: municipality override, else shared year value, else 42.5.
    /// Weeks per month and kindergarten extra percent stay on the shared year row.
    /// </summary>
    public class FullPositionHoursResolver
    {
        public const decimal DefaultHours = 42.5m;
        public const decimal DefaultWeeksPerMonth = 4m;

        private readonly AssistDbContext _context;
        private readonly SharedDbContext _shared;

        public FullPositionHoursResolver(AssistDbContext context, SharedDbContext shared)
        {
            _context = context;
            _shared = shared;
        }

        public async Task<Dictionary<int, YearHoursParams>> LoadEffectiveParamsAsync()
        {
            var overrides = await _context.EntityFullPositionHours.AsNoTracking()
                .ToDictionaryAsync(r => r.HebrewYearId, r => r.Hours);
            return await BuildParamsAsync(overrides);
        }

        /// <summary>Effective params of one explicit entity, for cross-entity recalculation.</summary>
        public async Task<Dictionary<int, YearHoursParams>> LoadEffectiveParamsForEntityAsync(int entityId)
        {
            // Shared year-hours changes recalculate entitlements of every entity from an admin session.
            var overrides = await _context.EntityFullPositionHours.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.EntityId == entityId)
                .ToDictionaryAsync(r => r.HebrewYearId, r => r.Hours);
            return await BuildParamsAsync(overrides);
        }

        private async Task<Dictionary<int, YearHoursParams>> BuildParamsAsync(Dictionary<int, decimal> overrides)
        {
            var sharedRows = await _shared.FullPositionHours.AsNoTracking().ToListAsync();

            var result = new Dictionary<int, YearHoursParams>();
            foreach (var row in sharedRows)
            {
                result[row.HebrewYearId] = ToParams(
                    EffectiveHours(row.Hours, overrides.GetValueOrDefault(row.HebrewYearId)),
                    row.WeeksPerMonth,
                    row.KindergardenHelpSixDayExtraPct);
            }

            foreach (var pair in overrides)
            {
                if (result.ContainsKey(pair.Key) || pair.Value <= 0)
                    continue;
                result[pair.Key] = ToParams(pair.Value, DefaultWeeksPerMonth, KindergardenHelpFteHelper.DefaultSixDayExtraPct);
            }

            return result;
        }

        public async Task<ResolvedFullPositionHours> ResolveAsync(int hebrewYearId)
        {
            var shared = await _shared.FullPositionHours.AsNoTracking()
                .FirstOrDefaultAsync(r => r.HebrewYearId == hebrewYearId);
            var overrideRow = await _context.EntityFullPositionHours.AsNoTracking()
                .FirstOrDefaultAsync(r => r.HebrewYearId == hebrewYearId);

            var sharedHours = shared?.Hours > 0 ? shared.Hours : DefaultHours;
            decimal? overrideHours = overrideRow?.Hours > 0 ? overrideRow.Hours : null;
            var weeks = shared?.WeeksPerMonth > 0 ? shared.WeeksPerMonth : DefaultWeeksPerMonth;
            var extraPct = shared?.KindergardenHelpSixDayExtraPct >= 0
                ? shared.KindergardenHelpSixDayExtraPct
                : KindergardenHelpFteHelper.DefaultSixDayExtraPct;

            return new ResolvedFullPositionHours
            {
                HebrewYearId = hebrewYearId,
                SharedHours = sharedHours,
                OverrideHours = overrideHours,
                Hours = overrideHours ?? sharedHours,
                WeeksPerMonth = weeks,
                KindergardenHelpSixDayExtraPct = extraPct
            };
        }

        public async Task<decimal> ResolveHoursForMonthAsync(int periodYear, int periodMonth)
        {
            var years = await _shared.HebrewYears.AsNoTracking()
                .Where(y => y.StartDate != null && y.EndDate != null)
                .ToListAsync();

            var covering = years
                .Where(y => YearlyBudgetService.GetMonthsInYear(y).Any(m => m.Year == periodYear && m.Month == periodMonth))
                .OrderByDescending(y => y.IsCurrent)
                .ThenByDescending(y => y.IsPrevious)
                .ThenByDescending(y => y.Id)
                .FirstOrDefault();

            if (covering == null)
                return DefaultHours;

            var resolved = await ResolveAsync(covering.Id);
            return resolved.Hours > 0 ? resolved.Hours : DefaultHours;
        }

        private static decimal EffectiveHours(decimal sharedHours, decimal overrideHours)
        {
            if (overrideHours > 0)
                return overrideHours;
            return sharedHours > 0 ? sharedHours : DefaultHours;
        }

        private static YearHoursParams ToParams(decimal hours, decimal weeks, decimal extraPct) =>
            new(
                hours > 0 ? hours : DefaultHours,
                weeks > 0 ? weeks : DefaultWeeksPerMonth,
                extraPct >= 0 ? extraPct : KindergardenHelpFteHelper.DefaultSixDayExtraPct);
    }
}
