using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs.Meitar;
using PetelAssistants.Api.Helpers;
using PetelAssistants.Api.Models;
using PetelAssistants.Api.Tenancy;

namespace PetelAssistants.Api.Services
{
    /// <summary>
    /// Matches MUTAVIM and GY rows, which carry no institution code, to all entitlements of the
    /// mapped assistant type in the locality and stores each entitlement's share.
    /// </summary>
    public class MeitarEntitlementShareMatchService
    {
        private const int LockNamespace = 170_019;

        private readonly AssistDbContext _context;
        private readonly SharedDbContext _shared;
        private readonly FullPositionHoursResolver _hoursResolver;
        private readonly ILogger<MeitarEntitlementShareMatchService> _logger;

        private readonly HashSet<(int EntityId, int TypeId, int YearId)> _pending = new();
        private int? _pendingUserId;
        private int? _pendingEntitlementId;
        private int _batchDepth;

        public MeitarEntitlementShareMatchService(
            AssistDbContext context,
            SharedDbContext shared,
            FullPositionHoursResolver hoursResolver,
            ILogger<MeitarEntitlementShareMatchService> logger)
        {
            _context = context;
            _shared = shared;
            _hoursResolver = hoursResolver;
            _logger = logger;
        }

        public static bool IsSupportedSource(string? source) =>
            source != null && MeitarEntitlementMatchSources.ShareSources.Contains(source);

        // ─── Write ───────────────────────────────────────────────────────────────

        public async Task<MeitarShareMatchResultDto> MatchPeriodAsync(
            int entityId,
            string source,
            int periodYear,
            int periodMonth,
            int? userId,
            string matchTrigger = MeitarEntitlementMatchTriggers.PeriodRecheck)
        {
            if (!IsSupportedSource(source))
                throw new ArgumentException($"Unsupported source '{source}'", nameof(source));

            var topics = await LoadTopicsAsync();
            return await RunLockedAsync(entityId, async () =>
            {
                var all = await LoadLinesAsync(Scoped(_context, entityId), source, null);
                var inPeriod = all.Where(l => l.PeriodYear == periodYear && l.PeriodMonth == periodMonth).ToList();
                var months = inPeriod.Where(l => l.EffectiveMonth != null).Select(l => l.EffectiveMonth!.Value).ToHashSet();
                var related = all.Where(l => l.EffectiveMonth is DateOnly m && months.Contains(m)).ToList();

                var counted = inPeriod.Select(l => l.Id).ToHashSet();
                var toWrite = new HashSet<int>(counted);
                if (inPeriod.Count > 0)
                {
                    var firstCalc = inPeriod.Min(l => l.CalcDate);
                    toWrite.UnionWith(related.Where(l => l.CalcDate >= firstCalc).Select(l => l.Id));
                }

                return await RecomputeAsync(entityId, source, related, toWrite, counted, topics, userId,
                    new MeitarEntitlementMatchProcess
                    {
                        MatchTrigger = matchTrigger,
                        PeriodYear = periodYear,
                        PeriodMonth = periodMonth
                    });
            });
        }

        public async Task<MeitarShareMatchResultDto> MatchEntitlementAsync(int entityId, int entitlementId, int? userId)
        {
            var entitlement = await _context.Entitlements.AsNoTracking()
                .Where(e => e.Id == entitlementId)
                .Select(e => new { e.AssistantTypeId, e.HebrewYearId })
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException("הזכאות לא נמצאה");

            return await MatchTypeYearAsync(
                entityId, entitlement.AssistantTypeId, entitlement.HebrewYearId, entitlementId, userId);
        }

        /// <summary>Best-effort refresh after an entitlement is created, versioned, or cancelled.</summary>
        public async Task OnEntitlementChangedAsync(Entitlement entitlement, int? userId)
        {
            _pending.Add((entitlement.EntityId, entitlement.AssistantTypeId, entitlement.HebrewYearId));
            _pendingUserId = userId;
            _pendingEntitlementId = _pending.Count == 1 && _batchDepth == 0 ? entitlement.Id : null;
            if (_batchDepth == 0)
                await FlushPendingAsync();
        }

