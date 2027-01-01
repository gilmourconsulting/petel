using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Petel.Core.Controllers;
using Petel.Core.Session;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs.Meitar;
using PetelAssistants.Api.Helpers;
using PetelAssistants.Api.Models;
using PetelAssistants.Api.Services;

namespace PetelAssistants.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class MeitarDataController : BaseController
    {
        private readonly AssistDbContext _context;
        private readonly SharedDbContext _sharedContext;
        private readonly IMeitarDataService _meitarDataService;
        private readonly MonthlyImportComparisonService _comparisonService;
        private readonly MeitarMucarimEntitlementMatchService _mucarimMatchService;
        private readonly MeitarEntitlementShareMatchService _shareMatchService;
        private readonly FullPositionHoursResolver _hoursResolver;

        public MeitarDataController(
            AssistDbContext context,
            SharedDbContext sharedContext,
            IMeitarDataService meitarDataService,
            MonthlyImportComparisonService comparisonService,
            MeitarMucarimEntitlementMatchService mucarimMatchService,
            MeitarEntitlementShareMatchService shareMatchService,
            FullPositionHoursResolver hoursResolver,
            UserSessionService sessionService,
            ILogger<MeitarDataController> logger)
            : base(sessionService, logger)
        {
            _context = context;
            _sharedContext = sharedContext;
            _meitarDataService = meitarDataService;
            _comparisonService = comparisonService;
            _mucarimMatchService = mucarimMatchService;
            _shareMatchService = shareMatchService;
            _hoursResolver = hoursResolver;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll(
            [FromQuery] int year,
            [FromQuery] int month,
            [FromQuery] string? dateField)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var byEffectiveDate = string.Equals(dateField, "effective", StringComparison.OrdinalIgnoreCase);

            var query = _context.MeitarMutavim.AsNoTracking();

            query = byEffectiveDate
                ? query.Where(m => m.EffectiveDate != null &&
                                   m.EffectiveDate.Value.Year == year &&
                                   m.EffectiveDate.Value.Month == month)
                : query.Where(m => m.CalcDate.Year == year && m.CalcDate.Month == month);

            var items = await query
                .OrderBy(m => m.BeneficiaryCode)
                .ThenBy(m => m.TopicCode)
                .Select(m => new MeitarMutavimListItemDto
                {
                    Id = m.Id,
                    PeriodYear = m.PeriodYear,
                    PeriodMonth = m.PeriodMonth,
                    BeneficiaryCode = m.BeneficiaryCode,
                    CalcDate = m.CalcDate,
                    EffectiveDate = m.EffectiveDate,
                    TopicCode = m.TopicCode,
                    TopicDescription = m.TopicDescription,
                    UnitCount = m.UnitCount,
                    Cost = m.Cost,
                    ParticipationPercent = m.ParticipationPercent,
                    CalculatedAmount = m.CalculatedAmount,
                    PreviousCalculatedAmount = m.PreviousCalculatedAmount,
                    CalculatedDifference = m.CalculatedDifference
                })
                .ToListAsync();

            var shareCounts = await _shareMatchService.GetMatchCountsAsync(MeitarEntitlementMatchSources.Mutavim, items.Select(i => i.Id));
            foreach (var item in items)
                item.ActiveMatchCount = shareCounts.GetValueOrDefault(item.Id);

            return Ok(new { success = true, data = items });
        }

        [HttpGet("comparison-totals")]
        public async Task<IActionResult> GetComparisonTotals(
            [FromQuery] int? hebrewYearId,
            [FromQuery] int? year)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!hebrewYearId.HasValue && !year.HasValue)
                return BadRequest(new { success = false, message = "יש לספק שנת לימודים או שנה לועזית" });

            HashSet<(int Year, int Month)>? allowedMonths = null;
            if (hebrewYearId.HasValue)
            {
                allowedMonths = await ResolveHebrewYearMonthsAsync(hebrewYearId.Value);
                if (allowedMonths == null)
                    return BadRequest(new { success = false, message = "שנת לימודים לא נמצאה" });
            }

            var mutavimRows = await _context.MeitarMutavim.AsNoTracking()
                .Select(m => new
                {
                    m.CalcDate,
                    m.EffectiveDate,
                    m.TopicCode,
                    m.UnitCount,
                    Amount = m.CalculatedDifference ?? 0m
                })
                .ToListAsync();

            var mucarimRows = await _context.MeitarMucarim.AsNoTracking()
                .Select(m => new
                {
                    m.EntityId,
                    m.CalcDate,
                    m.EffectiveDate,
                    m.TopicCode,
                    m.UnitCount,
                    m.InstitutionCode,
                    Amount = m.CalculatedDifference ?? 0m
                })
                .ToListAsync();

            var cheshbonitRows = await _context.MeitarCheshbonit.AsNoTracking()
                .Select(m => new
                {
                    m.CalcDate,
                    m.EffectiveDate,
                    m.TopicCode,
                    m.TotalDue
                })
                .ToListAsync();

            bool InScope(int periodYear, int periodMonth) =>
                allowedMonths != null
                    ? allowedMonths.Contains((periodYear, periodMonth))
                    : periodYear == year!.Value;

            var topics = await _sharedContext.MeitarTopics.AsNoTracking()
                .Select(t => new { t.Code, t.Name, t.AssistantTypeId, t.UnitType, t.IsActive })
                .ToListAsync();
            var typeByTopic = topics
                .Where(t => t.IsActive && t.AssistantTypeId != null)
                .GroupBy(t => t.Code, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().AssistantTypeId, StringComparer.Ordinal);
            var nameByTopic = topics
                .GroupBy(t => t.Code, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);
            var unitTypeByTopic = topics
                .GroupBy(t => t.Code, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().UnitType, StringComparer.Ordinal);

            var hebrewYears = await _sharedContext.HebrewYears.AsNoTracking()
                .Select(y => new { y.Id, y.StartDate, y.EndDate })
                .ToListAsync();
            var yearParams = await _hoursResolver.LoadEffectiveParamsAsync();

            var kindergardenHelpTypeId = await _sharedContext.AssistantTypes.AsNoTracking()
                .Where(t => t.Name == "kindergarden_help")
                .Select(t => (int?)t.Id)
                .FirstOrDefaultAsync();
            var kindergardenHelpTopicCodes = kindergardenHelpTypeId == null
                ? new HashSet<string>(StringComparer.Ordinal)
                : topics
                    .Where(t => t.AssistantTypeId == kindergardenHelpTypeId)
                    .Select(t => t.Code)
                    .ToHashSet(StringComparer.Ordinal);

            var kindergartenDays = (await _context.InstitutionYearSettings.AsNoTracking()
                .Where(s => s.InstitutionType == InstitutionTypes.Kindergarten && s.Symbol != null)
                .Select(s => new { s.EntityId, s.HebrewYearId, s.Symbol, s.SchoolDaysPerWeek })
                .ToListAsync())
                .GroupBy(s => (s.EntityId, s.HebrewYearId, Symbol: KindergardenHelpFteHelper.NormalizeSymbol(s.Symbol!)))
                .ToDictionary(g => g.Key, g => g.First().SchoolDaysPerWeek);

            int? HebrewYearIdForMonth(int periodYear, int periodMonth)
            {
                var monthStart = new DateOnly(periodYear, periodMonth, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                return hebrewYears.FirstOrDefault(y =>
                    y.StartDate.HasValue && y.EndDate.HasValue
                    && y.StartDate.Value <= monthEnd
                    && y.EndDate.Value >= monthStart)?.Id;
            }

            (decimal Hours, decimal Weeks, decimal ExtraPct) ParamsForMonth(int periodYear, int periodMonth)
            {
                var coveringId = HebrewYearIdForMonth(periodYear, periodMonth);
                if (coveringId != null && yearParams.TryGetValue(coveringId.Value, out var stored))
                {
                    var hours = stored.Hours > 0 ? stored.Hours : 42.5m;
                    var weeks = stored.WeeksPerMonth > 0 ? stored.WeeksPerMonth : 4m;
                    var extraPct = stored.KindergardenHelpSixDayExtraPct >= 0
                        ? stored.KindergardenHelpSixDayExtraPct
                        : KindergardenHelpFteHelper.DefaultSixDayExtraPct;
                    return (hours, weeks, extraPct);
                }

                return (42.5m, 4m, KindergardenHelpFteHelper.DefaultSixDayExtraPct);
            }

            decimal FteForPaidUnits(
                int periodYear,
                int periodMonth,
                string? topicCode,
                decimal unitCount,
                decimal amount,
                int? entityId,
                string? institutionCode)
            {
                if (amount == 0m || unitCount == 0m)
                    return 0m;
                var code = string.IsNullOrWhiteSpace(topicCode) ? null : topicCode.Trim();
                if (code == null || !unitTypeByTopic.TryGetValue(code, out var unitType))
                    return 0m;
                var (fullHours, weeks, extraPct) = ParamsForMonth(periodYear, periodMonth);
                var fte = MeitarUnitTypeHelper.ToFte(unitCount, unitType, fullHours, weeks);
                if (!kindergardenHelpTopicCodes.Contains(code))
                    return fte;

                var yearId = HebrewYearIdForMonth(periodYear, periodMonth);
                if (yearId == null
                    || entityId == null
                    || string.IsNullOrWhiteSpace(institutionCode))
                    return fte;

                var key = (entityId.Value, yearId.Value, KindergardenHelpFteHelper.NormalizeSymbol(institutionCode));
                if (!kindergartenDays.TryGetValue(key, out var days)
                    || !KindergardenHelpFteHelper.TryResolveFte(days, extraPct, out var factor, out _))
                    return fte;

                return unitCount * factor;
            }

            decimal HoursForPaidUnits(
                int periodYear,
                int periodMonth,
                string? topicCode,
                decimal unitCount,
                decimal amount,
                int? entityId,
                string? institutionCode)
            {
                if (amount == 0m || unitCount == 0m)
                    return 0m;
                var code = string.IsNullOrWhiteSpace(topicCode) ? null : topicCode.Trim();
                if (code == null)
                    return 0m;

                var (fullHours, weeks, _) = ParamsForMonth(periodYear, periodMonth);
                if (kindergardenHelpTopicCodes.Contains(code))
                {
                    var fte = FteForPaidUnits(
                        periodYear, periodMonth, topicCode, unitCount, amount, entityId, institutionCode);
                    return fte * fullHours;
                }

                if (!unitTypeByTopic.TryGetValue(code, out var unitType))
                    return 0m;
                return MeitarUnitTypeHelper.ToWeeklyHours(unitCount, unitType, fullHours, weeks);
            }

            var bucketed = new List<(int CalcYear, int CalcMonth, int PeriodYear, int PeriodMonth, string? TopicCode, decimal Hours, decimal Amount, decimal Fte, bool IsInvoiceSnapshot)>();
            void AddBucket(
                DateOnly? calcDate,
                DateOnly? effectiveDate,
                string? topicCode,
                decimal hours,
                decimal amount,
                decimal unitCount,
                bool convertFte,
                int? entityId = null,
                string? institutionCode = null,
                bool isInvoiceSnapshot = false)
            {
                if (calcDate is null || effectiveDate is null)
                    return;
                var periodYear = effectiveDate.Value.Year;
                var periodMonth = effectiveDate.Value.Month;
                if (!InScope(periodYear, periodMonth))
                    return;
                var fte = convertFte
                    ? FteForPaidUnits(periodYear, periodMonth, topicCode, unitCount, amount, entityId, institutionCode)
                    : 0m;
                var weeklyHours = convertFte
                    ? HoursForPaidUnits(periodYear, periodMonth, topicCode, unitCount, amount, entityId, institutionCode)
                    : 0m;
                bucketed.Add((calcDate.Value.Year, calcDate.Value.Month, periodYear, periodMonth, topicCode, weeklyHours, amount, fte, isInvoiceSnapshot));
            }

            foreach (var r in mutavimRows)
                AddBucket(r.CalcDate, r.EffectiveDate, r.TopicCode, r.UnitCount ?? 0m, r.Amount, r.UnitCount ?? 0m, true);
            foreach (var r in mucarimRows)
                AddBucket(
                    r.CalcDate,
                    r.EffectiveDate,
                    r.TopicCode,
                    0m,
                    r.Amount,
                    r.UnitCount ?? 0m,
                    true,
                    r.EntityId,
                    r.InstitutionCode);
            foreach (var r in cheshbonitRows)
                AddBucket(r.CalcDate, r.EffectiveDate, r.TopicCode, 0m, r.TotalDue ?? 0m, 0m, false, isInvoiceSnapshot: true);

            var typeNames = await _sharedContext.AssistantTypes.AsNoTracking()
                .ToDictionaryAsync(t => t.Id, t => t.DisplayName);

            var items = bucketed
                .GroupBy(r =>
                {
                    int? typeId = null;
                    var topicCode = string.IsNullOrWhiteSpace(r.TopicCode) ? null : r.TopicCode.Trim();
                    if (topicCode != null &&
                        typeByTopic.TryGetValue(topicCode, out var mapped))
                        typeId = mapped;
                    return new { r.CalcYear, r.CalcMonth, r.PeriodYear, r.PeriodMonth, TypeId = typeId, TopicCode = topicCode, r.IsInvoiceSnapshot };
                })
                .Select(g => new MeitarPeriodTotalDto
                {
                    PeriodYear = g.Key.PeriodYear,
                    PeriodMonth = g.Key.PeriodMonth,
                    CalcYear = g.Key.CalcYear,
                    CalcMonth = g.Key.CalcMonth,
                    EffectiveYear = g.Key.PeriodYear,
                    EffectiveMonth = g.Key.PeriodMonth,
                    IsInvoiceSnapshot = g.Key.IsInvoiceSnapshot,
                    AssistantTypeId = g.Key.TypeId,
                    AssistantTypeName = g.Key.TypeId.HasValue
                        ? typeNames.GetValueOrDefault(g.Key.TypeId.Value, g.Key.TypeId.Value.ToString())
                        : "לא ממופה",
                    TopicCode = g.Key.TopicCode,
                    TopicName = g.Key.TopicCode != null && nameByTopic.TryGetValue(g.Key.TopicCode, out var topicName)
                        ? topicName
                        : g.Key.TopicCode,
                    RowCount = g.Count(),
                    Amount = Math.Round(g.Sum(x => x.Amount), 2, MidpointRounding.AwayFromZero),
                    Hours = Math.Round(g.Sum(x => x.Hours), 2, MidpointRounding.AwayFromZero),
                    Fte = Math.Round(g.Sum(x => x.Fte), 2, MidpointRounding.AwayFromZero)
                })
                .ToList();

            await ApplyKindergardenHelpTopic019FteAsync(
                items, allowedMonths, year, kindergardenHelpTypeId, typeByTopic, typeNames, nameByTopic,
                HebrewYearIdForMonth);

            items = items
                .OrderBy(x => x.PeriodYear)
                .ThenBy(x => x.PeriodMonth)
                .ThenBy(x => x.CalcYear)
                .ThenBy(x => x.CalcMonth)
                .ThenBy(x => x.AssistantTypeId == null)
                .ThenBy(x => x.AssistantTypeId)
                .ToList();

            return Ok(new { success = true, data = items });
        }

        [HttpGet("unmapped-topics")]
        public async Task<IActionResult> GetUnmappedTopics(
            [FromQuery] int? year,
            [FromQuery] int? month,
            [FromQuery] int? hebrewYearId,
            [FromQuery] int? calcYear,
            [FromQuery] int? calcMonth,
            [FromQuery] int? effectiveYear,
            [FromQuery] int? effectiveMonth)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            var calcSpecified = calcYear.HasValue || calcMonth.HasValue;
            var effectiveSpecified = effectiveYear.HasValue || effectiveMonth.HasValue;
            if (calcSpecified && (!calcYear.HasValue || !calcMonth.HasValue || calcMonth < 1 || calcMonth > 12))
                return BadRequest(new { success = false, message = "חודש חישוב לא תקין" });
            if (effectiveSpecified && (!effectiveYear.HasValue || !effectiveMonth.HasValue || effectiveMonth < 1 || effectiveMonth > 12))
                return BadRequest(new { success = false, message = "חודש תחולה לא תקין" });

            var dualMonth = calcSpecified || effectiveSpecified
                || (hebrewYearId.HasValue && !month.HasValue)
                || (year.HasValue && !month.HasValue && !hebrewYearId.HasValue);

            HashSet<(int Year, int Month)>? hebrewMonths = null;
            if (hebrewYearId.HasValue && (dualMonth || !year.HasValue && !month.HasValue))
            {
                hebrewMonths = await ResolveHebrewYearMonthsAsync(hebrewYearId.Value);
                if (hebrewMonths == null)
                    return BadRequest(new { success = false, message = "שנת לימודים לא נמצאה" });
            }

            bool InScope(int periodYear, int periodMonth)
            {
                if (hebrewMonths != null)
                    return hebrewMonths.Contains((periodYear, periodMonth));
                if (year.HasValue && month.HasValue)
                    return periodYear == year.Value && periodMonth == month.Value;
                if (year.HasValue)
                    return periodYear == year.Value;
                return true;
            }

            var mutavimRows = await _context.MeitarMutavim.AsNoTracking()
                .Select(m => new
                {
                    m.CalcDate,
                    m.EffectiveDate,
                    m.TopicCode,
                    m.TopicDescription,
                    Amount = m.CalculatedDifference ?? 0m,
                    IsInvoiceSnapshot = false
                })
                .ToListAsync();

            var mucarimRows = await _context.MeitarMucarim.AsNoTracking()
                .Select(m => new
                {
                    m.CalcDate,
                    m.EffectiveDate,
                    m.TopicCode,
                    m.TopicDescription,
                    Amount = m.CalculatedDifference ?? 0m,
                    IsInvoiceSnapshot = false
                })
                .ToListAsync();

            var cheshbonitRows = await _context.MeitarCheshbonit.AsNoTracking()
                .Select(m => new
                {
                    m.CalcDate,
                    m.EffectiveDate,
                    m.TopicCode,
                    m.TopicDescription,
                    Amount = m.TotalDue ?? 0m,
                    IsInvoiceSnapshot = true
                })
                .ToListAsync();

            var filtered = mutavimRows
                .Concat(mucarimRows)
                .Concat(cheshbonitRows)
                .Select(r =>
                {
                    if (dualMonth)
                    {
                        if (r.EffectiveDate is null)
                            return null;
                        if (calcSpecified &&
                            (r.CalcDate.Year != calcYear!.Value || r.CalcDate.Month != calcMonth!.Value))
                            return null;
                        if (effectiveSpecified &&
                            (r.EffectiveDate.Value.Year != effectiveYear!.Value || r.EffectiveDate.Value.Month != effectiveMonth!.Value))
                            return null;
                        if (hebrewMonths != null &&
                            !hebrewMonths.Contains((r.EffectiveDate.Value.Year, r.EffectiveDate.Value.Month)))
                            return null;
                        if (hebrewMonths == null && year.HasValue && r.EffectiveDate.Value.Year != year.Value)
                            return null;
                        return new
                        {
                            PeriodYear = r.EffectiveDate.Value.Year,
                            PeriodMonth = r.EffectiveDate.Value.Month,
                            CalcYear = r.CalcDate.Year,
                            CalcMonth = r.CalcDate.Month,
                            r.TopicCode,
                            r.TopicDescription,
                            r.Amount,
                            r.IsInvoiceSnapshot
                        };
                    }

                    DateOnly? date = r.CalcDate;
                    if (date is null)
                        return null;
                    return new
                    {
                        PeriodYear = date.Value.Year,
                        PeriodMonth = date.Value.Month,
                        CalcYear = r.CalcDate.Year,
                        CalcMonth = r.CalcDate.Month,
                        r.TopicCode,
                        r.TopicDescription,
                        r.Amount,
                        r.IsInvoiceSnapshot
                    };
                })
                .Where(r => r != null)
                .Select(r => r!)
                .Where(r => dualMonth || InScope(r.PeriodYear, r.PeriodMonth))
                .ToList();

            if (!calcSpecified)
            {
                var latestInvoiceKeys = filtered
                    .Where(r => r.IsInvoiceSnapshot)
                    .GroupBy(r => (r.PeriodYear, r.PeriodMonth, TopicCode: r.TopicCode ?? ""))
                    .Select(g => g.OrderByDescending(x => x.CalcYear).ThenByDescending(x => x.CalcMonth).First())
                    .Select(r => (r.PeriodYear, r.PeriodMonth, TopicCode: r.TopicCode ?? "", r.CalcYear, r.CalcMonth))
                    .ToHashSet();
                filtered = filtered
                    .Where(r => !r.IsInvoiceSnapshot
                        || latestInvoiceKeys.Contains((r.PeriodYear, r.PeriodMonth, r.TopicCode ?? "", r.CalcYear, r.CalcMonth)))
                    .ToList();
            }

            var mappedTopicCodes = await _sharedContext.MeitarTopics.AsNoTracking()
                .Where(t => t.IsActive && t.AssistantTypeId != null)
                .Select(t => t.Code)
                .ToListAsync();
            var mappedSet = mappedTopicCodes.ToHashSet(StringComparer.Ordinal);

            var items = filtered
                .Where(r => string.IsNullOrWhiteSpace(r.TopicCode) || !mappedSet.Contains(r.TopicCode))
                .GroupBy(r => r.TopicCode ?? "", StringComparer.Ordinal)
                .Select(g => new UnmappedMeitarTopicDto
                {
                    TopicCode = string.IsNullOrEmpty(g.Key) ? null : g.Key,
                    TopicDescription = g.Select(x => x.TopicDescription).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
                    RowCount = g.Count(),
                    TotalAmount = g.Sum(x => x.Amount)
                })
                .OrderBy(x => x.TopicCode)
                .ToList();

            return Ok(new { success = true, data = items });
        }

        [HttpGet("mucarim")]
        public async Task<IActionResult> GetAllMucarim(
            [FromQuery] int year,
            [FromQuery] int month,
            [FromQuery] string? dateField)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var byEffectiveDate = string.Equals(dateField, "effective", StringComparison.OrdinalIgnoreCase);

            var query = _context.MeitarMucarim.AsNoTracking();

            query = byEffectiveDate
                ? query.Where(m => m.EffectiveDate != null &&
                                   m.EffectiveDate.Value.Year == year &&
                                   m.EffectiveDate.Value.Month == month)
                : query.Where(m => m.CalcDate.Year == year && m.CalcDate.Month == month);

            var items = await query
                .OrderBy(m => m.InstitutionCode)
                .ThenBy(m => m.TopicCode)
                .Select(m => new MeitarMucarimListItemDto
                {
                    Id = m.Id,
                    PeriodYear = m.PeriodYear,
                    PeriodMonth = m.PeriodMonth,
                    BeneficiaryCode = m.BeneficiaryCode,
                    CalcDate = m.CalcDate,
                    EffectiveDate = m.EffectiveDate,
                    InstitutionCode = m.InstitutionCode,
                    InstitutionName = m.InstitutionName,
                    TopicCode = m.TopicCode,
                    TopicDescription = m.TopicDescription,
                    Status = m.Status,
                    UnitCount = m.UnitCount,
                    Percent = m.Percent,
                    Cost = m.Cost,
                    CalculatedAmount = m.CalculatedAmount,
                    PreviousCalculatedAmount = m.PreviousCalculatedAmount,
                    CalculatedDifference = m.CalculatedDifference,
                    UnitDescription = m.UnitDescription
                })
                .ToListAsync();

            var itemIds = items.Select(i => i.Id).ToList();
            var matchCounts = await _mucarimMatchService.GetActiveMatchCountsAsync(itemIds);
            var mismatches = await _mucarimMatchService.GetCurrentUnitMismatchesAsync(itemIds);
            foreach (var item in items)
            {
                item.ActiveMatchCount = matchCounts.GetValueOrDefault(item.Id);
                if (!mismatches.TryGetValue(item.Id, out var mismatch))
                    continue;
                item.MismatchId = mismatch.Id;
                item.MismatchStatusCode = mismatch.StatusCode;
                item.MismatchMessage = mismatch.Message;
                item.MismatchExpectedUnits = mismatch.ExpectedUnits;
            }

            return Ok(new { success = true, data = items });
        }

        [HttpGet("sharatim")]
        public async Task<IActionResult> GetAllSharatim(
            [FromQuery] int year,
            [FromQuery] int month,
            [FromQuery] string? dateField)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var byEffectiveDate = string.Equals(dateField, "effective", StringComparison.OrdinalIgnoreCase);

            var query = _context.MeitarSharatim.AsNoTracking();

            query = byEffectiveDate
                ? query.Where(m => m.EffectiveDate.Year == year && m.EffectiveDate.Month == month)
                : query.Where(m => m.CalcDate.Year == year && m.CalcDate.Month == month);

            var items = await query
                .OrderBy(m => m.InstitutionCode)
                .ThenBy(m => m.TopicCode)
                .Select(m => new MeitarSharatimListItemDto
                {
                    Id = m.Id,
                    PeriodYear = m.PeriodYear,
                    PeriodMonth = m.PeriodMonth,
                    CalcDate = m.CalcDate,
                    EffectiveDate = m.EffectiveDate,
                    InstitutionCode = m.InstitutionCode,
                    InstitutionName = m.InstitutionName,
                    TopicCode = m.TopicCode,
                    ClassCount = m.ClassCount
                })
                .ToListAsync();

            return Ok(new { success = true, data = items });
        }

        [HttpGet("cheshbonit")]
        public async Task<IActionResult> GetAllCheshbonit(
            [FromQuery] int year,
            [FromQuery] int month,
            [FromQuery] string? dateField)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var byEffectiveDate = string.Equals(dateField, "effective", StringComparison.OrdinalIgnoreCase);

            var query = _context.MeitarCheshbonit.AsNoTracking();

            query = byEffectiveDate
                ? query.Where(m => m.EffectiveDate != null &&
                                   m.EffectiveDate.Value.Year == year &&
                                   m.EffectiveDate.Value.Month == month)
                : query.Where(m => m.CalcDate.Year == year && m.CalcDate.Month == month);

            var items = await query
                .OrderBy(m => m.TopicCode)
                .ThenBy(m => m.BeneficiaryCode)
                .Select(m => new MeitarCheshbonitListItemDto
                {
                    Id = m.Id,
                    PeriodYear = m.PeriodYear,
                    PeriodMonth = m.PeriodMonth,
                    BeneficiaryCode = m.BeneficiaryCode,
                    CalcDate = m.CalcDate,
                    EffectiveDate = m.EffectiveDate,
                    AccountingUnit = m.AccountingUnit,
                    TopicCode = m.TopicCode,
                    TopicDescription = m.TopicDescription,
                    TotalDue = m.TotalDue,
                    PaidAmount = m.PaidAmount,
                    PaymentDifference = m.PaymentDifference,
                    DebtBalance = m.DebtBalance,
                    MonthlyExecutionBalance = m.MonthlyExecutionBalance,
                    Notes = m.Notes
                })
                .ToListAsync();

            return Ok(new { success = true, data = items });
        }

        [HttpGet("gy003")]
        public async Task<IActionResult> GetAllGy003(
            [FromQuery] int year,
            [FromQuery] int month,
            [FromQuery] string? dateField)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var byEffectiveDate = string.Equals(dateField, "effective", StringComparison.OrdinalIgnoreCase);

            var query = _context.MeitarGy003.AsNoTracking();

            query = byEffectiveDate
                ? query.Where(m => m.EffectiveDate != null &&
                                   m.EffectiveDate.Value.Year == year &&
                                   m.EffectiveDate.Value.Month == month)
                : query.Where(m => m.CalcDate.Year == year && m.CalcDate.Month == month);

            var items = await query
                .OrderBy(m => m.SettlementCode)
                .ThenBy(m => m.TopicCode)
                .ThenBy(m => m.SubtopicDescription)
                .Select(m => new MeitarGy003ListItemDto
                {
                    Id = m.Id,
                    PeriodYear = m.PeriodYear,
                    PeriodMonth = m.PeriodMonth,
                    BeneficiaryCode = m.BeneficiaryCode,
                    CalcDate = m.CalcDate,
                    EffectiveDate = m.EffectiveDate,
                    SettlementCode = m.SettlementCode,
                    CalcCode = m.CalcCode,
                    GrantEligibility = m.GrantEligibility,
                    TopicCode = m.TopicCode,
                    SubtopicDescription = m.SubtopicDescription,
                    ChildrenCount = m.ChildrenCount,
                    Cost = m.Cost,
                    Percent = m.Percent,
                    DiscountPercent = m.DiscountPercent,
                    ParentParticipation = m.ParentParticipation,
                    AuthorityParticipation = m.AuthorityParticipation,
                    TotalPositions = m.TotalPositions,
                    PositionsPercentOfek = m.PositionsPercentOfek,
                    PositionsPercentNonOfek = m.PositionsPercentNonOfek,
                    OfekSeniority = m.OfekSeniority,
                    NonOfekSeniority = m.NonOfekSeniority,
                    RecoveryDaysProfile = m.RecoveryDaysProfile,
                    AgeHours = m.AgeHours,
                    Rank = m.Rank,
                    CalculatedAmount = m.CalculatedAmount,
                    PreviousCalculatedAmount = m.PreviousCalculatedAmount,
                    CalculatedDifference = m.CalculatedDifference
                })
                .ToListAsync();

            var shareCounts = await _shareMatchService.GetMatchCountsAsync(MeitarEntitlementMatchSources.Gy003, items.Select(i => i.Id));
            foreach (var item in items)
                item.ActiveMatchCount = shareCounts.GetValueOrDefault(item.Id);

            return Ok(new { success = true, data = items });
        }

        [HttpGet("gy019")]
        public async Task<IActionResult> GetAllGy019(
            [FromQuery] int year,
            [FromQuery] int month,
            [FromQuery] string? dateField)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var byEffectiveDate = string.Equals(dateField, "effective", StringComparison.OrdinalIgnoreCase);

            var query = _context.MeitarGy019.AsNoTracking();

            query = byEffectiveDate
                ? query.Where(m => m.EffectiveDate != null &&
                                   m.EffectiveDate.Value.Year == year &&
                                   m.EffectiveDate.Value.Month == month)
                : query.Where(m => m.CalcDate.Year == year && m.CalcDate.Month == month);

            var items = await query
                .OrderBy(m => m.SettlementCode)
                .ThenBy(m => m.TopicCode)
                .ThenBy(m => m.SubtopicDescription)
                .Select(m => new MeitarGy019ListItemDto
                {
                    Id = m.Id,
                    PeriodYear = m.PeriodYear,
                    PeriodMonth = m.PeriodMonth,
                    BeneficiaryCode = m.BeneficiaryCode,
                    CalcDate = m.CalcDate,
                    EffectiveDate = m.EffectiveDate,
                    SettlementCode = m.SettlementCode,
                    CalcCode = m.CalcCode,
                    GrantEligibility = m.GrantEligibility,
                    TopicCode = m.TopicCode,
                    SubtopicDescription = m.SubtopicDescription,
                    DeviationChildren = m.DeviationChildren,
                    MandatoryChildrenCount = m.MandatoryChildrenCount,
                    MandatoryKindergartenPositions = m.MandatoryKindergartenPositions,
                    Cost = m.Cost,
                    CalculatedAmount = m.CalculatedAmount,
                    PreviousCalculatedAmount = m.PreviousCalculatedAmount,
                    CalculatedDifference = m.CalculatedDifference
                })
                .ToListAsync();

            var shareCounts = await _shareMatchService.GetMatchCountsAsync(MeitarEntitlementMatchSources.Gy019, items.Select(i => i.Id));
            foreach (var item in items)
                item.ActiveMatchCount = shareCounts.GetValueOrDefault(item.Id);

            return Ok(new { success = true, data = items });
        }

        [HttpGet("gy033")]
        public async Task<IActionResult> GetAllGy033(
            [FromQuery] int year,
            [FromQuery] int month,
            [FromQuery] string? dateField)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var byEffectiveDate = string.Equals(dateField, "effective", StringComparison.OrdinalIgnoreCase);

            var query = _context.MeitarGy033.AsNoTracking();

            query = byEffectiveDate
                ? query.Where(m => m.EffectiveDate != null &&
                                   m.EffectiveDate.Value.Year == year &&
                                   m.EffectiveDate.Value.Month == month)
                : query.Where(m => m.CalcDate.Year == year && m.CalcDate.Month == month);

            var items = await query
                .OrderBy(m => m.SettlementCode)
                .ThenBy(m => m.TopicCode)
                .ThenBy(m => m.SubtopicDescription)
                .Select(m => new MeitarGy033ListItemDto
                {
                    Id = m.Id,
                    PeriodYear = m.PeriodYear,
                    PeriodMonth = m.PeriodMonth,
                    BeneficiaryCode = m.BeneficiaryCode,
                    CalcDate = m.CalcDate,
                    EffectiveDate = m.EffectiveDate,
                    SettlementCode = m.SettlementCode,
                    CalcCode = m.CalcCode,
                    GrantEligibility = m.GrantEligibility,
                    TopicCode = m.TopicCode,
                    SubtopicDescription = m.SubtopicDescription,
                    ReportedPositions = m.ReportedPositions,
                    KindergartenTeachersCount = m.KindergartenTeachersCount,
                    TotalPriorityTeachers = m.TotalPriorityTeachers,
                    Cost = m.Cost,
                    TotalPositions = m.TotalPositions,
                    PositionsPercentOfek = m.PositionsPercentOfek,
                    PositionsPercentNonOfek = m.PositionsPercentNonOfek,
                    OfekSeniority = m.OfekSeniority,
                    NonOfekSeniority = m.NonOfekSeniority,
                    RecoveryDaysProfile = m.RecoveryDaysProfile,
                    AgeHours = m.AgeHours,
                    Rank = m.Rank,
                    CalculatedAmount = m.CalculatedAmount,
                    PreviousCalculatedAmount = m.PreviousCalculatedAmount,
                    CalculatedDifference = m.CalculatedDifference
                })
                .ToListAsync();

            var shareCounts = await _shareMatchService.GetMatchCountsAsync(MeitarEntitlementMatchSources.Gy033, items.Select(i => i.Id));
            foreach (var item in items)
                item.ActiveMatchCount = shareCounts.GetValueOrDefault(item.Id);

            return Ok(new { success = true, data = items });
        }

        [HttpGet("period-exists")]
        public async Task<IActionResult> PeriodExists([FromQuery] int year, [FromQuery] int month)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (month < 1 || month > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var (exists, rowCount, totalCalculated) = await GetPeriodStatsAsync(year, month);
            return Ok(new
            {
                success = true,
                exists,
                rowCount,
                totalCalculated
            });
        }

        [HttpPost("retrieve")]
        public async Task<IActionResult> Retrieve([FromBody] MeitarRetrieveRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            if (request.PeriodMonth < 1 || request.PeriodMonth > 12)
                return BadRequest(new { success = false, message = "חודש לא תקין" });

            var symbolCode = await _meitarDataService.GetSymbolCodeForEntityAsync(entityId);
            if (string.IsNullOrWhiteSpace(symbolCode))
                return BadRequest(new { success = false, message = "לא הוגדר קוד מוטב (symbol_code) לרשות הנוכחית." });

            var result = await RetrieveOnePeriodAsync(
                entityId, userId, symbolCode, request.PeriodYear, request.PeriodMonth, request.ReplaceExisting);

            if (result.Skipped)
            {
                return Conflict(new
                {
                    success = false,
                    periodExists = true,
                    rowCount = result.ExistingRowCount,
                    message = "קיימים נתוני מיתר לתקופה זו. יש לאשר החלפה."
                });
            }

            if (!result.Success)
            {
                if (result.IsBadRequest)
                    return BadRequest(new { success = false, message = result.ErrorMessage });

                return StatusCode(500, new { success = false, message = result.ErrorMessage });
            }

            return Ok(new
            {
                success = true,
                processId = result.ProcessId,
                rowCount = result.RowCount,
                skipped = result.SkippedRows,
                totalCalculated = result.TotalCalculated,
                mucarim = new
                {
                    rowCount = result.MucarimRowCount,
                    skipped = result.MucarimSkipped,
                    totalCalculated = result.MucarimTotalCalculated,
                    error = result.MucarimError
                },
                sharatim = new
                {
                    rowCount = result.SharatimRowCount,
                    skipped = result.SharatimSkipped,
                    totalClassCount = result.SharatimTotalClassCount,
                    error = result.SharatimError
                },
                cheshbonit = new
                {
                    rowCount = result.CheshbonitRowCount,
                    skipped = result.CheshbonitSkipped,
                    totalPaid = result.CheshbonitTotalPaid,
                    error = result.CheshbonitError
                },
                gy003 = new
                {
                    rowCount = result.Gy003RowCount,
                    skipped = result.Gy003Skipped,
                    totalCalculated = result.Gy003TotalCalculated,
                    error = result.Gy003Error
                },
                gy019 = new
                {
                    rowCount = result.Gy019RowCount,
                    skipped = result.Gy019Skipped,
                    totalCalculated = result.Gy019TotalCalculated,
                    error = result.Gy019Error
                },
                gy033 = new
                {
                    rowCount = result.Gy033RowCount,
                    skipped = result.Gy033Skipped,
                    totalCalculated = result.Gy033TotalCalculated,
                    error = result.Gy033Error
                },
                message = result.Message
            });
        }

        [HttpGet("period-exists-range")]
        public async Task<IActionResult> PeriodExistsRange(
            [FromQuery] int fromYear, [FromQuery] int fromMonth,
            [FromQuery] int toYear, [FromQuery] int toMonth)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!TryBuildPeriodRange(fromYear, fromMonth, toYear, toMonth, out var periods, out var rangeError))
                return BadRequest(new { success = false, message = rangeError });

            var periodResults = new List<object>();
            var anyExists = false;
            var totalExistingRows = 0;

            foreach (var (year, month) in periods)
            {
                var (exists, rowCount, totalCalculated) = await GetPeriodStatsAsync(year, month);
                if (exists)
                {
                    anyExists = true;
                    totalExistingRows += rowCount;
                }

                periodResults.Add(new { year, month, exists, rowCount, totalCalculated });
            }

            return Ok(new
            {
                success = true,
                periods = periodResults,
                anyExists,
                totalExistingRows,
                periodCount = periods.Count
            });
        }

        [HttpPost("retrieve-range")]
        public async Task<IActionResult> RetrieveRange([FromBody] MeitarRetrieveRangeRequest request)
        {
            var session = GetCurrentSession();
            if (session == null)
                return Unauthorized(new { success = false, message = "נדרש אימות" });

            if (!int.TryParse(session.EntityId, out int entityId))
                return BadRequest(new { success = false, message = "מזהה רשות לא תקין" });

            int? userId = int.TryParse(session.UserId, out int uid) ? uid : null;

            if (!TryBuildPeriodRange(request.FromYear, request.FromMonth, request.ToYear, request.ToMonth, out var periods, out var rangeError))
                return BadRequest(new { success = false, message = rangeError });

            var symbolCode = await _meitarDataService.GetSymbolCodeForEntityAsync(entityId);
            if (string.IsNullOrWhiteSpace(symbolCode))
                return BadRequest(new { success = false, message = "לא הוגדר קוד מוטב (symbol_code) לרשות הנוכחית." });

            var periodResults = new List<object>();
            var succeededCount = 0;
            var failedCount = 0;
            var skippedCount = 0;

            foreach (var (year, month) in periods)
            {
                var result = await RetrieveOnePeriodAsync(entityId, userId, symbolCode, year, month, request.ReplaceExisting);

                if (result.Skipped)
                {
                    skippedCount++;
                    periodResults.Add(new
                    {
                        year,
                        month,
                        success = false,
                        skipped = true,
                        message = $"קיימים כבר {result.ExistingRowCount} שורות לתקופה זו — דולג."
                    });
                    continue;
                }

                if (!result.Success)
                {
                    failedCount++;
                    periodResults.Add(new { year, month, success = false, skipped = false, message = result.ErrorMessage });
                    continue;
                }

                succeededCount++;
                periodResults.Add(new
                {
                    year,
                    month,
                    success = true,
                    skipped = false,
                    rowCount = result.RowCount,
                    mucarimRowCount = result.MucarimRowCount,
                    sharatimRowCount = result.SharatimRowCount,
                    cheshbonitRowCount = result.CheshbonitRowCount,
                    gy003RowCount = result.Gy003RowCount,
                    gy019RowCount = result.Gy019RowCount,
                    gy033RowCount = result.Gy033RowCount,
                    message = result.Message
                });
            }

            var message = $"טווח {periods.Count} תקופות: הושלמו {succeededCount}, נכשלו {failedCount}, דולגו {skippedCount}.";

            return Ok(new
            {
                success = failedCount == 0,
                periodCount = periods.Count,
                succeededCount,
                failedCount,
                skippedCount,
                periods = periodResults,
                message
            });
        }

        private static bool TryBuildPeriodRange(
            int fromYear, int fromMonth, int toYear, int toMonth,
            out List<(int Year, int Month)> periods, out string? error)
        {
            const int maxPeriods = 24;
            periods = new List<(int, int)>();
            error = null;

            if (fromMonth < 1 || fromMonth > 12 || toMonth < 1 || toMonth > 12)
            {
                error = "חודש לא תקין";
                return false;
            }

            var fromKey = fromYear * 12 + (fromMonth - 1);
            var toKey = toYear * 12 + (toMonth - 1);

            if (fromKey > toKey)
            {
                error = "תקופת ההתחלה חייבת להיות לפני או שווה לתקופת הסיום";
                return false;
            }

            var count = toKey - fromKey + 1;
            if (count > maxPeriods)
            {
                error = $"טווח התקופות ארוך מדי (מקסימום {maxPeriods} חודשים)";
                return false;
            }

            for (var key = fromKey; key <= toKey; key++)
            {
                var year = key / 12;
                var month = key % 12 + 1;
                periods.Add((year, month));
            }

            return true;
        }

        private async Task<PeriodRetrieveResult> RetrieveOnePeriodAsync(
            int entityId, int? userId, string symbolCode, int year, int month, bool replaceExisting)
        {
            var (exists, existingCount, _) = await GetPeriodStatsAsync(year, month);
            if (exists && !replaceExisting)
            {
                return PeriodRetrieveResult.Skip(existingCount);
            }

            try
            {
                var queryResult = await _meitarDataService.QueryMutavimForSymbolAndPeriodAsync(symbolCode, year, month);

                if (!queryResult.Success)
                {
                    return PeriodRetrieveResult.Failure(
                        queryResult.Message ?? "שליפת נתוני מיתר נכשלה.", isBadRequest: true);
                }

                var now = DateTime.UtcNow;
                var process = new MeitarRetrieveProcess
                {
                    EntityId = entityId,
                    PeriodYear = year,
                    PeriodMonth = month,
                    Source = "meitar",
                    CreatedAt = now,
                    UserId = userId,
                    UpdatedAt = now,
                    UpdateUser = userId
                };
                _context.MeitarRetrieveProcesses.Add(process);
                await _context.SaveChangesAsync();

                if (replaceExisting && exists)
                {
                    var oldRows = await _context.MeitarMutavim
                        .Where(m => m.PeriodYear == year && m.PeriodMonth == month)
                        .ToListAsync();
                    if (oldRows.Count > 0)
                    {
                        _context.MeitarMutavim.RemoveRange(oldRows);
                        await _context.SaveChangesAsync();
                    }
                }

                decimal sum = 0;
                var inserted = 0;
                var skipped = 0;

                foreach (var row in queryResult.Rows)
                {
                    if (!TryMapRow(row, out var mapped))
                    {
                        skipped++;
                        continue;
                    }

                    sum += mapped.CalculatedAmount;
                    _context.MeitarMutavim.Add(new MeitarMutavim
                    {
                        EntityId = entityId,
                        PeriodYear = year,
                        PeriodMonth = month,
                        BeneficiaryCode = mapped.BeneficiaryCode,
                        CalcDate = mapped.CalcDate,
                        EffectiveDate = mapped.EffectiveDate,
                        TopicCode = mapped.TopicCode,
                        TopicDescription = mapped.TopicDescription,
                        UnitCount = mapped.UnitCount,
                        Cost = mapped.Cost,
                        ParticipationPercent = mapped.ParticipationPercent,
                        CalculatedAmount = mapped.CalculatedAmount,
                        PreviousCalculatedAmount = mapped.PreviousCalculatedAmount,
                        CalculatedDifference = mapped.CalculatedDifference,
                        ProcessId = process.Id,
                        CreatedAt = now,
                        UserId = userId,
                        UpdatedAt = now,
                        UpdateUser = userId
                    });
                    inserted++;
                }

                process.RowCount = inserted;
                process.TotalCalculatedSum = sum;

                // MUCARIM is best-effort: a missing filter config or a failed query must not fail MUTAVIM.
                decimal mucarimSum = 0;
                var mucarimInserted = 0;
                var mucarimSkipped = 0;
                string? mucarimError = null;

                try
                {
                    if (replaceExisting && exists)
                    {
                        var oldMucarimRows = await _context.MeitarMucarim
                            .Where(m => m.PeriodYear == year && m.PeriodMonth == month)
                            .ToListAsync();
                        if (oldMucarimRows.Count > 0)
                        {
                            _context.MeitarMucarim.RemoveRange(oldMucarimRows);
                            await _context.SaveChangesAsync();
                        }
                    }

                    var mucarimResult = await _meitarDataService.QueryMucarimForSymbolAndPeriodAsync(symbolCode, year, month);

                    _logger.LogInformation(
                        "MUCARIM retrieve for process {ProcessId}: Success={Success}, RowCount={RowCount}, Message={Message}",
                        process.Id, mucarimResult.Success, mucarimResult.RowCount, mucarimResult.Message);

                    if (!mucarimResult.Success)
                    {
                        mucarimError = mucarimResult.Message ?? "שליפת נתוני מוכרים (MUCARIM) נכשלה.";
                    }
                    else
                    {
                        foreach (var row in mucarimResult.Rows)
                        {
                            if (!TryMapMucarimRow(row, out var mappedMucarim))
                            {
                                mucarimSkipped++;
                                continue;
                            }

                            mucarimSum += mappedMucarim.CalculatedAmount;
                            _context.MeitarMucarim.Add(new MeitarMucarim
                            {
                                EntityId = entityId,
                                PeriodYear = year,
                                PeriodMonth = month,
                                BeneficiaryCode = mappedMucarim.BeneficiaryCode,
                                CalcDate = mappedMucarim.CalcDate,
                                EffectiveDate = mappedMucarim.EffectiveDate,
                                InstitutionCode = mappedMucarim.InstitutionCode,
                                InstitutionName = mappedMucarim.InstitutionName,
                                TopicCode = mappedMucarim.TopicCode,
                                TopicDescription = mappedMucarim.TopicDescription,
                                Status = mappedMucarim.Status,
                                UnitCount = mappedMucarim.UnitCount,
                                Percent = mappedMucarim.Percent,
                                Cost = mappedMucarim.Cost,
                                CalculatedAmount = mappedMucarim.CalculatedAmount,
                                PreviousCalculatedAmount = mappedMucarim.PreviousCalculatedAmount,
                                CalculatedDifference = mappedMucarim.CalculatedDifference,
                                UnitDescription = mappedMucarim.UnitDescription,
                                ProcessId = process.Id,
                                CreatedAt = now,
                                UserId = userId,
                                UpdatedAt = now,
                                UpdateUser = userId
                            });
                            mucarimInserted++;
                        }

                        _logger.LogInformation(
                            "MUCARIM retrieve for process {ProcessId}: mapped {Inserted} row(s), skipped {Skipped} row(s) out of {RawCount} returned",
                            process.Id, mucarimInserted, mucarimSkipped, mucarimResult.RowCount);
                    }
                }
                catch (InvalidOperationException ex)
                {
                    mucarimError = ex.Message;
                    _logger.LogWarning(ex, "MUCARIM retrieve skipped (best-effort) for process {ProcessId}", process.Id);
                }
                catch (Exception ex)
                {
                    mucarimError = "שגיאה בשליפת נתוני מוכרים (MUCARIM).";
                    _logger.LogError(ex, "MUCARIM retrieve failed unexpectedly (best-effort) for process {ProcessId}", process.Id);
                }

                process.MucarimRowCount = mucarimInserted;
                process.MucarimTotalCalculatedSum = mucarimSum;
                process.MucarimError = mucarimError;

                // SHARATIM is best-effort too: special-needs class counts per school, one row per
                // school per month (TopicCode 107, kept only when effective_date == calc_date).
                var sharatimSum = 0;
                var sharatimInserted = 0;
                var sharatimSkipped = 0;
                string? sharatimError = null;

                try
                {
                    if (replaceExisting && exists)
                    {
                        var oldSharatimRows = await _context.MeitarSharatim
                            .Where(m => m.PeriodYear == year && m.PeriodMonth == month)
                            .ToListAsync();
                        if (oldSharatimRows.Count > 0)
                        {
                            _context.MeitarSharatim.RemoveRange(oldSharatimRows);
                            await _context.SaveChangesAsync();
                        }
                    }

                    var sharatimResult = await _meitarDataService.QuerySharatimForSymbolAndPeriodAsync(symbolCode, year, month);

                    _logger.LogInformation(
                        "SHARATIM retrieve for process {ProcessId}: Success={Success}, RowCount={RowCount}, Message={Message}",
                        process.Id, sharatimResult.Success, sharatimResult.RowCount, sharatimResult.Message);

                    if (!sharatimResult.Success)
                    {
                        sharatimError = sharatimResult.Message ?? "שליפת נתוני שרתים (SHARATIM) נכשלה.";
                    }
                    else
                    {
                        var yearRoster = await _context.InstitutionYearSettings
                            .AsNoTracking()
                            .Where(s => s.Symbol != null && s.Symbol != string.Empty)
                            .Select(s => new { s.InstitutionId, s.Symbol, s.HebrewYearId })
                            .ToListAsync();
                        var rosterByYearSymbol = yearRoster
                            .GroupBy(s => (s.HebrewYearId, Symbol: NormalizeSymbol(s.Symbol!)))
                            .ToDictionary(g => g.Key, g => g.First().InstitutionId);

                        // Fallback: master institutions when no year roster match
                        var masterBySymbol = (await _context.Institutions
                            .AsNoTracking()
                            .Where(i => i.Symbol != null && i.Symbol != string.Empty)
                            .Select(i => new { i.Id, i.Symbol })
                            .ToListAsync())
                            .GroupBy(i => NormalizeSymbol(i.Symbol!), StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

                        var hebrewYears = await _sharedContext.HebrewYears
                            .AsNoTracking()
                            .Where(y => y.StartDate != null && y.EndDate != null)
                            .ToListAsync();

                        foreach (var row in sharatimResult.Rows)
                        {
                            if (!TryMapSharatimRow(row, out var mappedSharatim))
                            {
                                sharatimSkipped++;
                                continue;
                            }

                            var hebrewYearId = hebrewYears
                                .FirstOrDefault(y => y.StartDate!.Value <= mappedSharatim.EffectiveDate &&
                                                      mappedSharatim.EffectiveDate <= y.EndDate!.Value)
                                ?.Id;

                            int? institutionId = null;
                            if (!string.IsNullOrWhiteSpace(mappedSharatim.InstitutionCode))
                            {
                                var normalized = NormalizeSymbol(mappedSharatim.InstitutionCode);
                                if (hebrewYearId.HasValue &&
                                    rosterByYearSymbol.TryGetValue((hebrewYearId.Value, normalized), out var yearMatchedId))
                                {
                                    institutionId = yearMatchedId;
                                }
                                else if (masterBySymbol.TryGetValue(normalized, out var masterMatchedId))
                                {
                                    institutionId = masterMatchedId;
                                }
                            }

                            sharatimSum += mappedSharatim.ClassCount;
                            _context.MeitarSharatim.Add(new MeitarSharatim
                            {
                                EntityId = entityId,
                                PeriodYear = year,
                                PeriodMonth = month,
                                CalcDate = mappedSharatim.CalcDate,
                                EffectiveDate = mappedSharatim.EffectiveDate,
                                InstitutionCode = mappedSharatim.InstitutionCode,
                                InstitutionName = mappedSharatim.InstitutionName,
                                TopicCode = mappedSharatim.TopicCode,
                                ClassCount = mappedSharatim.ClassCount,
                                InstitutionId = institutionId,
                                HebrewYearId = hebrewYearId,
                                ProcessId = process.Id,
                                CreatedAt = now,
                                UserId = userId,
                                UpdatedAt = now,
                                UpdateUser = userId
                            });
                            sharatimInserted++;
                        }

                        _logger.LogInformation(
                            "SHARATIM retrieve for process {ProcessId}: mapped {Inserted} row(s), skipped {Skipped} row(s) out of {RawCount} returned",
                            process.Id, sharatimInserted, sharatimSkipped, sharatimResult.RowCount);
                    }
                }
                catch (InvalidOperationException ex)
                {
                    sharatimError = ex.Message;
                    _logger.LogWarning(ex, "SHARATIM retrieve skipped (best-effort) for process {ProcessId}", process.Id);
                }
                catch (Exception ex)
                {
                    sharatimError = "שגיאה בשליפת נתוני שרתים (SHARATIM).";
                    _logger.LogError(ex, "SHARATIM retrieve failed unexpectedly (best-effort) for process {ProcessId}", process.Id);
                }

                process.SharatimRowCount = sharatimInserted;
                process.SharatimTotalClassCount = sharatimSum;
                process.SharatimError = sharatimError;

                // CHESHBONIT is best-effort: invoice rows; PaidAmount feeds month summaries.
                decimal cheshbonitPaidSum = 0;
                var cheshbonitInserted = 0;
                var cheshbonitSkipped = 0;
                string? cheshbonitError = null;

                try
                {
                    if (replaceExisting && exists)
                    {
                        var oldCheshbonitRows = await _context.MeitarCheshbonit
                            .Where(m => m.PeriodYear == year && m.PeriodMonth == month)
                            .ToListAsync();
                        if (oldCheshbonitRows.Count > 0)
                        {
                            _context.MeitarCheshbonit.RemoveRange(oldCheshbonitRows);
                            await _context.SaveChangesAsync();
                        }
                    }

                    var cheshbonitResult = await _meitarDataService.QueryCheshbonitForSymbolAndPeriodAsync(symbolCode, year, month);

                    _logger.LogInformation(
                        "CHESHBONIT retrieve for process {ProcessId}: Success={Success}, RowCount={RowCount}, Message={Message}",
                        process.Id, cheshbonitResult.Success, cheshbonitResult.RowCount, cheshbonitResult.Message);

                    if (!cheshbonitResult.Success)
                    {
                        cheshbonitError = cheshbonitResult.Message ?? "שליפת נתוני חשבונית (CHESHBONIT) נכשלה.";
                    }
                    else
                    {
                        foreach (var row in cheshbonitResult.Rows)
                        {
                            if (!TryMapCheshbonitRow(row, out var mappedCheshbonit))
                            {
                                cheshbonitSkipped++;
                                continue;
                            }

                            cheshbonitPaidSum += mappedCheshbonit.PaidAmount ?? 0;
                            _context.MeitarCheshbonit.Add(new MeitarCheshbonit
                            {
                                EntityId = entityId,
                                PeriodYear = year,
                                PeriodMonth = month,
                                BeneficiaryCode = mappedCheshbonit.BeneficiaryCode,
                                CalcDate = mappedCheshbonit.CalcDate,
                                EffectiveDate = mappedCheshbonit.EffectiveDate,
                                AccountingUnit = mappedCheshbonit.AccountingUnit,
                                TopicCode = mappedCheshbonit.TopicCode,
                                TopicDescription = mappedCheshbonit.TopicDescription,
                                TotalDue = mappedCheshbonit.TotalDue,
                                PaidAmount = mappedCheshbonit.PaidAmount,
                                PaymentDifference = mappedCheshbonit.PaymentDifference,
                                DebtBalance = mappedCheshbonit.DebtBalance,
                                MonthlyExecutionBalance = mappedCheshbonit.MonthlyExecutionBalance,
                                Notes = mappedCheshbonit.Notes,
                                ProcessId = process.Id,
                                CreatedAt = now,
                                UserId = userId,
                                UpdatedAt = now,
                                UpdateUser = userId
                            });
                            cheshbonitInserted++;
                        }

                        _logger.LogInformation(
                            "CHESHBONIT retrieve for process {ProcessId}: mapped {Inserted} row(s), skipped {Skipped} row(s) out of {RawCount} returned",
                            process.Id, cheshbonitInserted, cheshbonitSkipped, cheshbonitResult.RowCount);
                    }
                }
                catch (InvalidOperationException ex)
                {
                    cheshbonitError = ex.Message;
                    _logger.LogWarning(ex, "CHESHBONIT retrieve skipped (best-effort) for process {ProcessId}", process.Id);
                }
                catch (Exception ex)
                {
                    cheshbonitError = "שגיאה בשליפת נתוני חשבונית (CHESHBONIT).";
                    _logger.LogError(ex, "CHESHBONIT retrieve failed unexpectedly (best-effort) for process {ProcessId}", process.Id);
                }

                process.CheshbonitRowCount = cheshbonitInserted;
                process.CheshbonitTotalPaidSum = cheshbonitPaidSum;
                process.CheshbonitError = cheshbonitError;

                var gy003 = await RetrieveGy003Async(
                    entityId, userId, symbolCode, year, month, replaceExisting && exists, process.Id, now);
                process.Gy003RowCount = gy003.Inserted;
                process.Gy003TotalCalculatedSum = gy003.Sum;
                process.Gy003Error = gy003.Error;

                var gy019 = await RetrieveGy019Async(
                    entityId, userId, symbolCode, year, month, replaceExisting && exists, process.Id, now);
                process.Gy019RowCount = gy019.Inserted;
                process.Gy019TotalCalculatedSum = gy019.Sum;
                process.Gy019Error = gy019.Error;

                var gy033 = await RetrieveGy033Async(
                    entityId, userId, symbolCode, year, month, replaceExisting && exists, process.Id, now);
                process.Gy033RowCount = gy033.Inserted;
                process.Gy033TotalCalculatedSum = gy033.Sum;
                process.Gy033Error = gy033.Error;

                process.UpdatedAt = DateTime.UtcNow;
                process.UpdateUser = userId;
                await _context.SaveChangesAsync();

                // Run MUCARIM entitlement matching before month-summary rebuild so a rebuild
                // failure cannot skip rematch after replace-retrieve wiped prior match rows.
                string? mucarimMatchError = null;
                int? mucarimMatchedCount = null;
                if (mucarimError == null && mucarimInserted > 0)
                {
                    try
                    {
                        var matchResult = await _mucarimMatchService.MatchPeriodAsync(
                            entityId, year, month, userId,
                            MeitarEntitlementMatchTriggers.Retrieve);
                        mucarimMatchedCount = matchResult.MatchedCount;
                    }
                    catch (Exception matchEx)
                    {
                        mucarimMatchError = "התאמת זכאויות למוכרים נכשלה.";
                        _logger.LogError(matchEx,
                            "MUCARIM entitlement matching failed after retrieve for process {ProcessId} (best-effort)",
                            process.Id);
                    }
                }

                var shareMessage = "";
                foreach (var (source, label, count) in new[]
                {
                    (MeitarEntitlementMatchSources.Mutavim, "מוטבים", inserted),
                    (MeitarEntitlementMatchSources.Gy003, "GY003", gy003.Inserted),
                    (MeitarEntitlementMatchSources.Gy019, "GY019", gy019.Inserted),
                    (MeitarEntitlementMatchSources.Gy033, "GY033", gy033.Inserted)
                })
                {
                    if (count <= 0)
                        continue;
                    try
                    {
                        var shareResult = await _shareMatchService.MatchPeriodAsync(
                            entityId, source, year, month, userId, MeitarEntitlementMatchTriggers.Retrieve);
                        shareMessage += $"\nהתאמת זכאויות {label}: {shareResult.MatchedCount} התאמות.";
                    }
                    catch (Exception matchEx)
                    {
                        shareMessage += $"\nהתאמת זכאויות {label} נכשלה.";
                        _logger.LogError(matchEx,
                            "{Source} entitlement matching failed after retrieve for process {ProcessId} (best-effort)",
                            source, process.Id);
                    }
                }

                try
                {
                    await _comparisonService.RebuildMeitarProcessAsync(process.Id, userId);
                }
                catch (Exception rebuildEx)
                {
                    _logger.LogError(rebuildEx,
                        "Meitar month-summary rebuild failed after retrieve for process {ProcessId}",
                        process.Id);
                }

                var message = skipped > 0
                    ? $"מוטבים: נשלפו {inserted} שורות ({skipped} דולגו)."
                    : $"מוטבים: נשלפו {inserted} שורות בהצלחה.";
                message += mucarimError != null
                    ? $"\nמוכרים: לא נשלפו — {mucarimError}"
                    : mucarimSkipped > 0
                        ? $"\nמוכרים: נשלפו {mucarimInserted} שורות ({mucarimSkipped} דולגו)."
                        : $"\nמוכרים: נשלפו {mucarimInserted} שורות בהצלחה.";
                if (mucarimMatchError != null)
                    message += $"\nהתאמת זכאויות: {mucarimMatchError}";
                else if (mucarimMatchedCount.HasValue)
                    message += $"\nהתאמת זכאויות: {mucarimMatchedCount.Value} התאמות.";
                message += sharatimError != null
                    ? $"\nשרתים: לא נשלפו — {sharatimError}"
                    : sharatimSkipped > 0
                        ? $"\nשרתים: נשלפו {sharatimInserted} שורות ({sharatimSkipped} דולגו)."
                        : $"\nשרתים: נשלפו {sharatimInserted} שורות בהצלחה.";
                message += cheshbonitError != null
                    ? $"\nחשבונית: לא נשלפו — {cheshbonitError}"
                    : cheshbonitSkipped > 0
                        ? $"\nחשבונית: נשלפו {cheshbonitInserted} שורות ({cheshbonitSkipped} דולגו)."
                        : $"\nחשבונית: נשלפו {cheshbonitInserted} שורות בהצלחה.";
                message += FormatGyRetrieveMessage("GY003", gy003);
                message += FormatGyRetrieveMessage("GY019", gy019);
                message += FormatGyRetrieveMessage("GY033", gy033);
                message += shareMessage;

                return PeriodRetrieveResult.SuccessResult(
                    process.Id, inserted, skipped, sum,
                    mucarimInserted, mucarimSkipped, mucarimSum, mucarimError,
                    sharatimInserted, sharatimSkipped, sharatimSum, sharatimError,
                    cheshbonitInserted, cheshbonitSkipped, cheshbonitPaidSum, cheshbonitError,
                    gy003.Inserted, gy003.Skipped, gy003.Sum, gy003.Error,
                    gy019.Inserted, gy019.Skipped, gy019.Sum, gy019.Error,
                    gy033.Inserted, gy033.Skipped, gy033.Sum, gy033.Error,
                    message);
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Meitar retrieve validation/business failure for period {Year}/{Month}", year, month);
                return PeriodRetrieveResult.Failure(ex.Message, isBadRequest: true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Meitar retrieve failed for period {Year}/{Month}", year, month);
                return PeriodRetrieveResult.Failure("שגיאה בשליפת נתוני מיתר", isBadRequest: false);
            }
        }

        private sealed class PeriodRetrieveResult
        {
            public bool Success { get; private init; }
            public bool Skipped { get; private init; }
            public bool IsBadRequest { get; private init; }
            public int ExistingRowCount { get; private init; }
            public int? ProcessId { get; private init; }
            public int RowCount { get; private init; }
            public int SkippedRows { get; private init; }
            public decimal TotalCalculated { get; private init; }
            public int MucarimRowCount { get; private init; }
            public int MucarimSkipped { get; private init; }
            public decimal MucarimTotalCalculated { get; private init; }
            public string? MucarimError { get; private init; }
            public int SharatimRowCount { get; private init; }
            public int SharatimSkipped { get; private init; }
            public int SharatimTotalClassCount { get; private init; }
            public string? SharatimError { get; private init; }
            public int CheshbonitRowCount { get; private init; }
            public int CheshbonitSkipped { get; private init; }
            public decimal CheshbonitTotalPaid { get; private init; }
            public string? CheshbonitError { get; private init; }
            public int Gy003RowCount { get; private init; }
            public int Gy003Skipped { get; private init; }
            public decimal Gy003TotalCalculated { get; private init; }
            public string? Gy003Error { get; private init; }
            public int Gy019RowCount { get; private init; }
            public int Gy019Skipped { get; private init; }
            public decimal Gy019TotalCalculated { get; private init; }
            public string? Gy019Error { get; private init; }
            public int Gy033RowCount { get; private init; }
            public int Gy033Skipped { get; private init; }
            public decimal Gy033TotalCalculated { get; private init; }
            public string? Gy033Error { get; private init; }
            public string? ErrorMessage { get; private init; }
            public string Message { get; private init; } = string.Empty;

            public static PeriodRetrieveResult Skip(int existingRowCount) => new()
            {
                Skipped = true,
                ExistingRowCount = existingRowCount
            };

            public static PeriodRetrieveResult Failure(string message, bool isBadRequest) => new()
            {
                Success = false,
                IsBadRequest = isBadRequest,
                ErrorMessage = message
            };

            public static PeriodRetrieveResult SuccessResult(
                int processId, int rowCount, int skippedRows, decimal totalCalculated,
                int mucarimRowCount, int mucarimSkipped, decimal mucarimTotalCalculated, string? mucarimError,
                int sharatimRowCount, int sharatimSkipped, int sharatimTotalClassCount, string? sharatimError,
                int cheshbonitRowCount, int cheshbonitSkipped, decimal cheshbonitTotalPaid, string? cheshbonitError,
                int gy003RowCount, int gy003Skipped, decimal gy003TotalCalculated, string? gy003Error,
                int gy019RowCount, int gy019Skipped, decimal gy019TotalCalculated, string? gy019Error,
                int gy033RowCount, int gy033Skipped, decimal gy033TotalCalculated, string? gy033Error,
                string message) => new()
            {
                Success = true,
                ProcessId = processId,
                RowCount = rowCount,
                SkippedRows = skippedRows,
                TotalCalculated = totalCalculated,
                MucarimRowCount = mucarimRowCount,
                MucarimSkipped = mucarimSkipped,
                MucarimTotalCalculated = mucarimTotalCalculated,
                MucarimError = mucarimError,
                SharatimRowCount = sharatimRowCount,
                SharatimSkipped = sharatimSkipped,
                SharatimTotalClassCount = sharatimTotalClassCount,
                SharatimError = sharatimError,
                CheshbonitRowCount = cheshbonitRowCount,
                CheshbonitSkipped = cheshbonitSkipped,
                CheshbonitTotalPaid = cheshbonitTotalPaid,
                CheshbonitError = cheshbonitError,
                Gy003RowCount = gy003RowCount,
                Gy003Skipped = gy003Skipped,
                Gy003TotalCalculated = gy003TotalCalculated,
                Gy003Error = gy003Error,
                Gy019RowCount = gy019RowCount,
                Gy019Skipped = gy019Skipped,
                Gy019TotalCalculated = gy019TotalCalculated,
                Gy019Error = gy019Error,
                Gy033RowCount = gy033RowCount,
                Gy033Skipped = gy033Skipped,
                Gy033TotalCalculated = gy033TotalCalculated,
                Gy033Error = gy033Error,
                Message = message
            };
        }

        private sealed record GyRetrieveOutcome(int Inserted, int Skipped, decimal Sum, string? Error);

        private static string FormatGyRetrieveMessage(string fileName, GyRetrieveOutcome outcome) =>
            outcome.Error != null
                ? $"\n{fileName}: לא נשלפו — {outcome.Error}"
                : outcome.Skipped > 0
                    ? $"\n{fileName}: נשלפו {outcome.Inserted} שורות ({outcome.Skipped} דולגו)."
                    : $"\n{fileName}: נשלפו {outcome.Inserted} שורות בהצלחה.";

        private async Task<GyRetrieveOutcome> RetrieveGy003Async(
            int entityId, int? userId, string symbolCode, int year, int month,
            bool replaceExisting, int processId, DateTime now)
        {
            decimal sum = 0;
            var inserted = 0;
            var skipped = 0;
            string? error = null;

            try
            {
                if (replaceExisting)
                {
                    var oldRows = await _context.MeitarGy003
                        .Where(m => m.PeriodYear == year && m.PeriodMonth == month)
                        .ToListAsync();
                    if (oldRows.Count > 0)
                    {
                        _context.MeitarGy003.RemoveRange(oldRows);
                        await _context.SaveChangesAsync();
                    }
                }

                var result = await _meitarDataService.QueryGy003ForSymbolAndPeriodAsync(symbolCode, year, month);
                _logger.LogInformation(
                    "GY003 retrieve for process {ProcessId}: Success={Success}, RowCount={RowCount}, Message={Message}",
                    processId, result.Success, result.RowCount, result.Message);

                if (!result.Success)
                {
                    error = result.Message ?? "שליפת נתוני GY003 נכשלה.";
                }
                else
                {
                    foreach (var row in result.Rows)
                    {
                        if (!TryMapGy003Row(row, out var mapped))
                        {
                            skipped++;
                            continue;
                        }

                        sum += mapped.CalculatedAmount;
                        _context.MeitarGy003.Add(new MeitarGy003
                        {
                            EntityId = entityId,
                            PeriodYear = year,
                            PeriodMonth = month,
                            BeneficiaryCode = mapped.BeneficiaryCode,
                            CalcDate = mapped.CalcDate,
                            EffectiveDate = mapped.EffectiveDate,
                            SettlementCode = mapped.SettlementCode,
                            CalcCode = mapped.CalcCode,
                            GrantEligibility = mapped.GrantEligibility,
                            TopicCode = mapped.TopicCode,
                            SubtopicDescription = mapped.SubtopicDescription,
                            ChildrenCount = mapped.ChildrenCount,
                            Cost = mapped.Cost,
                            Percent = mapped.Percent,
                            DiscountPercent = mapped.DiscountPercent,
                            ParentParticipation = mapped.ParentParticipation,
                            AuthorityParticipation = mapped.AuthorityParticipation,
                            TotalPositions = mapped.TotalPositions,
                            PositionsPercentOfek = mapped.PositionsPercentOfek,
                            PositionsPercentNonOfek = mapped.PositionsPercentNonOfek,
                            OfekSeniority = mapped.OfekSeniority,
                            NonOfekSeniority = mapped.NonOfekSeniority,
                            RecoveryDaysProfile = mapped.RecoveryDaysProfile,
                            AgeHours = mapped.AgeHours,
                            Rank = mapped.Rank,
                            CalculatedAmount = mapped.CalculatedAmount,
                            PreviousCalculatedAmount = mapped.PreviousCalculatedAmount,
                            CalculatedDifference = mapped.CalculatedDifference,
                            ProcessId = processId,
                            CreatedAt = now,
                            UserId = userId,
                            UpdatedAt = now,
                            UpdateUser = userId
                        });
                        inserted++;
                    }

                    _logger.LogInformation(
                        "GY003 retrieve for process {ProcessId}: mapped {Inserted} row(s), skipped {Skipped} row(s) out of {RawCount} returned",
                        processId, inserted, skipped, result.RowCount);
                }
            }
            catch (InvalidOperationException ex)
            {
                error = ex.Message;
                _logger.LogWarning(ex, "GY003 retrieve skipped (best-effort) for process {ProcessId}", processId);
            }
            catch (Exception ex)
            {
                error = "שגיאה בשליפת נתוני GY003.";
                _logger.LogError(ex, "GY003 retrieve failed unexpectedly (best-effort) for process {ProcessId}", processId);
            }

            return new GyRetrieveOutcome(inserted, skipped, sum, error);
        }

        private async Task<GyRetrieveOutcome> RetrieveGy019Async(
            int entityId, int? userId, string symbolCode, int year, int month,
            bool replaceExisting, int processId, DateTime now)
        {
            decimal sum = 0;
            var inserted = 0;
            var skipped = 0;
            string? error = null;

            try
            {
                if (replaceExisting)
                {
                    var oldRows = await _context.MeitarGy019
                        .Where(m => m.PeriodYear == year && m.PeriodMonth == month)
                        .ToListAsync();
                    if (oldRows.Count > 0)
                    {
                        _context.MeitarGy019.RemoveRange(oldRows);
                        await _context.SaveChangesAsync();
                    }
                }

                var result = await _meitarDataService.QueryGy019ForSymbolAndPeriodAsync(symbolCode, year, month);
                _logger.LogInformation(
                    "GY019 retrieve for process {ProcessId}: Success={Success}, RowCount={RowCount}, Message={Message}",
                    processId, result.Success, result.RowCount, result.Message);

                if (!result.Success)
                {
                    error = result.Message ?? "שליפת נתוני GY019 נכשלה.";
                }
                else
                {
                    foreach (var row in result.Rows)
                    {
                        if (!TryMapGy019Row(row, out var mapped))
                        {
                            skipped++;
                            continue;
                        }

                        sum += mapped.CalculatedAmount;
                        _context.MeitarGy019.Add(new MeitarGy019
                        {
                            EntityId = entityId,
                            PeriodYear = year,
                            PeriodMonth = month,
                            BeneficiaryCode = mapped.BeneficiaryCode,
                            CalcDate = mapped.CalcDate,
                            EffectiveDate = mapped.EffectiveDate,
                            SettlementCode = mapped.SettlementCode,
                            CalcCode = mapped.CalcCode,
                            GrantEligibility = mapped.GrantEligibility,
                            TopicCode = mapped.TopicCode,
                            SubtopicDescription = mapped.SubtopicDescription,
                            DeviationChildren = mapped.DeviationChildren,
                            MandatoryChildrenCount = mapped.MandatoryChildrenCount,
                            MandatoryKindergartenPositions = mapped.MandatoryKindergartenPositions,
                            Cost = mapped.Cost,
                            CalculatedAmount = mapped.CalculatedAmount,
                            PreviousCalculatedAmount = mapped.PreviousCalculatedAmount,
                            CalculatedDifference = mapped.CalculatedDifference,
                            ProcessId = processId,
                            CreatedAt = now,
                            UserId = userId,
                            UpdatedAt = now,
                            UpdateUser = userId
                        });
                        inserted++;
                    }

                    _logger.LogInformation(
                        "GY019 retrieve for process {ProcessId}: mapped {Inserted} row(s), skipped {Skipped} row(s) out of {RawCount} returned",
                        processId, inserted, skipped, result.RowCount);
                }
            }
            catch (InvalidOperationException ex)
            {
                error = ex.Message;
                _logger.LogWarning(ex, "GY019 retrieve skipped (best-effort) for process {ProcessId}", processId);
            }
            catch (Exception ex)
            {
                error = "שגיאה בשליפת נתוני GY019.";
                _logger.LogError(ex, "GY019 retrieve failed unexpectedly (best-effort) for process {ProcessId}", processId);
            }

            return new GyRetrieveOutcome(inserted, skipped, sum, error);
        }

        private async Task<GyRetrieveOutcome> RetrieveGy033Async(
            int entityId, int? userId, string symbolCode, int year, int month,
            bool replaceExisting, int processId, DateTime now)
        {
            decimal sum = 0;
            var inserted = 0;
            var skipped = 0;
            string? error = null;

            try
            {
                if (replaceExisting)
                {
                    var oldRows = await _context.MeitarGy033
                        .Where(m => m.PeriodYear == year && m.PeriodMonth == month)
                        .ToListAsync();
                    if (oldRows.Count > 0)
                    {
                        _context.MeitarGy033.RemoveRange(oldRows);
                        await _context.SaveChangesAsync();
                    }
                }

                var result = await _meitarDataService.QueryGy033ForSymbolAndPeriodAsync(symbolCode, year, month);
                _logger.LogInformation(
                    "GY033 retrieve for process {ProcessId}: Success={Success}, RowCount={RowCount}, Message={Message}",
                    processId, result.Success, result.RowCount, result.Message);

                if (!result.Success)
                {
                    error = result.Message ?? "שליפת נתוני GY033 נכשלה.";
                }
                else
                {
                    foreach (var row in result.Rows)
                    {
                        if (!TryMapGy033Row(row, out var mapped))
                        {
                            skipped++;
                            continue;
                        }

                        sum += mapped.CalculatedAmount;
                        _context.MeitarGy033.Add(new MeitarGy033
                        {
                            EntityId = entityId,
                            PeriodYear = year,
                            PeriodMonth = month,
                            BeneficiaryCode = mapped.BeneficiaryCode,
                            CalcDate = mapped.CalcDate,
                            EffectiveDate = mapped.EffectiveDate,
                            SettlementCode = mapped.SettlementCode,
                            CalcCode = mapped.CalcCode,
                            GrantEligibility = mapped.GrantEligibility,
                            TopicCode = mapped.TopicCode,
                            SubtopicDescription = mapped.SubtopicDescription,
                            ReportedPositions = mapped.ReportedPositions,
                            KindergartenTeachersCount = mapped.KindergartenTeachersCount,
                            TotalPriorityTeachers = mapped.TotalPriorityTeachers,
                            Cost = mapped.Cost,
                            TotalPositions = mapped.TotalPositions,
                            PositionsPercentOfek = mapped.PositionsPercentOfek,
                            PositionsPercentNonOfek = mapped.PositionsPercentNonOfek,
                            OfekSeniority = mapped.OfekSeniority,
                            NonOfekSeniority = mapped.NonOfekSeniority,
                            RecoveryDaysProfile = mapped.RecoveryDaysProfile,
                            AgeHours = mapped.AgeHours,
                            Rank = mapped.Rank,
                            CalculatedAmount = mapped.CalculatedAmount,
                            PreviousCalculatedAmount = mapped.PreviousCalculatedAmount,
                            CalculatedDifference = mapped.CalculatedDifference,
                            ProcessId = processId,
                            CreatedAt = now,
                            UserId = userId,
                            UpdatedAt = now,
                            UpdateUser = userId
                        });
                        inserted++;
                    }

                    _logger.LogInformation(
                        "GY033 retrieve for process {ProcessId}: mapped {Inserted} row(s), skipped {Skipped} row(s) out of {RawCount} returned",
                        processId, inserted, skipped, result.RowCount);
                }
            }
            catch (InvalidOperationException ex)
            {
                error = ex.Message;
                _logger.LogWarning(ex, "GY033 retrieve skipped (best-effort) for process {ProcessId}", processId);
            }
            catch (Exception ex)
            {
                error = "שגיאה בשליפת נתוני GY033.";
                _logger.LogError(ex, "GY033 retrieve failed unexpectedly (best-effort) for process {ProcessId}", processId);
            }

            return new GyRetrieveOutcome(inserted, skipped, sum, error);
        }

        private async Task<(bool Exists, int RowCount, decimal TotalCalculated)> GetPeriodStatsAsync(int year, int month)
        {
            var rows = await _context.MeitarMutavim
                .AsNoTracking()
                .Where(m => m.PeriodYear == year && m.PeriodMonth == month)
                .Select(m => m.CalculatedAmount)
                .ToListAsync();

            return (rows.Count > 0, rows.Count, rows.Sum());
        }

        private static bool TryMapRow(JsonElement row, out MappedMutavimRow mapped)
        {
            mapped = default!;
            if (row.ValueKind != JsonValueKind.Object)
                return false;

            if (!TryGetString(row, "beneficiaryCode", out var beneficiary) &&
                !TryGetString(row, "BeneficiaryCode", out beneficiary))
                return false;

            if (!TryGetDateOnly(row, "calcDate", out var calcDate) &&
                !TryGetDateOnly(row, "CalcDate", out calcDate))
                return false;

            DateOnly? effectiveDate = null;
            if (TryGetDateOnly(row, "effectiveDate", out var effective) ||
                TryGetDateOnly(row, "EffectiveDate", out effective))
                effectiveDate = effective;

            TryGetString(row, "topicCode", out var topicCode);
            if (topicCode == null)
                TryGetString(row, "TopicCode", out topicCode);

            TryGetString(row, "topicDescription", out var topicDescription);
            if (topicDescription == null)
                TryGetString(row, "TopicDescription", out topicDescription);

            if (!TryGetDecimal(row, "calculatedAmount", out var amount) &&
                !TryGetDecimal(row, "CalculatedAmount", out amount))
                amount = 0;

            mapped = new MappedMutavimRow(
                beneficiary!,
                calcDate,
                effectiveDate,
                topicCode,
                topicDescription,
                TryGetOptionalDecimal(row, "unitCount", "UnitCount"),
                TryGetOptionalDecimal(row, "cost", "Cost"),
                TryGetOptionalDecimal(row, "participationPercent", "ParticipationPercent"),
                amount,
                TryGetOptionalDecimal(row, "previousCalculatedAmount", "PreviousCalculatedAmount"),
                TryGetOptionalDecimal(row, "calculatedDifference", "CalculatedDifference"));
            return true;
        }

        private static bool TryMapMucarimRow(JsonElement row, out MappedMucarimRow mapped)
        {
            mapped = default!;
            if (row.ValueKind != JsonValueKind.Object)
                return false;

            if (!TryGetString(row, "beneficiaryCode", out var beneficiary) &&
                !TryGetString(row, "BeneficiaryCode", out beneficiary))
                return false;

            if (!TryGetDateOnly(row, "calcDate", out var calcDate) &&
                !TryGetDateOnly(row, "CalcDate", out calcDate))
                return false;

            DateOnly? effectiveDate = null;
            if (TryGetDateOnly(row, "effectiveDate", out var effective) ||
                TryGetDateOnly(row, "EffectiveDate", out effective))
                effectiveDate = effective;

            TryGetString(row, "institutionCode", out var institutionCode);
            if (institutionCode == null)
                TryGetString(row, "InstitutionCode", out institutionCode);

            TryGetString(row, "institutionName", out var institutionName);
            if (institutionName == null)
                TryGetString(row, "InstitutionName", out institutionName);

            TryGetString(row, "topicCode", out var topicCode);
            if (topicCode == null)
                TryGetString(row, "TopicCode", out topicCode);

            TryGetString(row, "topic", out var topic);
            if (topic == null)
                TryGetString(row, "Topic", out topic);

            TryGetString(row, "status", out var status);
            if (status == null)
                TryGetString(row, "Status", out status);

            TryGetString(row, "unitDescription", out var unitDescription);
            if (unitDescription == null)
                TryGetString(row, "UnitDescription", out unitDescription);

            if (!TryGetDecimal(row, "calculatedAmount", out var amount) &&
                !TryGetDecimal(row, "CalculatedAmount", out amount))
                amount = 0;

            mapped = new MappedMucarimRow(
                beneficiary!,
                calcDate,
                effectiveDate,
                institutionCode,
                institutionName,
                topicCode,
                topic,
                status,
                TryGetOptionalDecimal(row, "unitCount", "UnitCount"),
                TryGetOptionalDecimal(row, "percent", "Percent"),
                TryGetOptionalDecimal(row, "cost", "Cost"),
                amount,
                TryGetOptionalDecimal(row, "previousCalculatedAmount", "PreviousCalculatedAmount"),
                TryGetOptionalDecimal(row, "calculatedDifference", "CalculatedDifference"),
                unitDescription);
            return true;
        }

        private static bool TryMapSharatimRow(JsonElement row, out MappedSharatimRow mapped)
        {
            mapped = default!;
            if (row.ValueKind != JsonValueKind.Object)
                return false;

            if (!TryGetDateOnly(row, "calcDate", out var calcDate) &&
                !TryGetDateOnly(row, "CalcDate", out calcDate))
                return false;

            if (!TryGetDateOnly(row, "effectiveDate", out var effectiveDate) &&
                !TryGetDateOnly(row, "EffectiveDate", out effectiveDate))
                return false;

            // Defensive local enforcement of "effective date = calc date" — the provider-side
            // TopicCode=107 filter should already narrow to this, but a row that doesn't match
            // must not be stored as a school/month class-count record.
            if (effectiveDate != calcDate)
                return false;

            if (!TryGetOptionalInt(row, "classCount", "ClassCount", out var classCount))
                return false;

            TryGetString(row, "institutionCode", out var institutionCode);
            if (institutionCode == null)
                TryGetString(row, "InstitutionCode", out institutionCode);

            TryGetString(row, "institutionName", out var institutionName);
            if (institutionName == null)
                TryGetString(row, "InstitutionName", out institutionName);

            TryGetString(row, "topicCode", out var topicCode);
            if (topicCode == null)
                TryGetString(row, "TopicCode", out topicCode);

            mapped = new MappedSharatimRow(
                calcDate,
                effectiveDate,
                institutionCode,
                institutionName,
                topicCode,
                classCount);
            return true;
        }

        private static bool TryMapCheshbonitRow(JsonElement row, out MappedCheshbonitRow mapped)
        {
            mapped = default!;
            if (row.ValueKind != JsonValueKind.Object)
                return false;

            if (!TryGetString(row, "beneficiaryCode", out var beneficiary) &&
                !TryGetString(row, "BeneficiaryCode", out beneficiary))
                return false;

            if (!TryGetDateOnly(row, "calcDate", out var calcDate) &&
                !TryGetDateOnly(row, "CalcDate", out calcDate))
                return false;

            DateOnly? effectiveDate = null;
            if (TryGetDateOnly(row, "effectiveDate", out var effective) ||
                TryGetDateOnly(row, "EffectiveDate", out effective))
                effectiveDate = effective;

            TryGetString(row, "accountingUnit", out var accountingUnit);
            if (accountingUnit == null)
                TryGetString(row, "AccountingUnit", out accountingUnit);

            TryGetString(row, "topicCode", out var topicCode);
            if (topicCode == null)
                TryGetString(row, "TopicCode", out topicCode);

            TryGetString(row, "topicDescription", out var topicDescription);
            if (topicDescription == null)
                TryGetString(row, "TopicDescription", out topicDescription);

            TryGetString(row, "notes", out var notes);
            if (notes == null)
                TryGetString(row, "Notes", out notes);

            mapped = new MappedCheshbonitRow(
                beneficiary!,
                calcDate,
                effectiveDate,
                accountingUnit,
                topicCode,
                topicDescription,
                TryGetOptionalDecimal(row, "totalDue", "TotalDue"),
                TryGetOptionalDecimal(row, "paidAmount", "PaidAmount"),
                TryGetOptionalDecimal(row, "paymentDifference", "PaymentDifference"),
                TryGetOptionalDecimal(row, "debtBalance", "DebtBalance"),
                TryGetOptionalDecimal(row, "monthlyExecutionBalance", "MonthlyExecutionBalance"),
                notes);
            return true;
        }

        private static bool TryMapGySharedPrefix(
            JsonElement row,
            out string beneficiary,
            out DateOnly calcDate,
            out DateOnly? effectiveDate,
            out string? settlementCode,
            out string? calcCode,
            out string? grantEligibility,
            out string? topicCode,
            out string? subtopicDescription,
            out decimal? cost,
            out decimal calculatedAmount,
            out decimal? previousCalculatedAmount,
            out decimal? calculatedDifference)
        {
            beneficiary = string.Empty;
            calcDate = default;
            effectiveDate = null;
            settlementCode = null;
            calcCode = null;
            grantEligibility = null;
            topicCode = null;
            subtopicDescription = null;
            cost = null;
            calculatedAmount = 0;
            previousCalculatedAmount = null;
            calculatedDifference = null;

            if (row.ValueKind != JsonValueKind.Object)
                return false;

            if (!TryGetString(row, "beneficiaryCode", out var beneficiaryValue) &&
                !TryGetString(row, "BeneficiaryCode", out beneficiaryValue))
                return false;

            if (!TryGetDateOnly(row, "calcDate", out calcDate) &&
                !TryGetDateOnly(row, "CalcDate", out calcDate))
                return false;

            beneficiary = beneficiaryValue!;

            if (TryGetDateOnly(row, "effectiveDate", out var effective) ||
                TryGetDateOnly(row, "EffectiveDate", out effective))
                effectiveDate = effective;

            settlementCode = TryGetOptionalString(row, "settlementCode", "SettlementCode");
            calcCode = TryGetOptionalString(row, "calcCode", "CalcCode");
            grantEligibility = TryGetOptionalString(row, "grantEligibility", "GrantEligibility");
            topicCode = TryGetOptionalString(row, "topicCode", "TopicCode");
            subtopicDescription = TryGetOptionalString(row, "subtopicDescription", "SubtopicDescription");
            cost = TryGetOptionalDecimal(row, "cost", "Cost");

            if (!TryGetDecimal(row, "calculatedAmount", out calculatedAmount) &&
                !TryGetDecimal(row, "CalculatedAmount", out calculatedAmount))
                calculatedAmount = 0;

            previousCalculatedAmount = TryGetOptionalDecimal(row, "previousCalculatedAmount", "PreviousCalculatedAmount");
            calculatedDifference = TryGetOptionalDecimal(row, "calculatedDifference", "CalculatedDifference");
            return true;
        }

        private static bool TryMapGy003Row(JsonElement row, out MappedGy003Row mapped)
        {
            mapped = default!;
            if (!TryMapGySharedPrefix(
                    row, out var beneficiary, out var calcDate, out var effectiveDate,
                    out var settlementCode, out var calcCode, out var grantEligibility,
                    out var topicCode, out var subtopicDescription, out var cost,
                    out var calculatedAmount, out var previousCalculatedAmount, out var calculatedDifference))
                return false;

            mapped = new MappedGy003Row(
                beneficiary,
                calcDate,
                effectiveDate,
                settlementCode,
                calcCode,
                grantEligibility,
                topicCode,
                subtopicDescription,
                TryGetOptionalDecimal(row, "childrenCount", "ChildrenCount"),
                cost,
                TryGetOptionalDecimal(row, "percent", "Percent"),
                TryGetOptionalDecimal(row, "discountPercent", "DiscountPercent"),
                TryGetOptionalDecimal(row, "parentParticipation", "ParentParticipation"),
                TryGetOptionalDecimal(row, "authorityParticipation", "AuthorityParticipation"),
                TryGetOptionalDecimal(row, "totalPositions", "TotalPositions"),
                TryGetOptionalDecimal(row, "positionsPercentOfek", "PositionsPercentOfek"),
                TryGetOptionalDecimal(row, "positionsPercentNonOfek", "PositionsPercentNonOfek"),
                TryGetOptionalDecimal(row, "ofekSeniority", "OfekSeniority"),
                TryGetOptionalDecimal(row, "nonOfekSeniority", "NonOfekSeniority"),
                TryGetOptionalString(row, "recoveryDaysProfile", "RecoveryDaysProfile"),
                TryGetOptionalDecimal(row, "ageHours", "AgeHours"),
                TryGetOptionalString(row, "rank", "Rank"),
                calculatedAmount,
                previousCalculatedAmount,
                calculatedDifference);
            return true;
        }

        private static bool TryMapGy019Row(JsonElement row, out MappedGy019Row mapped)
        {
            mapped = default!;
            if (!TryMapGySharedPrefix(
                    row, out var beneficiary, out var calcDate, out var effectiveDate,
                    out var settlementCode, out var calcCode, out var grantEligibility,
                    out var topicCode, out var subtopicDescription, out var cost,
                    out var calculatedAmount, out var previousCalculatedAmount, out var calculatedDifference))
                return false;

            mapped = new MappedGy019Row(
                beneficiary,
                calcDate,
                effectiveDate,
                settlementCode,
                calcCode,
                grantEligibility,
                topicCode,
                subtopicDescription,
                TryGetOptionalDecimal(row, "deviationChildren", "DeviationChildren"),
                TryGetOptionalDecimal(row, "mandatoryChildrenCount", "MandatoryChildrenCount"),
                TryGetOptionalDecimal(row, "mandatoryKindergartenPositions", "MandatoryKindergartenPositions"),
                cost,
                calculatedAmount,
                previousCalculatedAmount,
                calculatedDifference);
            return true;
        }

        private static bool TryMapGy033Row(JsonElement row, out MappedGy033Row mapped)
        {
            mapped = default!;
            if (!TryMapGySharedPrefix(
                    row, out var beneficiary, out var calcDate, out var effectiveDate,
                    out var settlementCode, out var calcCode, out var grantEligibility,
                    out var topicCode, out var subtopicDescription, out var cost,
                    out var calculatedAmount, out var previousCalculatedAmount, out var calculatedDifference))
                return false;

            mapped = new MappedGy033Row(
                beneficiary,
                calcDate,
                effectiveDate,
                settlementCode,
                calcCode,
                grantEligibility,
                topicCode,
                subtopicDescription,
                TryGetOptionalDecimal(row, "reportedPositions", "ReportedPositions"),
                TryGetOptionalDecimal(row, "kindergartenTeachersCount", "KindergartenTeachersCount"),
                TryGetOptionalDecimal(row, "totalPriorityTeachers", "TotalPriorityTeachers"),
                cost,
                TryGetOptionalDecimal(row, "totalPositions", "TotalPositions"),
                TryGetOptionalDecimal(row, "positionsPercentOfek", "PositionsPercentOfek"),
                TryGetOptionalDecimal(row, "positionsPercentNonOfek", "PositionsPercentNonOfek"),
                TryGetOptionalDecimal(row, "ofekSeniority", "OfekSeniority"),
                TryGetOptionalDecimal(row, "nonOfekSeniority", "NonOfekSeniority"),
                TryGetOptionalString(row, "recoveryDaysProfile", "RecoveryDaysProfile"),
                TryGetOptionalDecimal(row, "ageHours", "AgeHours"),
                TryGetOptionalString(row, "rank", "Rank"),
                calculatedAmount,
                previousCalculatedAmount,
                calculatedDifference);
            return true;
        }

        private static string NormalizeSymbol(string symbol)
        {
            var trimmed = symbol.Trim();
            if (trimmed.EndsWith(".0", StringComparison.Ordinal) &&
                trimmed.Length > 2 &&
                trimmed[..^2].All(char.IsDigit))
                trimmed = trimmed[..^2];
            return trimmed;
        }

        private static bool TryGetString(JsonElement row, string name, out string? value)
        {
            value = null;
            if (!row.TryGetProperty(name, out var prop))
                return false;
            if (prop.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                return false;

            value = prop.ValueKind == JsonValueKind.String ? prop.GetString() : prop.ToString();
            return !string.IsNullOrWhiteSpace(value);
        }

        private static string? TryGetOptionalString(JsonElement row, string camelName, string pascalName)
        {
            if (TryGetString(row, camelName, out var value) || TryGetString(row, pascalName, out value))
                return value;
            return null;
        }

        private static decimal? TryGetOptionalDecimal(JsonElement row, string camelName, string pascalName)
        {
            if (TryGetDecimal(row, camelName, out var value) ||
                TryGetDecimal(row, pascalName, out value))
                return value;
            return null;
        }

        private static bool TryGetDecimal(JsonElement row, string name, out decimal value)
        {
            value = 0;
            if (!row.TryGetProperty(name, out var prop))
                return false;

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out value))
                return true;

            if (prop.ValueKind == JsonValueKind.String &&
                decimal.TryParse(prop.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out value))
                return true;

            return false;
        }

        private static bool TryGetOptionalInt(JsonElement row, string camelName, string pascalName, out int value)
        {
            if (TryGetInt(row, camelName, out value) || TryGetInt(row, pascalName, out value))
                return true;
            value = 0;
            return false;
        }

        private static bool TryGetInt(JsonElement row, string name, out int value)
        {
            value = 0;
            if (!row.TryGetProperty(name, out var prop))
                return false;

            if (prop.ValueKind == JsonValueKind.Number)
            {
                if (prop.TryGetInt32(out value))
                    return true;
                if (prop.TryGetDecimal(out var dec))
                {
                    value = (int)Math.Round(dec, MidpointRounding.AwayFromZero);
                    return true;
                }
                return false;
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                var s = prop.GetString();
                if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                    return true;
                if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var dec))
                {
                    value = (int)Math.Round(dec, MidpointRounding.AwayFromZero);
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetDateOnly(JsonElement row, string name, out DateOnly value)
        {
            value = default;
            if (!row.TryGetProperty(name, out var prop))
                return false;

            if (prop.ValueKind == JsonValueKind.String)
            {
                var s = prop.GetString();
                if (string.IsNullOrWhiteSpace(s))
                    return false;

                if (DateOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out value))
                    return true;

                if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
                {
                    value = DateOnly.FromDateTime(dt);
                    return true;
                }

                return false;
            }

            if (prop.ValueKind == JsonValueKind.Object &&
                prop.TryGetProperty("year", out var y) &&
                prop.TryGetProperty("month", out var m) &&
                prop.TryGetProperty("day", out var d) &&
                y.TryGetInt32(out var year) &&
                m.TryGetInt32(out var month) &&
                d.TryGetInt32(out var day))
            {
                value = new DateOnly(year, month, day);
                return true;
            }

            return false;
        }

        private sealed record MappedMutavimRow(
            string BeneficiaryCode,
            DateOnly CalcDate,
            DateOnly? EffectiveDate,
            string? TopicCode,
            string? TopicDescription,
            decimal? UnitCount,
            decimal? Cost,
            decimal? ParticipationPercent,
            decimal CalculatedAmount,
            decimal? PreviousCalculatedAmount,
            decimal? CalculatedDifference);

        private sealed record MappedMucarimRow(
            string BeneficiaryCode,
            DateOnly CalcDate,
            DateOnly? EffectiveDate,
            string? InstitutionCode,
            string? InstitutionName,
            string? TopicCode,
            string? TopicDescription,
            string? Status,
            decimal? UnitCount,
            decimal? Percent,
            decimal? Cost,
            decimal CalculatedAmount,
            decimal? PreviousCalculatedAmount,
            decimal? CalculatedDifference,
            string? UnitDescription);

        private sealed record MappedSharatimRow(
            DateOnly CalcDate,
            DateOnly EffectiveDate,
            string? InstitutionCode,
            string? InstitutionName,
            string? TopicCode,
            int ClassCount);

        private sealed record MappedCheshbonitRow(
            string BeneficiaryCode,
            DateOnly CalcDate,
            DateOnly? EffectiveDate,
            string? AccountingUnit,
            string? TopicCode,
            string? TopicDescription,
            decimal? TotalDue,
            decimal? PaidAmount,
            decimal? PaymentDifference,
            decimal? DebtBalance,
            decimal? MonthlyExecutionBalance,
            string? Notes);

        private sealed record MappedGy003Row(
            string BeneficiaryCode,
            DateOnly CalcDate,
            DateOnly? EffectiveDate,
            string? SettlementCode,
            string? CalcCode,
            string? GrantEligibility,
            string? TopicCode,
            string? SubtopicDescription,
            decimal? ChildrenCount,
            decimal? Cost,
            decimal? Percent,
            decimal? DiscountPercent,
            decimal? ParentParticipation,
            decimal? AuthorityParticipation,
            decimal? TotalPositions,
            decimal? PositionsPercentOfek,
            decimal? PositionsPercentNonOfek,
            decimal? OfekSeniority,
            decimal? NonOfekSeniority,
            string? RecoveryDaysProfile,
            decimal? AgeHours,
            string? Rank,
            decimal CalculatedAmount,
            decimal? PreviousCalculatedAmount,
            decimal? CalculatedDifference);

        private sealed record MappedGy019Row(
            string BeneficiaryCode,
            DateOnly CalcDate,
            DateOnly? EffectiveDate,
            string? SettlementCode,
            string? CalcCode,
            string? GrantEligibility,
            string? TopicCode,
            string? SubtopicDescription,
            decimal? DeviationChildren,
            decimal? MandatoryChildrenCount,
            decimal? MandatoryKindergartenPositions,
            decimal? Cost,
            decimal CalculatedAmount,
            decimal? PreviousCalculatedAmount,
            decimal? CalculatedDifference);

        private sealed record MappedGy033Row(
            string BeneficiaryCode,
            DateOnly CalcDate,
            DateOnly? EffectiveDate,
            string? SettlementCode,
            string? CalcCode,
            string? GrantEligibility,
            string? TopicCode,
            string? SubtopicDescription,
            decimal? ReportedPositions,
            decimal? KindergartenTeachersCount,
            decimal? TotalPriorityTeachers,
            decimal? Cost,
            decimal? TotalPositions,
            decimal? PositionsPercentOfek,
            decimal? PositionsPercentNonOfek,
            decimal? OfekSeniority,
            decimal? NonOfekSeniority,
            string? RecoveryDaysProfile,
            decimal? AgeHours,
            string? Rank,
            decimal CalculatedAmount,
            decimal? PreviousCalculatedAmount,
            decimal? CalculatedDifference);

        private static bool IsTopic019(string? topicCode) =>
            !string.IsNullOrWhiteSpace(topicCode)
            && int.TryParse(topicCode.Trim(), out var number)
            && number == 19;

        private async Task ApplyKindergardenHelpTopic019FteAsync(
            List<MeitarPeriodTotalDto> items,
            HashSet<(int Year, int Month)>? allowedMonths,
            int? year,
            int? kindergardenHelpTypeId,
            Dictionary<string, int?> typeByTopic,
            Dictionary<int, string> typeNames,
            Dictionary<string, string> nameByTopic,
            Func<int, int, int?> hebrewYearIdForMonth)
        {
            if (kindergardenHelpTypeId is null)
                return;

            var months = allowedMonths != null
                ? allowedMonths.ToList()
                : Enumerable.Range(1, 12).Select(month => (year!.Value, month)).ToList();
            if (months.Count == 0)
                return;

            var entitlements = await _context.Entitlements.AsNoTracking()
                .Where(e => e.AssistantTypeId == kindergardenHelpTypeId.Value
                    && e.IsLastVersion
                    && !e.IsCancelled
                    && e.IsValid)
                .Select(e => new { e.HebrewYearId, e.StartDate, e.EndDate, e.PositionPercentage, e.Hours })
                .ToListAsync();

            var topic019Code = nameByTopic.Keys.FirstOrDefault(IsTopic019) ?? "019";
            int? mappedTypeId = null;
            foreach (var pair in typeByTopic)
            {
                if (IsTopic019(pair.Key))
                {
                    mappedTypeId = pair.Value;
                    break;
                }
            }

            var assistantTypeId = mappedTypeId ?? kindergardenHelpTypeId;
            var assistantTypeName = assistantTypeId.HasValue
                ? typeNames.GetValueOrDefault(assistantTypeId.Value, assistantTypeId.Value.ToString())
                : "לא ממופה";
            var topicName = nameByTopic.TryGetValue(topic019Code, out var storedName)
                ? storedName
                : topic019Code;

            foreach (var (periodYear, periodMonth) in months)
            {
                var coveringYearId = hebrewYearIdForMonth(periodYear, periodMonth);
                if (coveringYearId is null)
                    continue;

                var monthStart = new DateOnly(periodYear, periodMonth, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                var overlapping = entitlements
                    .Where(e => e.HebrewYearId == coveringYearId.Value
                        && e.StartDate <= monthEnd
                        && e.EndDate >= monthStart)
                    .ToList();
                var fte = Math.Round(
                    overlapping.Sum(e => e.PositionPercentage ?? 0m),
                    4,
                    MidpointRounding.AwayFromZero);
                var hours = Math.Round(
                    overlapping.Sum(e => e.Hours),
                    2,
                    MidpointRounding.AwayFromZero);

                foreach (var item in items.Where(item =>
                             item.PeriodYear == periodYear
                             && item.PeriodMonth == periodMonth
                             && IsTopic019(item.TopicCode)))
                {
                    item.Fte = 0m;
                    item.Hours = 0m;
                }

                if (overlapping.Count == 0)
                    continue;

                items.Add(new MeitarPeriodTotalDto
                {
                    PeriodYear = periodYear,
                    PeriodMonth = periodMonth,
                    CalcYear = 0,
                    CalcMonth = 0,
                    EffectiveYear = periodYear,
                    EffectiveMonth = periodMonth,
                    AssistantTypeId = assistantTypeId,
                    AssistantTypeName = assistantTypeName,
                    TopicCode = topic019Code,
                    TopicName = topicName,
                    RowCount = 0,
                    Amount = 0m,
                    Hours = hours,
                    Fte = fte
                });
            }
        }

        private async Task<HashSet<(int Year, int Month)>?> ResolveHebrewYearMonthsAsync(int hebrewYearId)
        {
            var year = await _sharedContext.HebrewYears.AsNoTracking()
                .FirstOrDefaultAsync(y => y.Id == hebrewYearId);
            if (year?.StartDate is null || year.EndDate is null)
                return null;

            var start = new DateOnly(year.StartDate.Value.Year, year.StartDate.Value.Month, 1);
            var end = new DateOnly(year.EndDate.Value.Year, year.EndDate.Value.Month, 1);
            if (end < start)
                return new HashSet<(int Year, int Month)>();

            var months = new HashSet<(int Year, int Month)>();
            for (var cursor = start; cursor <= end; cursor = cursor.AddMonths(1))
                months.Add((cursor.Year, cursor.Month));
            return months;
        }
    }
}
