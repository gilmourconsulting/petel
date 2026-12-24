using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs.Meitar;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Services
{
    public class MeitarMucarimEntitlementMatchService
    {
        private readonly AssistDbContext _context;
        private readonly SharedDbContext _shared;
        private readonly ILogger<MeitarMucarimEntitlementMatchService> _logger;

        public MeitarMucarimEntitlementMatchService(
            AssistDbContext context,
            SharedDbContext shared,
            ILogger<MeitarMucarimEntitlementMatchService> logger)
        {
            _context = context;
            _shared = shared;
            _logger = logger;
        }

        public async Task<MeitarMucarimEntitlementMatchResultDto> MatchPeriodAsync(
            int entityId,
            int periodYear,
            int periodMonth,
            int? userId,
            string matchTrigger = MeitarEntitlementMatchTriggers.PeriodRecheck,
            CancellationToken cancellationToken = default)
        {
            if (periodMonth < 1 || periodMonth > 12)
                throw new ArgumentOutOfRangeException(nameof(periodMonth));

            var lines = await _context.MeitarMucarim
                .Where(m => m.PeriodYear == periodYear && m.PeriodMonth == periodMonth)
                .ToListAsync(cancellationToken);

            var lineIds = lines.Select(l => l.Id).ToList();

            var existing = lineIds.Count == 0
                ? new List<MeitarMucarimEntitlementMatch>()
                : await _context.MeitarMucarimEntitlementMatches
                    .Where(m => m.IsActive && lineIds.Contains(m.MeitarMucarimId))
                    .ToListAsync(cancellationToken);

            var now = DateTime.UtcNow;
            var disabledCount = DisableMatches(existing, userId, now);

            var process = new MeitarEntitlementMatchProcess
            {
                EntityId = entityId,
                Source = MeitarEntitlementMatchSources.Mucarim,
                MatchTrigger = matchTrigger,
                PeriodYear = periodYear,
                PeriodMonth = periodMonth,
                CreatedAt = now,
                UserId = userId,
                UpdatedAt = now,
                UpdateUser = userId
            };
            _context.MeitarEntitlementMatchProcesses.Add(process);
            await _context.SaveChangesAsync(cancellationToken);

            var (matchedCount, unmatchedLineCount) = await BuildMatchesForLinesAsync(
                entityId, lines, process.Id, userId, now, cancellationToken);

            process.DisabledCount = disabledCount;
            process.MatchedCount = matchedCount;
            process.UnmatchedLineCount = unmatchedLineCount;
            process.UpdatedAt = DateTime.UtcNow;
            process.UpdateUser = userId;
            await _context.SaveChangesAsync(cancellationToken);

            var (newMismatchCount, voidedMismatchCount) = await RefreshUnitMismatchesAsync(
                entityId, lineIds, process.Id, userId, cancellationToken);

            _logger.LogInformation(
                "MUCARIM entitlement match period {Year}/{Month}: disabled={Disabled}, matched={Matched}, unmatchedLines={Unmatched}, newMismatches={NewMismatches}, voidedMismatches={VoidedMismatches}",
                periodYear, periodMonth, disabledCount, matchedCount, unmatchedLineCount, newMismatchCount, voidedMismatchCount);

            return new MeitarMucarimEntitlementMatchResultDto
            {
                ProcessId = process.Id,
                DisabledCount = disabledCount,
                MatchedCount = matchedCount,
                UnmatchedLineCount = unmatchedLineCount,
                NewMismatchCount = newMismatchCount,
                VoidedMismatchCount = voidedMismatchCount
            };
        }

        public async Task<MeitarMucarimEntitlementMatchResultDto> MatchEntitlementAsync(
            int entityId,
            int entitlementId,
            int? userId,
            CancellationToken cancellationToken = default)
        {
            var entitlement = await _context.Entitlements
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == entitlementId && e.EntityId == entityId, cancellationToken)
                ?? throw new InvalidOperationException("הזכאות לא נמצאה");

            if (!entitlement.IsLastVersion || entitlement.IsCancelled || !entitlement.IsValid)
                throw new InvalidOperationException("ניתן להתאים רק זכאות פעילה ותקינה בגרסה אחרונה");

            if (entitlement.InstitutionId == null)
                throw new InvalidOperationException("לזכאות אין מוסד מקושר");

            var existing = await _context.MeitarMucarimEntitlementMatches
                .IgnoreQueryFilters()
                .Where(m => m.EntityId == entityId && m.IsActive && m.EntitlementId == entitlementId)
                .ToListAsync(cancellationToken);

            var now = DateTime.UtcNow;
            var disabledCount = DisableMatches(existing, userId, now);

            var process = new MeitarEntitlementMatchProcess
            {
                EntityId = entityId,
                Source = MeitarEntitlementMatchSources.Mucarim,
                MatchTrigger = MeitarEntitlementMatchTriggers.Entitlement,
                EntitlementId = entitlementId,
                CreatedAt = now,
                UserId = userId,
                UpdatedAt = now,
                UpdateUser = userId
            };
            _context.MeitarEntitlementMatchProcesses.Add(process);
            await _context.SaveChangesAsync(cancellationToken);

            var topicsForType = (await _shared.MeitarTopics
                .AsNoTracking()
                .Where(t => t.IsActive && t.AssistantTypeId == entitlement.AssistantTypeId)
                .Select(t => new { t.Code, t.MatchByPercent })
                .ToListAsync(cancellationToken))
                .GroupBy(t => t.Code.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => g.First().MatchByPercent,
                    StringComparer.OrdinalIgnoreCase);

            var assistantType = await _shared.AssistantTypes
                .AsNoTracking()
                .Where(t => t.Id == entitlement.AssistantTypeId)
                .Select(t => new { t.Name, t.PositionHours })
                .FirstOrDefaultAsync(cancellationToken);
            var entitlementPercent = ResolveEntitlementPercent(
                entitlement.PositionPercentage,
                entitlement.Hours,
                assistantType?.PositionHours,
                entitlement.MinistryParticipationPct,
                assistantType?.Name);

            var symbol = await ResolveInstitutionSymbolAsync(
                entitlement.InstitutionId.Value, entitlement.HebrewYearId, cancellationToken);

            var lines = new List<MeitarMucarim>();
            if (topicsForType.Count > 0 && !string.IsNullOrWhiteSpace(symbol))
            {
                var symbolKey = NormalizeSymbol(symbol);
                var candidates = await _context.MeitarMucarim
                    .IgnoreQueryFilters()
                    .Where(m => m.EntityId == entityId
                                && m.EffectiveDate != null
                                && m.TopicCode != null
                                && m.InstitutionCode != null)
                    .ToListAsync(cancellationToken);

                lines = candidates
                    .Where(m =>
                    {
                        var topicCode = m.TopicCode!.Trim();
                        if (!topicsForType.TryGetValue(topicCode, out var matchByPercent))
                            return false;
                        if (!string.Equals(NormalizeSymbol(m.InstitutionCode!), symbolKey, StringComparison.OrdinalIgnoreCase))
                            return false;
                        var eff = m.EffectiveDate!.Value;
                        var effMonthStart = new DateOnly(eff.Year, eff.Month, 1);
                        var effMonthEnd = effMonthStart.AddMonths(1).AddDays(-1);
                        if (!(entitlement.StartDate <= effMonthEnd && entitlement.EndDate >= effMonthStart))
                            return false;
                        if (!matchByPercent)
                            return true;
                        return PercentsMatch(m.Percent, entitlementPercent);
                    })
                    .ToList();
            }

            var matchedCount = 0;
            foreach (var line in lines)
            {
                _context.MeitarMucarimEntitlementMatches.Add(new MeitarMucarimEntitlementMatch
                {
                    EntityId = entityId,
                    MeitarMucarimId = line.Id,
                    EntitlementId = entitlementId,
                    MatchProcessId = process.Id,
                    IsActive = true,
                    CreatedAt = now,
                    UserId = userId,
                    UpdatedAt = now,
                    UpdateUser = userId
                });
                matchedCount++;
            }

            process.DisabledCount = disabledCount;
            process.MatchedCount = matchedCount;
            process.UnmatchedLineCount = 0;
            process.UpdatedAt = DateTime.UtcNow;
            process.UpdateUser = userId;
            await _context.SaveChangesAsync(cancellationToken);

            var affectedLineIds = existing.Select(m => m.MeitarMucarimId)
                .Concat(lines.Select(l => l.Id))
                .Distinct()
                .ToList();
            var (newMismatchCount, voidedMismatchCount) = await RefreshUnitMismatchesAsync(
                entityId, affectedLineIds, process.Id, userId, cancellationToken);

            _logger.LogInformation(
                "MUCARIM entitlement match for entitlement {EntitlementId}: disabled={Disabled}, matched={Matched}, newMismatches={NewMismatches}, voidedMismatches={VoidedMismatches}",
                entitlementId, disabledCount, matchedCount, newMismatchCount, voidedMismatchCount);

            return new MeitarMucarimEntitlementMatchResultDto
            {
                ProcessId = process.Id,
                DisabledCount = disabledCount,
                MatchedCount = matchedCount,
                UnmatchedLineCount = 0,
                NewMismatchCount = newMismatchCount,
                VoidedMismatchCount = voidedMismatchCount
            };
        }

        public async Task<MeitarMucarimEntitlementMatchResultDto> RecheckUnitMismatchesAsync(
            int entityId,
            int periodYear,
            int periodMonth,
            int? userId,
            CancellationToken cancellationToken = default)
        {
            if (periodMonth < 1 || periodMonth > 12)
                throw new ArgumentOutOfRangeException(nameof(periodMonth));

            var lineIds = await _context.MeitarMucarim
                .Where(m => m.PeriodYear == periodYear && m.PeriodMonth == periodMonth)
                .Select(m => m.Id)
                .ToListAsync(cancellationToken);

            var (newMismatchCount, voidedMismatchCount) = await RefreshUnitMismatchesAsync(
                entityId, lineIds, matchProcessId: null, userId, cancellationToken);

            return new MeitarMucarimEntitlementMatchResultDto
            {
                NewMismatchCount = newMismatchCount,
                VoidedMismatchCount = voidedMismatchCount
            };
        }

        public async Task<Dictionary<int, MeitarMucarimCurrentMismatchDto>> GetCurrentUnitMismatchesAsync(
            IEnumerable<int> mucarimIds,
            CancellationToken cancellationToken = default)
        {
            var ids = mucarimIds.Distinct().ToList();
            if (ids.Count == 0)
                return new Dictionary<int, MeitarMucarimCurrentMismatchDto>();

            var rows = await _context.DataMismatches
                .AsNoTracking()
                .Where(m => m.IsCurrent
                            && m.Source == DataMismatchSources.Mucarim
                            && m.CheckCode == DataMismatchCheckCodes.UnitsMismatch
                            && m.MeitarMucarimId != null
                            && ids.Contains(m.MeitarMucarimId.Value))
                .Select(m => new
                {
                    MeitarMucarimId = m.MeitarMucarimId!.Value,
                    m.Id,
                    m.StatusId,
                    m.Message,
                    m.ExpectedValue
                })
                .ToListAsync(cancellationToken);

            if (rows.Count == 0)
                return new Dictionary<int, MeitarMucarimCurrentMismatchDto>();

            var statusIds = rows.Select(r => r.StatusId).Distinct().ToList();
            var statusCodes = await _shared.Statuses.AsNoTracking()
                .Where(s => statusIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.Code, cancellationToken);

            return rows
                .GroupBy(r => r.MeitarMucarimId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var row = g.First();
                        return new MeitarMucarimCurrentMismatchDto
                        {
                            Id = row.Id,
                            StatusCode = statusCodes.GetValueOrDefault(row.StatusId) ?? "",
                            Message = row.Message,
                            ExpectedUnits = row.ExpectedValue
                        };
                    });
        }

        public async Task<List<MeitarMucarimEntitlementMatchListItemDto>> GetActiveByPeriodAsync(
            int periodYear,
            int periodMonth,
            CancellationToken cancellationToken = default)
        {
            var rows = await (
                from match in _context.MeitarMucarimEntitlementMatches.AsNoTracking()
                join mucarim in _context.MeitarMucarim.AsNoTracking() on match.MeitarMucarimId equals mucarim.Id
                join ent in _context.Entitlements.AsNoTracking() on match.EntitlementId equals ent.Id
                where match.IsActive
                      && mucarim.PeriodYear == periodYear
                      && mucarim.PeriodMonth == periodMonth
                select new { match, mucarim, ent })
                .ToListAsync(cancellationToken);

            return await MapListItemsAsync(rows.Select(r => (r.match, r.mucarim, r.ent)).ToList(), cancellationToken);
        }

        public async Task<List<MeitarMucarimEntitlementMatchListItemDto>> GetActiveByEntitlementAsync(
            int entitlementId,
            CancellationToken cancellationToken = default)
        {
            var rows = await (
                from match in _context.MeitarMucarimEntitlementMatches.AsNoTracking()
                join mucarim in _context.MeitarMucarim.AsNoTracking() on match.MeitarMucarimId equals mucarim.Id
                join ent in _context.Entitlements.AsNoTracking() on match.EntitlementId equals ent.Id
                where match.IsActive && match.EntitlementId == entitlementId
                select new { match, mucarim, ent })
                .ToListAsync(cancellationToken);

            return await MapListItemsAsync(rows.Select(r => (r.match, r.mucarim, r.ent)).ToList(), cancellationToken);
        }

        public async Task<Dictionary<int, int>> GetActiveMatchCountsAsync(
            IEnumerable<int> mucarimIds,
            CancellationToken cancellationToken = default)
        {
            var ids = mucarimIds.Distinct().ToList();
            if (ids.Count == 0)
                return new Dictionary<int, int>();

            return await _context.MeitarMucarimEntitlementMatches
                .AsNoTracking()
                .Where(m => m.IsActive && ids.Contains(m.MeitarMucarimId))
                .GroupBy(m => m.MeitarMucarimId)
                .Select(g => new { MeitarMucarimId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.MeitarMucarimId, x => x.Count, cancellationToken);
        }

        private async Task<(int matchedCount, int unmatchedLineCount)> BuildMatchesForLinesAsync(
            int entityId,
            List<MeitarMucarim> lines,
            int processId,
            int? userId,
            DateTime now,
            CancellationToken cancellationToken)
        {
            if (lines.Count == 0)
                return (0, 0);

            var topicLookup = (await _shared.MeitarTopics
                .AsNoTracking()
                .Where(t => t.IsActive && t.AssistantTypeId != null)
                .Select(t => new { t.Code, t.AssistantTypeId, t.MatchByPercent })
                .ToListAsync(cancellationToken))
                .GroupBy(t => t.Code.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => (AssistantTypeId: g.First().AssistantTypeId!.Value, g.First().MatchByPercent),
                    StringComparer.OrdinalIgnoreCase);

            var hebrewYears = await _shared.HebrewYears
                .AsNoTracking()
                .Where(y => y.StartDate != null && y.EndDate != null)
                .ToListAsync(cancellationToken);

            var yearRoster = await _context.InstitutionYearSettings
                .AsNoTracking()
                .Where(s => s.Symbol != null && s.Symbol != string.Empty)
                .Select(s => new { s.InstitutionId, s.Symbol, s.HebrewYearId })
                .ToListAsync(cancellationToken);
            var rosterByYearSymbol = yearRoster
                .GroupBy(s => (s.HebrewYearId, Symbol: NormalizeSymbol(s.Symbol!)))
                .ToDictionary(g => g.Key, g => g.First().InstitutionId);

            var masterBySymbol = (await _context.Institutions
                .AsNoTracking()
                .Where(i => i.Symbol != null && i.Symbol != string.Empty)
                .Select(i => new { i.Id, i.Symbol })
                .ToListAsync(cancellationToken))
                .GroupBy(i => NormalizeSymbol(i.Symbol!), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            var assistantTypesById = await _shared.AssistantTypes
                .AsNoTracking()
                .Select(t => new { t.Id, t.Name, t.PositionHours })
                .ToDictionaryAsync(t => t.Id, cancellationToken);

            var entitlements = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.IsLastVersion && !e.IsCancelled && e.IsValid && e.InstitutionId != null)
                .Select(e => new
                {
                    e.Id,
                    e.AssistantTypeId,
                    e.InstitutionId,
                    e.HebrewYearId,
                    e.StartDate,
                    e.EndDate,
                    e.Hours,
                    e.PositionPercentage,
                    e.MinistryParticipationPct
                })
                .ToListAsync(cancellationToken);

            var entitlementRows = entitlements
                .Select(e =>
                {
                    assistantTypesById.TryGetValue(e.AssistantTypeId, out var assistantType);
                    return new EntitlementMatchCandidate(
                        e.Id,
                        e.AssistantTypeId,
                        e.InstitutionId!.Value,
                        e.HebrewYearId,
                        e.StartDate,
                        e.EndDate,
                        ResolveEntitlementPercent(
                            e.PositionPercentage,
                            e.Hours,
                            assistantType?.PositionHours,
                            e.MinistryParticipationPct,
                            assistantType?.Name));
                })
                .ToList();

            var entitlementsByKey = entitlementRows
                .GroupBy(e => (e.AssistantTypeId, e.InstitutionId, e.HebrewYearId))
                .ToDictionary(g => g.Key, g => g.ToList());

            var matchedCount = 0;
            var unmatchedLineCount = 0;

            foreach (var line in lines)
            {
                if (line.EffectiveDate == null
                    || string.IsNullOrWhiteSpace(line.TopicCode)
                    || string.IsNullOrWhiteSpace(line.InstitutionCode)
                    || !topicLookup.TryGetValue(line.TopicCode.Trim(), out var topicInfo))
                {
                    unmatchedLineCount++;
                    continue;
                }

                var assistantTypeId = topicInfo.AssistantTypeId;
                var matchByPercent = topicInfo.MatchByPercent;

                var effective = line.EffectiveDate.Value;
                var hebrewYearId = hebrewYears
                    .FirstOrDefault(y => y.StartDate!.Value <= effective && effective <= y.EndDate!.Value)
                    ?.Id;
                if (hebrewYearId == null)
                {
                    unmatchedLineCount++;
                    continue;
                }

                var normalized = NormalizeSymbol(line.InstitutionCode);
                int? institutionId = null;
                if (rosterByYearSymbol.TryGetValue((hebrewYearId.Value, normalized), out var yearMatchedId))
                    institutionId = yearMatchedId;
                else if (masterBySymbol.TryGetValue(normalized, out var masterMatchedId))
                    institutionId = masterMatchedId;

                if (institutionId == null)
                {
                    unmatchedLineCount++;
                    continue;
                }

                if (!entitlementsByKey.TryGetValue((assistantTypeId, institutionId.Value, hebrewYearId.Value), out var candidates))
                {
                    unmatchedLineCount++;
                    continue;
                }

                var monthStart = new DateOnly(effective.Year, effective.Month, 1);
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                var matches = candidates
                    .Where(e => e.StartDate <= monthEnd && e.EndDate >= monthStart)
                    .Where(e => !matchByPercent || PercentsMatch(line.Percent, e.Percent))
                    .ToList();

                if (matches.Count == 0)
                {
                    unmatchedLineCount++;
                    continue;
                }

                foreach (var entitlement in matches)
                {
                    _context.MeitarMucarimEntitlementMatches.Add(new MeitarMucarimEntitlementMatch
                    {
                        EntityId = entityId,
                        MeitarMucarimId = line.Id,
                        EntitlementId = entitlement.Id,
                        MatchProcessId = processId,
                        IsActive = true,
                        CreatedAt = now,
                        UserId = userId,
                        UpdatedAt = now,
                        UpdateUser = userId
                    });
                    matchedCount++;
                }
            }

            await _context.SaveChangesAsync(cancellationToken);
            return (matchedCount, unmatchedLineCount);
        }

        private async Task<string?> ResolveInstitutionSymbolAsync(
            int institutionId,
            int hebrewYearId,
            CancellationToken cancellationToken)
        {
            var yearSymbol = await _context.InstitutionYearSettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(s => s.InstitutionId == institutionId && s.HebrewYearId == hebrewYearId)
                .Select(s => s.Symbol)
                .FirstOrDefaultAsync(cancellationToken);

            if (!string.IsNullOrWhiteSpace(yearSymbol))
                return yearSymbol;

            return await _context.Institutions
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(i => i.Id == institutionId)
                .Select(i => i.Symbol)
                .FirstOrDefaultAsync(cancellationToken);
        }

        private async Task<List<MeitarMucarimEntitlementMatchListItemDto>> MapListItemsAsync(
            List<(MeitarMucarimEntitlementMatch match, MeitarMucarim mucarim, Entitlement ent)> rows,
            CancellationToken cancellationToken)
        {
            var typeIds = rows.Select(r => r.ent.AssistantTypeId).Distinct().ToList();
            var typeNames = typeIds.Count == 0
                ? new Dictionary<int, string>()
                : await _shared.AssistantTypes
                    .AsNoTracking()
                    .Where(t => typeIds.Contains(t.Id))
                    .ToDictionaryAsync(t => t.Id, t => t.DisplayName, cancellationToken);

            var institutionIds = rows
                .Where(r => r.ent.InstitutionId != null)
                .Select(r => r.ent.InstitutionId!.Value)
                .Distinct()
                .ToList();
            var institutionNames = institutionIds.Count == 0
                ? new Dictionary<int, string>()
                : await _context.Institutions
                    .AsNoTracking()
                    .Where(i => institutionIds.Contains(i.Id))
                    .ToDictionaryAsync(i => i.Id, i => i.Name, cancellationToken);

            return rows
                .OrderBy(r => r.mucarim.InstitutionCode)
                .ThenBy(r => r.mucarim.TopicCode)
                .ThenBy(r => r.ent.Id)
                .Select(r => new MeitarMucarimEntitlementMatchListItemDto
                {
                    Id = r.match.Id,
                    MeitarMucarimId = r.mucarim.Id,
                    EntitlementId = r.ent.Id,
                    HebrewYearId = r.ent.HebrewYearId,
                    PeriodYear = r.mucarim.PeriodYear,
                    PeriodMonth = r.mucarim.PeriodMonth,
                    EffectiveDate = r.mucarim.EffectiveDate,
                    TopicCode = r.mucarim.TopicCode,
                    TopicDescription = r.mucarim.TopicDescription,
                    InstitutionCode = r.mucarim.InstitutionCode,
                    InstitutionName = r.mucarim.InstitutionName,
                    CalculatedAmount = r.mucarim.CalculatedAmount,
                    CalculatedDifference = r.mucarim.CalculatedDifference,
                    UnitCount = r.mucarim.UnitCount,
                    AssistantTypeId = r.ent.AssistantTypeId,
                    AssistantTypeName = typeNames.GetValueOrDefault(r.ent.AssistantTypeId),
                    EntitlementInstitutionName = r.ent.InstitutionId.HasValue
                        ? institutionNames.GetValueOrDefault(r.ent.InstitutionId.Value)
                        : null,
                    ClassName = r.ent.ClassName,
                    Hours = r.ent.Hours,
                    StartDate = r.ent.StartDate,
                    EndDate = r.ent.EndDate
                })
                .ToList();
        }

        private static int DisableMatches(
            List<MeitarMucarimEntitlementMatch> existing,
            int? userId,
            DateTime now)
        {
            foreach (var match in existing)
            {
                match.IsActive = false;
                match.DisabledAt = now;
                match.DisableUser = userId;
                match.UpdatedAt = now;
                match.UpdateUser = userId;
            }
            return existing.Count;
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

        /// <summary>
        /// Effective entitlement % for MUCARIM matching when topic.match_by_percent is on:
        /// stored position ratio × 100, else hours / position_hours × 100, else ministry_participation_pct
        /// (class-assistant topics 171/361 use Meitar percent as ministry participation).
        /// </summary>
        private static decimal? ResolveEntitlementPercent(
            decimal? positionPercentage,
            decimal hours,
            decimal? positionHours,
            decimal ministryParticipationPct,
            string? assistantTypeName)
        {
            if (string.Equals(assistantTypeName, "class_help", StringComparison.OrdinalIgnoreCase))
                return ministryParticipationPct;

            if (positionPercentage.HasValue)
                return Math.Round(positionPercentage.Value * 100m, 2);

            if (positionHours is > 0)
                return Math.Round(hours / positionHours.Value * 100m, 2);

            return ministryParticipationPct;
        }

        /// <summary>
        /// When both sides lack a usable %, skip the percent gate. When both have values, require
        /// equality within a small tolerance (Meitar/entitlement scales are 0–100). When only one
        /// side has a %, do not match.
        /// </summary>
        private static bool PercentsMatch(decimal? linePercent, decimal? entitlementPercent)
        {
            if (!linePercent.HasValue && !entitlementPercent.HasValue)
                return true;

            if (!linePercent.HasValue || !entitlementPercent.HasValue)
                return false;

            return Math.Abs(linePercent.Value - entitlementPercent.Value) <= 0.01m;
        }

        private async Task<(int NewCount, int VoidedCount)> RefreshUnitMismatchesAsync(
            int entityId,
            IReadOnlyCollection<int> lineIds,
            int? matchProcessId,
            int? userId,
            CancellationToken cancellationToken)
        {
            var ids = lineIds.Distinct().ToList();
            if (ids.Count == 0)
                return (0, 0);

            var statusIds = await _shared.Statuses.AsNoTracking()
                .Where(s => s.Object == StatusObjects.DataMismatch && s.IsActive)
                .ToDictionaryAsync(s => s.Code, s => s.Id, cancellationToken);
            if (!statusIds.TryGetValue(DataMismatchStatusCodes.New, out var newStatusId) ||
                !statusIds.TryGetValue(DataMismatchStatusCodes.Void, out var voidStatusId))
                throw new InvalidOperationException("סטטוסי אי-התאמה 'חדש' או 'בוטל' לא נמצאו בטבלת הסטטוסים");

            var lines = await _context.MeitarMucarim
                .IgnoreQueryFilters()
                .Where(m => m.EntityId == entityId && ids.Contains(m.Id))
                .Select(m => new { m.Id, m.PeriodYear, m.PeriodMonth, m.UnitCount })
                .ToListAsync(cancellationToken);
            var lineById = lines.ToDictionary(l => l.Id);

            var matchRows = await (
                from match in _context.MeitarMucarimEntitlementMatches.IgnoreQueryFilters()
                join ent in _context.Entitlements.IgnoreQueryFilters() on match.EntitlementId equals ent.Id
                where match.EntityId == entityId
                      && match.IsActive
                      && ids.Contains(match.MeitarMucarimId)
                select new { match.MeitarMucarimId, ent.Hours, ent.PositionPercentage, ent.AssistantTypeId }
            ).ToListAsync(cancellationToken);
            var matchesByLine = matchRows
                .GroupBy(m => m.MeitarMucarimId)
                .ToDictionary(g => g.Key, g => g.Select(x => (x.Hours, x.PositionPercentage, x.AssistantTypeId)).ToList());

            var assistantTypes = (await _shared.AssistantTypes.AsNoTracking()
                .Select(t => new { t.Id, t.Name, t.DisplayName })
                .ToListAsync(cancellationToken))
                .ToDictionary(t => t.Id, t => (t.Name, t.DisplayName));

            var current = await _context.DataMismatches
                .IgnoreQueryFilters()
                .Where(m => m.EntityId == entityId
                            && m.IsCurrent
                            && m.Source == DataMismatchSources.Mucarim
                            && m.CheckCode == DataMismatchCheckCodes.UnitsMismatch
                            && m.MeitarMucarimId != null
                            && ids.Contains(m.MeitarMucarimId.Value))
                .ToListAsync(cancellationToken);
            var currentByLine = new Dictionary<int, DataMismatch>();
            foreach (var row in current)
            {
                var lineId = row.MeitarMucarimId!.Value;
                if (!currentByLine.ContainsKey(lineId))
                    currentByLine[lineId] = row;
            }

            var keptIds = new HashSet<int>();
            var newCount = 0;
            var now = DateTime.UtcNow;

            foreach (var lineId in ids)
            {
                if (!lineById.TryGetValue(lineId, out var line))
                    continue;

                matchesByLine.TryGetValue(lineId, out var matches);
                var outcome = EvaluateUnitMismatch(line.UnitCount, matches, assistantTypes);
                currentByLine.TryGetValue(lineId, out var open);

                if (outcome == null)
                    continue;

                if (open != null)
                {
                    open.Message = outcome.Value.Message;
                    open.ActualValue = outcome.Value.Actual;
                    open.ExpectedValue = outcome.Value.Expected;
                    open.PeriodYear = line.PeriodYear;
                    open.PeriodMonth = line.PeriodMonth;
                    if (matchProcessId.HasValue)
                        open.MatchProcessId = matchProcessId;
                    open.UpdatedAt = now;
                    open.UpdateUser = userId;
                    keptIds.Add(open.Id);
                    continue;
                }

                _context.DataMismatches.Add(new DataMismatch
                {
                    EntityId = entityId,
                    Source = DataMismatchSources.Mucarim,
                    CheckCode = DataMismatchCheckCodes.UnitsMismatch,
                    Message = outcome.Value.Message,
                    PeriodYear = line.PeriodYear,
                    PeriodMonth = line.PeriodMonth,
                    ActualValue = outcome.Value.Actual,
                    ExpectedValue = outcome.Value.Expected,
                    IsCurrent = true,
                    StatusId = newStatusId,
                    MeitarMucarimId = lineId,
                    MatchProcessId = matchProcessId,
                    CreatedAt = now,
                    UserId = userId,
                    UpdatedAt = now,
                    UpdateUser = userId
                });
                newCount++;
            }

            var voidedCount = 0;
            foreach (var row in current)
            {
                if (keptIds.Contains(row.Id))
                    continue;
                row.IsCurrent = false;
                row.StatusId = voidStatusId;
                row.UpdatedAt = now;
                row.UpdateUser = userId;
                voidedCount++;
            }

            await _context.SaveChangesAsync(cancellationToken);
            return (newCount, voidedCount);
        }

        private static (decimal? Actual, decimal Expected, string Message)? EvaluateUnitMismatch(
            decimal? unitCount,
            List<(decimal Hours, decimal? PositionPercentage, int AssistantTypeId)>? matches,
            Dictionary<int, (string Name, string DisplayName)> assistantTypes)
        {
            if (matches == null || matches.Count == 0)
                return null;

            UnitCheckRule? rule = null;
            foreach (var match in matches)
            {
                assistantTypes.TryGetValue(match.AssistantTypeId, out var type);
                var next = ResolveUnitCheckRule(type.Name, type.DisplayName);
                if (next == UnitCheckRule.None)
                    return null;
                if (rule == null)
                    rule = next;
                else if (rule != next)
                    return null;
            }

            var expected = rule switch
            {
                UnitCheckRule.PositionCount => matches.Count,
                UnitCheckRule.PositionFte => matches.Sum(m => m.PositionPercentage ?? 0m),
                _ => matches.Sum(m => m.Hours)
            };

            if (unitCount.HasValue && Math.Abs(unitCount.Value - expected) <= 0.01m)
                return null;

            var actualText = unitCount.HasValue
                ? unitCount.Value.ToString("0.####", CultureInfo.InvariantCulture)
                : "חסר";
            var expectedText = expected.ToString("0.####", CultureInfo.InvariantCulture);
            var message = rule switch
            {
                UnitCheckRule.PositionCount =>
                    $"מספר יחידות {actualText} אינו תואם למספר הזכאויות {expectedText}",
                UnitCheckRule.PositionFte =>
                    $"מספר יחידות {actualText} אינו תואם למשרות הזכאויות {expectedText}",
                _ => $"מספר יחידות {actualText} אינו תואם לסכום השעות השבועיות {expectedText}"
            };
            return (unitCount, expected, message);
        }

        private static UnitCheckRule ResolveUnitCheckRule(string? typeName, string? displayName)
        {
            if (string.Equals(typeName, "second_help", StringComparison.OrdinalIgnoreCase))
                return UnitCheckRule.PositionCount;
            if (string.Equals(typeName, "kindergarden_help", StringComparison.OrdinalIgnoreCase))
                return UnitCheckRule.PositionFte;
            if (string.Equals(typeName, "class_help", StringComparison.OrdinalIgnoreCase))
                return UnitCheckRule.WeeklyHours;
            if (string.Equals(displayName?.Trim(), "סייעת רפואית", StringComparison.Ordinal))
                return UnitCheckRule.WeeklyHours;
            return UnitCheckRule.None;
        }

        private enum UnitCheckRule
        {
            None,
            WeeklyHours,
            PositionCount,
            PositionFte
        }

        private sealed record EntitlementMatchCandidate(
            int Id,
            int AssistantTypeId,
            int InstitutionId,
            int HebrewYearId,
            DateOnly StartDate,
            DateOnly EndDate,
            decimal? Percent);
    }
}