        /// <summary>Defers refreshes until the returned scope is disposed.</summary>
        public IAsyncDisposable BeginBatch()
        {
            _batchDepth++;
            return new BatchScope(this);
        }

        private sealed class BatchScope : IAsyncDisposable
        {
            private MeitarEntitlementShareMatchService? _owner;
            public BatchScope(MeitarEntitlementShareMatchService owner) => _owner = owner;

            public async ValueTask DisposeAsync()
            {
                var owner = _owner;
                if (owner == null)
                    return;
                _owner = null;
                if (--owner._batchDepth == 0)
                    await owner.FlushPendingAsync();
            }
        }

        private async Task FlushPendingAsync()
        {
            var pending = _pending.ToList();
            _pending.Clear();
            foreach (var (entityId, typeId, yearId) in pending)
            {
                try
                {
                    await MatchTypeYearAsync(entityId, typeId, yearId, _pendingEntitlementId, _pendingUserId);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Meitar share matching failed for entity {EntityId}, type {TypeId}, year {YearId} (best-effort)",
                        entityId, typeId, yearId);
                }
            }
        }

        private async Task<MeitarShareMatchResultDto> MatchTypeYearAsync(
            int entityId, int typeId, int yearId, int? entitlementId, int? userId)
        {
            var total = new MeitarShareMatchResultDto();
            var topics = await LoadTopicsAsync();
            var year = await _shared.HebrewYears.AsNoTracking().FirstOrDefaultAsync(y => y.Id == yearId);
            if (year?.StartDate is not DateOnly start || year.EndDate is not DateOnly end)
                return total;

            var db = Scoped(_context, entityId);
            var codes = topics.Where(t => t.Value.AssistantTypeId == typeId).Select(t => t.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Lines still linked to this type are refreshed too, in case the topic was remapped.
            var linked = await db.Matches.AsNoTracking()
                .Where(m => m.Entitlement!.AssistantTypeId == typeId && m.Entitlement.HebrewYearId == yearId)
                .Select(m => new { m.MeitarMutavimId, m.MeitarGy003Id, m.MeitarGy019Id, m.MeitarGy033Id })
                .Distinct()
                .ToListAsync();
            if (codes.Count == 0 && linked.Count == 0)
                return total;

            foreach (var source in MeitarEntitlementMatchSources.ShareSources)
            {
                var linkedIds = linked
                    .Select(m => LineIdOf(source, m.MeitarMutavimId, m.MeitarGy003Id, m.MeitarGy019Id, m.MeitarGy033Id))
                    .Where(id => id != null).Select(id => id!.Value).ToHashSet();

                var result = await RunLockedAsync(entityId, async () =>
                {
                    var all = await LoadLinesAsync(db, source, null);
                    var lines = all.Where(l =>
                            linkedIds.Contains(l.Id)
                            || (l.EffectiveDate is DateOnly d && d >= start && d <= end
                                && l.TopicCode != null && codes.Contains(l.TopicCode.Trim())))
                        .ToList();
                    if (lines.Count == 0)
                        return new MeitarShareMatchResultDto();

                    var ids = lines.Select(l => l.Id).ToHashSet();
                    return await RecomputeAsync(entityId, source, lines, ids, ids, topics, userId,
                        new MeitarEntitlementMatchProcess
                        {
                            MatchTrigger = MeitarEntitlementMatchTriggers.Entitlement,
                            EntitlementId = entitlementId
                        });
                });
                total.MatchedCount += result.MatchedCount;
                total.RemovedCount += result.RemovedCount;
                total.UnmatchedLineCount += result.UnmatchedLineCount;
            }

            return total;
        }

        private async Task<MeitarShareMatchResultDto> RunLockedAsync(int entityId, Func<Task<MeitarShareMatchResultDto>> action)
        {
            var own = _context.Database.CurrentTransaction == null;
            await using var tx = own ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                // One writer per entity, so concurrent refreshes cannot insert the same link.
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock({LockNamespace}, {entityId})");
                var result = await action();
                if (tx != null)
                    await tx.CommitAsync();
                return result;
            }
            finally
            {
                DetachTracked();
            }
        }

