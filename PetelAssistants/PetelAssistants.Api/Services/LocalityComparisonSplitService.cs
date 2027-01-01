using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Helpers;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Services
{
    public sealed class ResolvedLocalitySplit
    {
        public int Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string DepartmentId { get; init; } = string.Empty;
        public string InstitutionSymbol { get; init; } = string.Empty;
        public HashSet<int> InstitutionIds { get; init; } = new();
    }

    public sealed class LocalitySplitMatchContext
    {
        public List<ResolvedLocalitySplit> Splits { get; init; } = new();

        public Dictionary<string, ResolvedLocalitySplit> ByDepartment { get; init; } =
            new(StringComparer.Ordinal);

        public HashSet<int> SplitInstitutionIds { get; init; } = new();

        public HashSet<string> SplitDepartmentIds { get; init; } =
            new(StringComparer.Ordinal);

        public bool IsSplitDepartment(string departmentId) =>
            SplitDepartmentIds.Contains(departmentId);

        public bool AllowsInstitution(string departmentId, int? institutionId)
        {
            if (ByDepartment.TryGetValue(departmentId, out var split))
                return institutionId.HasValue && split.InstitutionIds.Contains(institutionId.Value);

            return !institutionId.HasValue || !SplitInstitutionIds.Contains(institutionId.Value);
        }
    }

    public class LocalityComparisonSplitService
    {
        private readonly AssistDbContext _context;
        private readonly SharedDbContext _shared;
        private readonly FullPositionHoursResolver _hoursResolver;

        public LocalityComparisonSplitService(
            AssistDbContext context,
            SharedDbContext shared,
            FullPositionHoursResolver hoursResolver)
        {
            _context = context;
            _shared = shared;
            _hoursResolver = hoursResolver;
        }

        public async Task<LocalitySplitMatchContext> LoadMatchContextAsync()
        {
            var splits = await ResolveActiveSplitsAsync();
            return new LocalitySplitMatchContext
            {
                Splits = splits,
                ByDepartment = splits.ToDictionary(s => s.DepartmentId, StringComparer.Ordinal),
                SplitInstitutionIds = splits.SelectMany(s => s.InstitutionIds).ToHashSet(),
                SplitDepartmentIds = splits.Select(s => s.DepartmentId).ToHashSet(StringComparer.Ordinal)
            };
        }

        public async Task<List<ResolvedLocalitySplit>> ResolveActiveSplitsAsync()
        {
            var rows = await _context.LocalityComparisonSplits
                .AsNoTracking()
                .Where(s => s.IsActive)
                .ToListAsync();

            if (rows.Count == 0)
                return new List<ResolvedLocalitySplit>();

            var roster = await _context.InstitutionYearSettings.AsNoTracking()
                .Where(s => s.Symbol != null)
                .Select(s => new { s.InstitutionId, s.Symbol })
                .ToListAsync();
            var masters = await _context.Institutions.AsNoTracking()
                .Where(i => i.Symbol != null)
                .Select(i => new { i.Id, i.Symbol })
                .ToListAsync();

            var idsBySymbol = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in roster)
            {
                var key = KindergardenHelpFteHelper.NormalizeSymbol(row.Symbol!);
                if (!idsBySymbol.TryGetValue(key, out var set))
                {
                    set = new HashSet<int>();
                    idsBySymbol[key] = set;
                }
                set.Add(row.InstitutionId);
            }

            foreach (var row in masters)
            {
                var key = KindergardenHelpFteHelper.NormalizeSymbol(row.Symbol!);
                if (!idsBySymbol.TryGetValue(key, out var set))
                {
                    set = new HashSet<int>();
                    idsBySymbol[key] = set;
                }
                set.Add(row.Id);
            }

            return rows.Select(row =>
            {
                var symbol = KindergardenHelpFteHelper.NormalizeSymbol(row.InstitutionSymbol);
                idsBySymbol.TryGetValue(symbol, out var ids);
                return new ResolvedLocalitySplit
                {
                    Id = row.Id,
                    Name = row.Name,
                    DepartmentId = row.DepartmentId,
                    InstitutionSymbol = symbol,
                    InstitutionIds = ids ?? new HashSet<int>()
                };
            }).ToList();
        }

        public async Task<List<LocalitySplitHubTotalDto>> GetHubTotalsAsync(
            int? hebrewYearId,
            int? gregorianYear)
        {
            var splits = await ResolveActiveSplitsAsync();
            if (splits.Count == 0)
                return new List<LocalitySplitHubTotalDto>();

            var months = await ResolveMonthsAsync(hebrewYearId, gregorianYear);
            if (months.Count == 0)
                return new List<LocalitySplitHubTotalDto>();

            var mappings = await _context.SalaryDepartmentMappings.AsNoTracking()
                .Where(m => m.IsActive)
                .ToListAsync();
            var mapByDept = mappings
                .GroupBy(m => m.DepartmentId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().AssistantTypeId, StringComparer.Ordinal);

            var typeLevels = await _shared.AssistantTypes.AsNoTracking()
                .ToDictionaryAsync(t => t.Id, t => t.Level);
            var typeNames = await _shared.AssistantTypes.AsNoTracking()
                .ToDictionaryAsync(t => t.Id, t => t.Name);

            var salaries = await _context.Salaries.AsNoTracking()
                .Select(s => new
                {
                    s.PeriodYear,
                    s.PeriodMonth,
                    s.DepartmentId,
                    s.PositionPercentage,
                    s.TotalSalary
                })
                .ToListAsync();

            var mucarim = await _context.MeitarMucarim.AsNoTracking()
                .Select(m => new
                {
                    m.CalcDate,
                    m.EffectiveDate,
                    m.InstitutionCode,
                    m.TopicCode,
                    m.UnitCount,
                    Amount = m.CalculatedDifference ?? 0m
                })
                .ToListAsync();

            var topics = await _shared.MeitarTopics.AsNoTracking()
                .Select(t => new { t.Code, t.AssistantTypeId, t.UnitType, t.IsActive })
                .ToListAsync();
            var typeByTopic = topics
                .Where(t => t.IsActive && t.AssistantTypeId != null)
                .GroupBy(t => t.Code, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().AssistantTypeId, StringComparer.Ordinal);
            var unitTypeByTopic = topics
                .GroupBy(t => t.Code, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().UnitType, StringComparer.Ordinal);

            var hebrewYears = await _shared.HebrewYears.AsNoTracking()
                .Select(y => new HebrewYearMonth(y.Id, y.StartDate, y.EndDate))
                .ToListAsync();
            var yearParams = await _hoursResolver.LoadEffectiveParamsAsync();
            var hourValues = await _shared.BudgetHourValues.AsNoTracking()
                .ToDictionaryAsync(v => v.HebrewYearId, v => v.HourValue);
            var classRates = await _shared.ClassAssistantBudgetHours.AsNoTracking().ToListAsync();

            var entitlements = await _context.Entitlements.AsNoTracking()
                .Where(e => e.IsLastVersion && !e.IsCancelled && e.IsValid && e.InstitutionId != null)
                .Select(e => new SplitEntitlementRow(
                    e.HebrewYearId,
                    e.AssistantTypeId,
                    e.InstitutionId!.Value,
                    e.Hours,
                    e.PositionPercentage,
                    e.MinistryParticipationPct,
                    e.ClassName,
                    e.ClassClassificationId))
                .ToListAsync();

            var roster = await _context.InstitutionYearSettings.AsNoTracking()
                .Select(s => new SplitRosterRow(
                    s.HebrewYearId,
                    s.InstitutionId,
                    s.IsSpecialEducation,
                    s.SchoolDaysPerWeek,
                    s.InstitutionType,
                    s.Symbol))
                .ToListAsync();

            var kindergartenHelpTypeId = typeNames
                .Where(p => p.Value == "kindergarden_help")
                .Select(p => (int?)p.Key)
                .FirstOrDefault();
            var kindergartenHelpTopics = kindergartenHelpTypeId == null
                ? new HashSet<string>(StringComparer.Ordinal)
                : topics.Where(t => t.AssistantTypeId == kindergartenHelpTypeId).Select(t => t.Code)
                    .ToHashSet(StringComparer.Ordinal);

            int? HebrewYearIdForMonth(int periodYear, int periodMonth)
            {
                var monthStart = new DateOnly(periodYear, periodMonth, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                return hebrewYears.FirstOrDefault(y =>
                    y.StartDate.HasValue && y.EndDate.HasValue
                    && y.StartDate.Value <= monthEnd
                    && y.EndDate.Value >= monthStart)?.Id;
            }

            var hebrewYearMonthCounts = new Dictionary<int, int>();
            foreach (var year in hebrewYears)
            {
                if (year.StartDate is null || year.EndDate is null)
                    continue;
                hebrewYearMonthCounts[year.Id] = CountMonths(year.StartDate.Value, year.EndDate.Value);
            }

            var results = new List<LocalitySplitHubTotalDto>();
            foreach (var split in splits)
            {
                var yearlyBudgetByYear = new Dictionary<int, Dictionary<int, LocalitySplitTypeAmountDto>>();

                foreach (var (periodYear, periodMonth) in months)
                {
                    var salaryRows = salaries
                        .Where(s => s.PeriodYear == periodYear
                                    && s.PeriodMonth == periodMonth
                                    && string.Equals(s.DepartmentId, split.DepartmentId, StringComparison.Ordinal))
                        .ToList();
                    var salaryFte = Round2(salaryRows.Sum(s => s.PositionPercentage) / 100m);
                    int? salaryTypeId = mapByDept.TryGetValue(split.DepartmentId, out var mappedType)
                        ? mappedType
                        : null;
                    var coveringYearIdForHours = HebrewYearIdForMonth(periodYear, periodMonth);
                    decimal fullHoursForSalary = 42.5m;
                    if (coveringYearIdForHours != null
                        && yearParams.TryGetValue(coveringYearIdForHours.Value, out var salaryYearParams)
                        && salaryYearParams.Hours > 0)
                    {
                        fullHoursForSalary = salaryYearParams.Hours;
                    }
                    var salaryHours = Round2(salaryFte * fullHoursForSalary);

                    var monthMucarim = mucarim.Where(m =>
                    {
                        if (m.EffectiveDate is null)
                            return false;
                        if (m.EffectiveDate.Value.Year != periodYear || m.EffectiveDate.Value.Month != periodMonth)
                            return false;
                        if (string.IsNullOrWhiteSpace(m.InstitutionCode))
                            return false;
                        return string.Equals(
                            KindergardenHelpFteHelper.NormalizeSymbol(m.InstitutionCode),
                            split.InstitutionSymbol,
                            StringComparison.OrdinalIgnoreCase);
                    }).ToList();

                    var coveringYearId = HebrewYearIdForMonth(periodYear, periodMonth);
                    var topicLines = new List<LocalitySplitTopicAmountDto>();
                    foreach (var row in monthMucarim)
                    {
                        var topicCode = string.IsNullOrWhiteSpace(row.TopicCode) ? null : row.TopicCode.Trim();
                        int? typeId = null;
                        if (topicCode != null && typeByTopic.TryGetValue(topicCode, out var mapped))
                            typeId = mapped;

                        var fte = FteForPaidUnits(
                            periodYear, periodMonth, topicCode, row.UnitCount ?? 0m, row.Amount,
                            row.InstitutionCode, unitTypeByTopic, yearParams, hebrewYears,
                            kindergartenHelpTopics, roster);
                        var hours = HoursForPaidUnits(
                            periodYear, periodMonth, topicCode, row.UnitCount ?? 0m, row.Amount,
                            row.InstitutionCode, unitTypeByTopic, yearParams, hebrewYears,
                            kindergartenHelpTopics, roster);

                        topicLines.Add(new LocalitySplitTopicAmountDto
                        {
                            PeriodYear = periodYear,
                            PeriodMonth = periodMonth,
                            CalcYear = row.CalcDate.Year,
                            CalcMonth = row.CalcDate.Month,
                            AssistantTypeId = typeId,
                            TopicCode = topicCode,
                            Amount = row.Amount,
                            Fte = fte,
                            Hours = hours,
                            RowCount = 1
                        });
                    }

                    var meitarByType = topicLines
                        .GroupBy(t => t.AssistantTypeId)
                        .Select(g => new LocalitySplitTypeAmountDto
                        {
                            AssistantTypeId = g.Key,
                            Amount = Round2(g.Sum(x => x.Amount)),
                            Fte = Round2(g.Sum(x => x.Fte)),
                            Hours = Round2(g.Sum(x => x.Hours)),
                            RowCount = g.Sum(x => x.RowCount)
                        })
                        .ToList();

                    Dictionary<int, LocalitySplitTypeAmountDto> yearBudget;
                    if (coveringYearId is int yearId)
                    {
                        if (!yearlyBudgetByYear.TryGetValue(yearId, out yearBudget!))
                        {
                            yearBudget = BuildYearBudgetByType(
                                yearId,
                                split.InstitutionIds,
                                entitlements,
                                typeLevels,
                                typeNames,
                                classRates,
                                roster,
                                hourValues);
                            yearlyBudgetByYear[yearId] = yearBudget;
                        }
                    }
                    else
                    {
                        yearBudget = new Dictionary<int, LocalitySplitTypeAmountDto>();
                    }

                    var monthCount = coveringYearId is int cy && hebrewYearMonthCounts.TryGetValue(cy, out var count) && count > 0
                        ? count
                        : 1;
                    var budgetByType = yearBudget.Values
                        .Select(v => new LocalitySplitTypeAmountDto
                        {
                            AssistantTypeId = v.AssistantTypeId,
                            Amount = Round2(v.Amount / monthCount),
                            Fte = Round2(v.Fte / monthCount),
                            Hours = Round2(v.Hours / monthCount)
                        })
                        .ToList();

                    results.Add(new LocalitySplitHubTotalDto
                    {
                        SplitId = split.Id,
                        Name = split.Name,
                        DepartmentId = split.DepartmentId,
                        InstitutionSymbol = split.InstitutionSymbol,
                        SalaryAssistantTypeId = salaryTypeId,
                        PeriodYear = periodYear,
                        PeriodMonth = periodMonth,
                        SalaryAmount = Round2(salaryRows.Sum(s => s.TotalSalary)),
                        SalaryFte = salaryFte,
                        SalaryHours = salaryHours,
                        SalaryRowCount = salaryRows.Count,
                        SalaryByType = salaryTypeId.HasValue
                            ? new List<LocalitySplitTypeAmountDto>
                            {
                                new()
                                {
                                    AssistantTypeId = salaryTypeId,
                                    Amount = Round2(salaryRows.Sum(s => s.TotalSalary)),
                                    Fte = salaryFte,
                                    Hours = salaryHours,
                                    RowCount = salaryRows.Count
                                }
                            }
                            : salaryRows.Count == 0
                                ? new List<LocalitySplitTypeAmountDto>()
                                : new List<LocalitySplitTypeAmountDto>
                                {
                                    new()
                                    {
                                        AssistantTypeId = null,
                                        Amount = Round2(salaryRows.Sum(s => s.TotalSalary)),
                                        Fte = salaryFte,
                                        Hours = salaryHours,
                                        RowCount = salaryRows.Count
                                    }
                                },
                        MeitarAmount = Round2(topicLines.Sum(t => t.Amount)),
                        MeitarFte = Round2(topicLines.Sum(t => t.Fte)),
                        MeitarHours = Round2(topicLines.Sum(t => t.Hours)),
                        MeitarRowCount = topicLines.Count,
                        MeitarByType = meitarByType,
                        MeitarTopics = topicLines
                            .GroupBy(t => (t.CalcYear, t.CalcMonth, t.AssistantTypeId, Topic: t.TopicCode ?? ""))
                            .Select(g => new LocalitySplitTopicAmountDto
                            {
                                PeriodYear = periodYear,
                                PeriodMonth = periodMonth,
                                CalcYear = g.Key.CalcYear,
                                CalcMonth = g.Key.CalcMonth,
                                AssistantTypeId = g.Key.AssistantTypeId,
                                TopicCode = string.IsNullOrEmpty(g.Key.Topic) ? null : g.Key.Topic,
                                Amount = Round2(g.Sum(x => x.Amount)),
                                Fte = Round2(g.Sum(x => x.Fte)),
                                Hours = Round2(g.Sum(x => x.Hours)),
                                RowCount = g.Sum(x => x.RowCount)
                            })
                            .ToList(),
                        BudgetAmount = Round2(budgetByType.Sum(b => b.Amount)),
                        BudgetFte = Round2(budgetByType.Sum(b => b.Fte)),
                        BudgetHours = Round2(budgetByType.Sum(b => b.Hours)),
                        BudgetByType = budgetByType
                    });
                }
            }

            return results;
        }

        private static Dictionary<int, LocalitySplitTypeAmountDto> BuildYearBudgetByType(
            int hebrewYearId,
            HashSet<int> institutionIds,
            List<SplitEntitlementRow> entitlements,
            Dictionary<int, string?> typeLevels,
            Dictionary<int, string> typeNames,
            List<ClassAssistantBudgetHours> classRates,
            List<SplitRosterRow> roster,
            Dictionary<int, decimal> hourValues)
        {
            var result = new Dictionary<int, LocalitySplitTypeAmountDto>();
            if (institutionIds.Count == 0)
                return result;

            hourValues.TryGetValue(hebrewYearId, out var hourValue);
            var rateLookup = classRates
                .Where(r => r.HebrewYearId == hebrewYearId)
                .ToDictionary(
                    r => (SchoolLevels.Normalize(r.SchoolLevel) ?? r.SchoolLevel, r.IsSpecialEducation, r.ClassClassificationId),
                    r => r);
            var specialByInstitution = roster
                .Where(r => r.HebrewYearId == hebrewYearId)
                .GroupBy(r => r.InstitutionId)
                .ToDictionary(g => g.Key, g => g.First().IsSpecialEducation);

            foreach (var entitlement in entitlements.Where(e =>
                         e.HebrewYearId == hebrewYearId && institutionIds.Contains(e.InstitutionId)))
            {
                if (!result.TryGetValue(entitlement.AssistantTypeId, out var line))
                {
                    line = new LocalitySplitTypeAmountDto { AssistantTypeId = entitlement.AssistantTypeId };
                    result[entitlement.AssistantTypeId] = line;
                }

                line.Fte += entitlement.PositionPercentage ?? 0m;
                line.Hours += entitlement.Hours;

                typeNames.TryGetValue(entitlement.AssistantTypeId, out var typeName);
                typeLevels.TryGetValue(entitlement.AssistantTypeId, out var level);
                decimal amountHours = 0;
                if (string.Equals(typeName, "class_help", StringComparison.Ordinal))
                {
                    if (entitlement.ClassClassificationId is > 0 &&
                        specialByInstitution.TryGetValue(entitlement.InstitutionId, out var isSpecial))
                    {
                        var band = SchoolLevels.FromGradeLayer(entitlement.ClassName);
                        if (band != null &&
                            !(band == SchoolLevels.Upper && !isSpecial) &&
                            rateLookup.TryGetValue((band, isSpecial, entitlement.ClassClassificationId.Value), out var rate))
                        {
                            amountHours = Round2(rate.Hours * entitlement.MinistryParticipationPct / 100m);
                        }
                    }
                }
                else if (string.Equals(level, "personal", StringComparison.Ordinal))
                {
                    amountHours = Round2(entitlement.Hours * entitlement.MinistryParticipationPct / 100m);
                }

                if (amountHours != 0m && hourValue != 0m)
                    line.Amount += Round2(amountHours * hourValue);
            }

            foreach (var line in result.Values)
            {
                line.Fte = Round2(line.Fte);
                line.Hours = Round2(line.Hours);
                line.Amount = Round2(line.Amount);
            }

            return result;
        }

        private static decimal FteForPaidUnits(
            int periodYear,
            int periodMonth,
            string? topicCode,
            decimal unitCount,
            decimal amount,
            string? institutionCode,
            Dictionary<string, string?> unitTypeByTopic,
            Dictionary<int, YearHoursParams> yearParams,
            List<HebrewYearMonth> hebrewYears,
            HashSet<string> kindergartenHelpTopics,
            List<SplitRosterRow> roster)
        {
            if (amount == 0m || unitCount == 0m)
                return 0m;
            var code = string.IsNullOrWhiteSpace(topicCode) ? null : topicCode.Trim();
            if (code == null || !unitTypeByTopic.TryGetValue(code, out var unitType))
                return 0m;

            var covering = HebrewYearIdForMonth(hebrewYears, periodYear, periodMonth);
            decimal fullHours = 42.5m;
            decimal weeks = 4m;
            decimal extraPct = KindergardenHelpFteHelper.DefaultSixDayExtraPct;
            if (covering != null && yearParams.TryGetValue(covering.Value, out var stored))
            {
                fullHours = stored.Hours > 0 ? stored.Hours : 42.5m;
                weeks = stored.WeeksPerMonth > 0 ? stored.WeeksPerMonth : 4m;
                extraPct = stored.KindergardenHelpSixDayExtraPct >= 0
                    ? stored.KindergardenHelpSixDayExtraPct
                    : KindergardenHelpFteHelper.DefaultSixDayExtraPct;
            }

            var fte = MeitarUnitTypeHelper.ToFte(unitCount, unitType, fullHours, weeks);
            if (!kindergartenHelpTopics.Contains(code) || covering == null || string.IsNullOrWhiteSpace(institutionCode))
                return fte;

            var symbol = KindergardenHelpFteHelper.NormalizeSymbol(institutionCode);
            var days = roster.FirstOrDefault(r =>
                r.HebrewYearId == covering.Value
                && r.InstitutionType == InstitutionTypes.Kindergarten
                && r.Symbol != null
                && string.Equals(KindergardenHelpFteHelper.NormalizeSymbol(r.Symbol), symbol, StringComparison.OrdinalIgnoreCase))
                ?.SchoolDaysPerWeek;
            if (days == null || !KindergardenHelpFteHelper.TryResolveFte(days.Value, extraPct, out var factor, out _))
                return fte;

            return unitCount * factor;
        }

        private static decimal HoursForPaidUnits(
            int periodYear,
            int periodMonth,
            string? topicCode,
            decimal unitCount,
            decimal amount,
            string? institutionCode,
            Dictionary<string, string?> unitTypeByTopic,
            Dictionary<int, YearHoursParams> yearParams,
            List<HebrewYearMonth> hebrewYears,
            HashSet<string> kindergartenHelpTopics,
            List<SplitRosterRow> roster)
        {
            if (amount == 0m || unitCount == 0m)
                return 0m;
            var code = string.IsNullOrWhiteSpace(topicCode) ? null : topicCode.Trim();
            if (code == null)
                return 0m;

            var covering = HebrewYearIdForMonth(hebrewYears, periodYear, periodMonth);
            decimal fullHours = 42.5m;
            decimal weeks = 4m;
            if (covering != null && yearParams.TryGetValue(covering.Value, out var stored))
            {
                fullHours = stored.Hours > 0 ? stored.Hours : 42.5m;
                weeks = stored.WeeksPerMonth > 0 ? stored.WeeksPerMonth : 4m;
            }

            if (kindergartenHelpTopics.Contains(code))
            {
                var fte = FteForPaidUnits(
                    periodYear, periodMonth, topicCode, unitCount, amount, institutionCode,
                    unitTypeByTopic, yearParams, hebrewYears, kindergartenHelpTopics, roster);
                return fte * fullHours;
            }

            if (!unitTypeByTopic.TryGetValue(code, out var unitType))
                return 0m;
            return MeitarUnitTypeHelper.ToWeeklyHours(unitCount, unitType, fullHours, weeks);
        }

        private static int? HebrewYearIdForMonth(List<HebrewYearMonth> hebrewYears, int periodYear, int periodMonth)
        {
            var monthStart = new DateOnly(periodYear, periodMonth, 1);
            var monthEnd = monthStart.AddMonths(1).AddDays(-1);
            return hebrewYears.FirstOrDefault(y =>
                y.StartDate.HasValue && y.EndDate.HasValue
                && y.StartDate.Value <= monthEnd
                && y.EndDate.Value >= monthStart)?.Id;
        }

        private sealed record HebrewYearMonth(int Id, DateOnly? StartDate, DateOnly? EndDate);
        private sealed record SplitEntitlementRow(
            int HebrewYearId,
            int AssistantTypeId,
            int InstitutionId,
            decimal Hours,
            decimal? PositionPercentage,
            decimal MinistryParticipationPct,
            string? ClassName,
            int? ClassClassificationId);
        private sealed record SplitRosterRow(
            int HebrewYearId,
            int InstitutionId,
            bool IsSpecialEducation,
            decimal? SchoolDaysPerWeek,
            string InstitutionType,
            string? Symbol);

        private async Task<List<(int Year, int Month)>> ResolveMonthsAsync(int? hebrewYearId, int? gregorianYear)
        {
            if (hebrewYearId.HasValue)
            {
                var year = await _shared.HebrewYears.AsNoTracking()
                    .FirstOrDefaultAsync(y => y.Id == hebrewYearId.Value);
                if (year?.StartDate is null || year.EndDate is null)
                    return new List<(int Year, int Month)>();

                var start = new DateOnly(year.StartDate.Value.Year, year.StartDate.Value.Month, 1);
                var end = new DateOnly(year.EndDate.Value.Year, year.EndDate.Value.Month, 1);
                var months = new List<(int Year, int Month)>();
                for (var cursor = start; cursor <= end; cursor = cursor.AddMonths(1))
                    months.Add((cursor.Year, cursor.Month));
                return months;
            }

            if (gregorianYear.HasValue)
                return Enumerable.Range(1, 12).Select(m => (gregorianYear.Value, m)).ToList();

            return new List<(int Year, int Month)>();
        }

        private static int CountMonths(DateOnly start, DateOnly end)
        {
            var cursor = new DateOnly(start.Year, start.Month, 1);
            var last = new DateOnly(end.Year, end.Month, 1);
            var count = 0;
            while (cursor <= last)
            {
                count++;
                cursor = cursor.AddMonths(1);
            }
            return count;
        }

        private static decimal Round2(decimal value) =>
            Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