        private void DetachTracked()
        {
            var autoDetect = _context.ChangeTracker.AutoDetectChangesEnabled;
            _context.ChangeTracker.AutoDetectChangesEnabled = false;
            try
            {
                foreach (var entry in _context.ChangeTracker.Entries().ToList())
                {
                    if (entry.Entity is MeitarEntitlementShareMatch
                        || (entry.Entity is MeitarEntitlementMatchProcess p && IsSupportedSource(p.Source)))
                        entry.State = EntityState.Detached;
                }
            }
            finally
            {
                _context.ChangeTracker.AutoDetectChangesEnabled = autoDetect;
            }
        }

        private async Task<MeitarShareMatchResultDto> RecomputeAsync(
            int entityId,
            string source,
            List<MeitarShareLine> lines,
            HashSet<int> toWrite,
            HashSet<int> counted,
            Dictionary<string, MeitarShareTopic> topics,
            int? userId,
            MeitarEntitlementMatchProcess process)
        {
            var db = Scoped(_context, entityId);
            var shares = new Dictionary<int, List<MeitarShare>>();

            if (lines.Count > 0)
            {
                var years = (await LoadYearsAsync(entityId))
                    .Where(y => lines.Any(l => l.EffectiveDate >= y.StartDate && l.EffectiveDate <= y.EndDate))
                    .ToList();
                var yearIds = years.Select(y => y.Id).ToList();
                var typeIds = lines
                    .Select(l => l.TopicCode != null && topics.TryGetValue(l.TopicCode.Trim(), out var t) ? t.AssistantTypeId : (int?)null)
                    .Where(t => t != null).Select(t => t!.Value).Distinct().ToList();

                var candidates = typeIds.Count == 0 || yearIds.Count == 0
                    ? new List<MeitarShareCandidate>()
                    : await db.Entitlements.AsNoTracking()
                        .Where(e => e.IsLastVersion && !e.IsCancelled && e.IsValid
                                    && yearIds.Contains(e.HebrewYearId) && typeIds.Contains(e.AssistantTypeId))
                        .Select(e => new MeitarShareCandidate(
                            e.Id, e.AssistantTypeId, e.HebrewYearId, e.StartDate, e.EndDate,
                            e.Hours, e.PositionPercentage, e.MinistryParticipationPct))
                        .ToListAsync();

                shares = MeitarShareCalculator.Calculate(
                    source != MeitarEntitlementMatchSources.Mutavim, lines, topics, years, candidates);
            }

            var existing = toWrite.Count == 0
                ? new List<MeitarEntitlementShareMatch>()
                : await ForLines(db.Matches, source, toWrite.ToList()).ToListAsync();
            var existingByKey = existing.ToDictionary(m => (LineIdOf(m), m.EntitlementId));

            var now = DateTime.UtcNow;
            process.EntityId = entityId;
            process.Source = source;
            process.CreatedAt = process.UpdatedAt = now;
            process.UserId = process.UpdateUser = userId;

            var result = new MeitarShareMatchResultDto();
            var autoDetect = _context.ChangeTracker.AutoDetectChangesEnabled;
            _context.ChangeTracker.AutoDetectChangesEnabled = false;
            try
            {
                _context.MeitarEntitlementMatchProcesses.Add(process);

                foreach (var lineId in toWrite)
                {
                    var lineShares = shares.GetValueOrDefault(lineId) ?? new List<MeitarShare>();
                    if (counted.Contains(lineId))
                    {
                        result.MatchedCount += lineShares.Count;
                        if (lineShares.Count == 0)
                            result.UnmatchedLineCount++;
                    }

                    foreach (var share in lineShares)
                    {
                        if (existingByKey.Remove((lineId, share.EntitlementId), out var match))
                        {
                            if (IsSame(match, share))
                                continue;
                            Apply(match, share);
                            match.MatchProcess = process;
                            match.UpdatedAt = now;
                            match.UpdateUser = userId;
                        }
                        else
                        {
                            match = new MeitarEntitlementShareMatch
                            {
                                EntityId = entityId,
                                EntitlementId = share.EntitlementId,
                                MatchProcess = process,
                                CreatedAt = now,
                                UserId = userId,
                                UpdatedAt = now,
                                UpdateUser = userId
                            };
                            SetLineId(match, source, lineId);
                            Apply(match, share);
                            _context.MeitarEntitlementShareMatches.Add(match);
                        }
                    }
                }

                result.RemovedCount = existingByKey.Keys.Count(k => counted.Contains(k.Item1));
                _context.MeitarEntitlementShareMatches.RemoveRange(existingByKey.Values);

                process.MatchedCount = result.MatchedCount;
                process.DisabledCount = result.RemovedCount;
                process.UnmatchedLineCount = result.UnmatchedLineCount;
            }
            finally
            {
                _context.ChangeTracker.AutoDetectChangesEnabled = autoDetect;
            }

            await _context.SaveChangesAsync();

            _logger.LogInformation(
                "Meitar share match {Source} ({Trigger}) for entity {EntityId}: matched={Matched}, removed={Removed}, unmatchedLines={Unmatched}",
                source, process.MatchTrigger, entityId, result.MatchedCount, result.RemovedCount, result.UnmatchedLineCount);
            return result;
        }

        private static bool IsSame(MeitarEntitlementShareMatch m, MeitarShare s) =>
            m.ShareHours == s.ShareHours && m.ShareFte == s.ShareFte && m.ShareAmount == s.ShareAmount
            && m.AllocatedHours == s.AllocatedHours && m.AllocatedFte == s.AllocatedFte
            && m.AllocatedAmount == s.AllocatedAmount;

        private static void Apply(MeitarEntitlementShareMatch m, MeitarShare s)
        {
            m.ShareHours = s.ShareHours;
            m.ShareFte = s.ShareFte;
            m.ShareAmount = s.ShareAmount;
            m.AllocatedHours = s.AllocatedHours;
            m.AllocatedFte = s.AllocatedFte;
            m.AllocatedAmount = s.AllocatedAmount;
        }

        // ─── Read ────────────────────────────────────────────────────────────────

        public async Task<Dictionary<int, int>> GetMatchCountsAsync(string source, IEnumerable<int> lineIds)
        {
            var ids = lineIds.Distinct().ToList();
            if (ids.Count == 0)
                return new Dictionary<int, int>();

            var query = ForLines(_context.MeitarEntitlementShareMatches.AsNoTracking(), source, ids);
            var grouped = source switch
            {
                MeitarEntitlementMatchSources.Mutavim => query.GroupBy(m => m.MeitarMutavimId!.Value),
                MeitarEntitlementMatchSources.Gy003 => query.GroupBy(m => m.MeitarGy003Id!.Value),
                MeitarEntitlementMatchSources.Gy019 => query.GroupBy(m => m.MeitarGy019Id!.Value),
                _ => query.GroupBy(m => m.MeitarGy033Id!.Value)
            };
            return await grouped.Select(g => new { g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.Count);
        }

        public async Task<MeitarShareMatchLineDto?> GetByLineAsync(int entityId, string source, int lineId)
        {
            var db = Current();
            var line = (await LoadLinesAsync(db, source, new List<int> { lineId })).FirstOrDefault();
            if (line == null)
                return null;

            var matches = await ForLines(db.Matches.AsNoTracking(), source, new List<int> { lineId }).ToListAsync();
            var items = await MapAsync(matches, new Dictionary<(string, int), MeitarShareLine> { [(source, lineId)] = line });

            decimal? lineHours = null;
            if (source == MeitarEntitlementMatchSources.Mutavim && line.EffectiveDate is DateOnly d && line.TopicCode != null)
            {
                var topics = await LoadTopicsAsync();
                var year = (await LoadYearsAsync(entityId)).FirstOrDefault(y => y.StartDate <= d && d <= y.EndDate);
                if (year != null && topics.TryGetValue(line.TopicCode.Trim(), out var topic))
                {
                    var hours = MeitarShareCalculator.LineWeeklyHours(line.UnitCount, topic.UnitType, year.FullHours, year.WeeksPerMonth);
                    if (hours > 0m)
                        lineHours = Math.Round(hours, 4, MidpointRounding.AwayFromZero);
                }
            }

            return new MeitarShareMatchLineDto
            {
                Source = source,
                LineId = lineId,
                TopicCode = line.TopicCode,
                TopicDescription = line.TopicDescription,
                EffectiveDate = line.EffectiveDate,
                CalculatedAmount = line.CalculatedAmount,
                CalculatedDifference = line.CalculatedDifference,
                LineHours = lineHours,
                UnallocatedHours = lineHours - items.Sum(i => i.ShareHours),
                UnallocatedAmount = line.CalculatedAmount - items.Sum(i => i.ShareAmount),
                Items = items.OrderBy(i => i.EntitlementInstitutionName).ThenBy(i => i.EntitlementId).ToList()
            };
        }

        public async Task<List<MeitarShareMatchItemDto>> GetByEntitlementAsync(int entitlementId)
        {
            var db = Current();
            var matches = await db.Matches.AsNoTracking().Where(m => m.EntitlementId == entitlementId).ToListAsync();
            var lines = new Dictionary<(string, int), MeitarShareLine>();
            foreach (var group in matches.GroupBy(SourceOf))
            {
                foreach (var line in await LoadLinesAsync(db, group.Key, group.Select(LineIdOf).ToList()))
                    lines[(group.Key, line.Id)] = line;
            }

            return (await MapAsync(matches, lines))
                .OrderBy(i => i.CalcDate).ThenBy(i => i.EffectiveDate).ThenBy(i => i.Source).ThenBy(i => i.TopicDescription)
                .ToList();
        }

        private async Task<List<MeitarShareMatchItemDto>> MapAsync(
            List<MeitarEntitlementShareMatch> matches,
            Dictionary<(string, int), MeitarShareLine> lines)
        {
            if (matches.Count == 0)
                return new List<MeitarShareMatchItemDto>();

            var entIds = matches.Select(m => m.EntitlementId).Distinct().ToList();
            var ents = await _context.Entitlements.AsNoTracking()
                .Where(e => entIds.Contains(e.Id))
                .Select(e => new
                {
                    e.Id, e.HebrewYearId, e.AssistantTypeId, e.ClassName, e.Hours, e.StartDate, e.EndDate,
                    InstitutionName = e.Institution != null ? e.Institution.Name : null
                })
                .ToDictionaryAsync(e => e.Id);
            var typeNames = await _shared.AssistantTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.DisplayName);

            var items = new List<MeitarShareMatchItemDto>(matches.Count);
            foreach (var m in matches)
            {
                var source = SourceOf(m);
                if (!lines.TryGetValue((source, LineIdOf(m)), out var line) || !ents.TryGetValue(m.EntitlementId, out var e))
                    continue;
                items.Add(new MeitarShareMatchItemDto
                {
                    Id = m.Id,
                    Source = source,
                    LineId = line.Id,
                    EntitlementId = e.Id,
                    HebrewYearId = e.HebrewYearId,
                    PeriodYear = line.PeriodYear,
                    PeriodMonth = line.PeriodMonth,
                    CalcDate = line.CalcDate,
                    EffectiveDate = line.EffectiveDate,
                    TopicCode = line.TopicCode,
                    TopicDescription = line.TopicDescription,
                    CalculatedAmount = line.CalculatedAmount,
                    CalculatedDifference = line.CalculatedDifference,
                    AssistantTypeName = typeNames.GetValueOrDefault(e.AssistantTypeId),
                    EntitlementInstitutionName = e.InstitutionName,
                    ClassName = e.ClassName,
                    Hours = e.Hours,
                    StartDate = e.StartDate,
                    EndDate = e.EndDate,
                    ShareHours = m.ShareHours,
                    ShareFte = m.ShareFte,
                    ShareAmount = m.ShareAmount,
                    AllocatedHours = m.AllocatedHours,
                    AllocatedFte = m.AllocatedFte,
                    AllocatedAmount = m.AllocatedAmount
                });
            }
            return items;
        }

        // ─── Data access ─────────────────────────────────────────────────────────

        private sealed record Tables(
            IQueryable<MeitarMutavim> Mutavim,
            IQueryable<MeitarGy003> Gy003,
            IQueryable<MeitarGy019> Gy019,
            IQueryable<MeitarGy033> Gy033,
            IQueryable<Entitlement> Entitlements,
            IQueryable<MeitarEntitlementShareMatch> Matches);

        private Tables Current() => new(
            _context.MeitarMutavim, _context.MeitarGy003, _context.MeitarGy019, _context.MeitarGy033,
            _context.Entitlements, _context.MeitarEntitlementShareMatches);

        // Writes are scoped to one explicit entity: saving shared year hours recalculates
        // entitlements of every entity from an admin session, outside the tenant filter.
        private static Tables Scoped(AssistDbContext c, int entityId)
        {
            IQueryable<T> Of<T>(DbSet<T> set) where T : class, IEntityScoped =>
                set.IgnoreQueryFilters().Where(x => x.EntityId == entityId);
            return new Tables(
                Of(c.MeitarMutavim), Of(c.MeitarGy003), Of(c.MeitarGy019), Of(c.MeitarGy033),
                Of(c.Entitlements), Of(c.MeitarEntitlementShareMatches));
        }

        private static Task<List<MeitarShareLine>> LoadLinesAsync(Tables db, string source, List<int>? ids) => source switch
        {
            MeitarEntitlementMatchSources.Mutavim => (ids == null ? db.Mutavim : db.Mutavim.Where(m => ids.Contains(m.Id))).AsNoTracking()
                .Select(m => new MeitarShareLine(m.Id, m.PeriodYear, m.PeriodMonth, m.BeneficiaryCode, m.CalcDate,
                    m.EffectiveDate, m.TopicCode, m.TopicDescription, null, null, m.UnitCount, m.ParticipationPercent,
                    m.CalculatedAmount, m.PreviousCalculatedAmount, m.CalculatedDifference))
                .ToListAsync(),
            MeitarEntitlementMatchSources.Gy003 => (ids == null ? db.Gy003 : db.Gy003.Where(m => ids.Contains(m.Id))).AsNoTracking()
                .Select(m => new MeitarShareLine(m.Id, m.PeriodYear, m.PeriodMonth, m.BeneficiaryCode, m.CalcDate,
                    m.EffectiveDate, m.TopicCode, m.SubtopicDescription, m.SettlementCode, m.CalcCode, null, null,
                    m.CalculatedAmount, m.PreviousCalculatedAmount, m.CalculatedDifference))
                .ToListAsync(),
            MeitarEntitlementMatchSources.Gy019 => (ids == null ? db.Gy019 : db.Gy019.Where(m => ids.Contains(m.Id))).AsNoTracking()
                .Select(m => new MeitarShareLine(m.Id, m.PeriodYear, m.PeriodMonth, m.BeneficiaryCode, m.CalcDate,
                    m.EffectiveDate, m.TopicCode, m.SubtopicDescription, m.SettlementCode, m.CalcCode, null, null,
                    m.CalculatedAmount, m.PreviousCalculatedAmount, m.CalculatedDifference))
                .ToListAsync(),
            MeitarEntitlementMatchSources.Gy033 => (ids == null ? db.Gy033 : db.Gy033.Where(m => ids.Contains(m.Id))).AsNoTracking()
                .Select(m => new MeitarShareLine(m.Id, m.PeriodYear, m.PeriodMonth, m.BeneficiaryCode, m.CalcDate,
                    m.EffectiveDate, m.TopicCode, m.SubtopicDescription, m.SettlementCode, m.CalcCode, null, null,
                    m.CalculatedAmount, m.PreviousCalculatedAmount, m.CalculatedDifference))
                .ToListAsync(),
            _ => throw new ArgumentException($"Unsupported source '{source}'", nameof(source))
        };

        private static IQueryable<MeitarEntitlementShareMatch> ForLines(
            IQueryable<MeitarEntitlementShareMatch> query, string source, List<int> ids) => source switch
        {
            MeitarEntitlementMatchSources.Mutavim => query.Where(m => ids.Contains(m.MeitarMutavimId!.Value)),
            MeitarEntitlementMatchSources.Gy003 => query.Where(m => ids.Contains(m.MeitarGy003Id!.Value)),
            MeitarEntitlementMatchSources.Gy019 => query.Where(m => ids.Contains(m.MeitarGy019Id!.Value)),
            _ => query.Where(m => ids.Contains(m.MeitarGy033Id!.Value))
        };

        private static int? LineIdOf(string source, int? mutavim, int? gy003, int? gy019, int? gy033) => source switch
        {
            MeitarEntitlementMatchSources.Mutavim => mutavim,
            MeitarEntitlementMatchSources.Gy003 => gy003,
            MeitarEntitlementMatchSources.Gy019 => gy019,
            _ => gy033
        };

        private static int LineIdOf(MeitarEntitlementShareMatch m) =>
            (m.MeitarMutavimId ?? m.MeitarGy003Id ?? m.MeitarGy019Id ?? m.MeitarGy033Id)!.Value;

        private static string SourceOf(MeitarEntitlementShareMatch m) =>
            m.MeitarMutavimId != null ? MeitarEntitlementMatchSources.Mutavim
            : m.MeitarGy003Id != null ? MeitarEntitlementMatchSources.Gy003
            : m.MeitarGy019Id != null ? MeitarEntitlementMatchSources.Gy019
            : MeitarEntitlementMatchSources.Gy033;

        private static void SetLineId(MeitarEntitlementShareMatch m, string source, int id)
        {
            switch (source)
            {
                case MeitarEntitlementMatchSources.Mutavim: m.MeitarMutavimId = id; break;
                case MeitarEntitlementMatchSources.Gy003: m.MeitarGy003Id = id; break;
                case MeitarEntitlementMatchSources.Gy019: m.MeitarGy019Id = id; break;
                default: m.MeitarGy033Id = id; break;
            }
        }

        private async Task<Dictionary<string, MeitarShareTopic>> LoadTopicsAsync()
        {
            var topics = await _shared.MeitarTopics.AsNoTracking()
                .Where(t => t.IsActive && t.AssistantTypeId != null)
                .OrderBy(t => t.Id)
                .ToListAsync();
            return topics
                .GroupBy(t => t.Code.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => new MeitarShareTopic(g.First().AssistantTypeId!.Value, g.First().UnitType, g.First().MatchByPercent),
                    StringComparer.OrdinalIgnoreCase);
        }

        private async Task<List<MeitarShareYear>> LoadYearsAsync(int entityId)
        {
            var years = await _shared.HebrewYears.AsNoTracking()
                .Where(y => y.StartDate != null && y.EndDate != null)
                .ToListAsync();
            var hours = await _hoursResolver.LoadEffectiveParamsForEntityAsync(entityId);
            return years.Select(y =>
            {
                hours.TryGetValue(y.Id, out var p);
                return new MeitarShareYear(y.Id, y.StartDate!.Value, y.EndDate!.Value,
                    p?.Hours ?? FullPositionHoursResolver.DefaultHours,
                    p?.WeeksPerMonth ?? FullPositionHoursResolver.DefaultWeeksPerMonth);
            }).ToList();
        }
    }
}
