namespace PetelAssistants.Api.Helpers
{
    /// <summary>A MUTAVIM or GY row reduced to the fields used for share matching.</summary>
    public sealed record MeitarShareLine(
        int Id,
        int PeriodYear,
        int PeriodMonth,
        string BeneficiaryCode,
        DateOnly CalcDate,
        DateOnly? EffectiveDate,
        string? TopicCode,
        string? TopicDescription,
        string? SettlementCode,
        string? CalcCode,
        decimal? UnitCount,
        decimal? ParticipationPercent,
        decimal CalculatedAmount,
        decimal? PreviousCalculatedAmount,
        decimal? CalculatedDifference)
    {
        public DateOnly? EffectiveMonth => EffectiveDate is DateOnly d ? new DateOnly(d.Year, d.Month, 1) : null;
    }

    public sealed record MeitarShareTopic(int AssistantTypeId, string? UnitType, bool MatchByPercent);

    public sealed record MeitarShareCandidate(
        int Id,
        int AssistantTypeId,
        int HebrewYearId,
        DateOnly StartDate,
        DateOnly EndDate,
        decimal Hours,
        decimal? Fte,
        decimal MinistryParticipationPct);

    public sealed record MeitarShareYear(int Id, DateOnly StartDate, DateOnly EndDate, decimal FullHours, decimal WeeksPerMonth);

    public sealed record MeitarShare(
        int EntitlementId,
        decimal ShareHours,
        decimal ShareFte,
        decimal ShareAmount,
        decimal AllocatedHours,
        decimal AllocatedFte,
        decimal AllocatedAmount);

    /// <summary>
    /// Splits locality-level Meitar rows across entitlements. Pure calculation, no I/O.
    /// </summary>
    public static class MeitarShareCalculator
    {
        private const int HoursScale = 4;
        private const int AmountScale = 2;

        private sealed class Level
        {
            public decimal Ratio;
            public decimal Hours;
            public decimal Fte;
            public decimal Amount;
        }

        private sealed class Work
        {
            public required MeitarShareLine Line;
            public required MeitarShareTopic Topic;
            public required MeitarShareYear Year;
            public required List<MeitarShareCandidate> Candidates;
            public Dictionary<int, Level> Levels = new();
            public Dictionary<int, (decimal Hours, decimal Fte)>? GyDelta;
        }

        /// <summary>
        /// Returns shares per line id. Pass every calculation of each effective month so that
        /// corrections can be compared with the previous calculation.
        /// </summary>
        public static Dictionary<int, List<MeitarShare>> Calculate(
            bool isGy,
            IEnumerable<MeitarShareLine> lines,
            IReadOnlyDictionary<string, MeitarShareTopic> topics,
            IReadOnlyList<MeitarShareYear> years,
            IEnumerable<MeitarShareCandidate> candidates)
        {
            var byTypeYear = candidates
                .GroupBy(c => (c.AssistantTypeId, c.HebrewYearId))
                .ToDictionary(g => g.Key, g => g.OrderBy(c => c.Id).ToList());

            var result = new Dictionary<int, List<MeitarShare>>();
            var work = new List<Work>();

            foreach (var line in lines)
            {
                result[line.Id] = new List<MeitarShare>();
                if (line.EffectiveDate is not DateOnly effective || string.IsNullOrWhiteSpace(line.TopicCode))
                    continue;
                if (!topics.TryGetValue(line.TopicCode.Trim(), out var topic))
                    continue;
                var year = years.FirstOrDefault(y => y.StartDate <= effective && effective <= y.EndDate);
                if (year == null || !byTypeYear.TryGetValue((topic.AssistantTypeId, year.Id), out var pool))
                    continue;

                var monthStart = line.EffectiveMonth!.Value;
                var monthEnd = monthStart.AddMonths(1).AddDays(-1);
                var matched = pool
                    .Where(c => c.StartDate <= monthEnd && c.EndDate >= monthStart)
                    .Where(c => isGy || !topic.MatchByPercent
                                || (line.ParticipationPercent is decimal pct
                                    && Math.Abs(pct - c.MinistryParticipationPct) <= 0.01m))
                    .ToList();

                var item = new Work { Line = line, Topic = topic, Year = year, Candidates = matched };
                if (isGy)
                    FillGyAmounts(item);
                else
                    FillMutavim(item);
                work.Add(item);
            }

            if (isGy)
            {
                foreach (var group in work.GroupBy(w => (w.Line.EffectiveMonth, w.Topic.AssistantTypeId)))
                    SpreadGyHours(group.ToList());
            }

            foreach (var chain in work.GroupBy(w => ChainKey(w.Line, isGy)))
            {
                var ordered = chain.OrderBy(w => w.Line.CalcDate).ThenBy(w => w.Line.Id).ToList();
                foreach (var item in ordered)
                    result[item.Line.Id] = BuildShares(item, FindPrevious(item, ordered));
            }

            return result;
        }

        /// <summary>Weekly hours represented by a MUTAVIM row, or 0 when units cannot be converted.</summary>
        public static decimal LineWeeklyHours(decimal? unitCount, string? unitType, decimal fullHours, decimal weeks)
        {
            var units = unitCount ?? 0m;
            return units > 0m ? MeitarUnitTypeHelper.ToWeeklyHours(units, unitType, fullHours, weeks) : 0m;
        }

        private static string ChainKey(MeitarShareLine line, bool isGy)
        {
            var key = $"{line.BeneficiaryCode.Trim()}|{line.TopicCode!.Trim().ToUpperInvariant()}|{line.EffectiveMonth:yyyyMM}";
            return isGy
                ? $"{key}|{line.SettlementCode?.Trim()}|{line.CalcCode?.Trim()}|{line.TopicDescription?.Trim()}"
                : key;
        }

        private static Work? FindPrevious(Work item, List<Work> chain)
        {
            var previousAmount = item.Line.PreviousCalculatedAmount ?? 0m;
            if (previousAmount == 0m)
                return null;

            var earlier = chain.Where(w => w.Line.CalcDate < item.Line.CalcDate).ToList();
            if (earlier.Count == 0)
                return null;
            var latest = earlier[^1].Line.CalcDate;
            // A different amount means an intermediate calculation is missing.
            return earlier.LastOrDefault(w => w.Line.CalcDate == latest && w.Line.CalculatedAmount == previousAmount);
        }

        private static void FillMutavim(Work item)
        {
            var count = item.Candidates.Count;
            if (count == 0)
                return;

            var weights = item.Candidates.Select(c => Math.Max(c.Hours, 0m)).ToArray();
            var total = weights.Sum();
            var lineHours = LineWeeklyHours(item.Line.UnitCount, item.Topic.UnitType, item.Year.FullHours, item.Year.WeeksPerMonth);
            var basis = Math.Max(lineHours, total);

            var amounts = Split(item.Line.CalculatedAmount, weights, basis, AmountScale);
            var hours = lineHours > 0m ? Split(lineHours, weights, basis, HoursScale) : new decimal[count];
            var fte = lineHours > 0m ? Split(lineHours / item.Year.FullHours, weights, basis, HoursScale) : new decimal[count];

            for (var i = 0; i < count; i++)
            {
                item.Levels[item.Candidates[i].Id] = new Level
                {
                    Ratio = basis > 0m ? weights[i] / basis : 0m,
                    Hours = hours[i],
                    Fte = fte[i],
                    Amount = amounts[i]
                };
            }
        }

        private static decimal CandidateFte(MeitarShareCandidate c, MeitarShareYear year) =>
            Math.Max(c.Fte ?? c.Hours / year.FullHours, 0m);

        private static void FillGyAmounts(Work item)
        {
            var weights = item.Candidates.Select(c => CandidateFte(c, item.Year)).ToArray();
            var total = weights.Sum();
            var amounts = Split(item.Line.CalculatedAmount, weights, total, AmountScale);
            for (var i = 0; i < weights.Length; i++)
            {
                item.Levels[item.Candidates[i].Id] = new Level
                {
                    Ratio = total > 0m ? weights[i] / total : 0m,
                    Amount = amounts[i]
                };
            }
        }

        /// <summary>
        /// Spreads each entitlement's hours and FTE over the GY rows of one effective month.
        /// The change is counted once for the whole group, on its first calculation, so later
        /// corrections that reshuffle weights or omit rows cannot add or lose hours.
        /// </summary>
        private static void SpreadGyHours(List<Work> group)
        {
            var steps = group.GroupBy(w => w.Line.CalcDate).OrderBy(g => g.Key).ToList();
            var snapshot = new Dictionary<string, List<Work>>();
            var first = true;

            foreach (var step in steps)
            {
                var rows = step.OrderBy(w => w.Line.Id).ToList();
                foreach (var chain in rows.GroupBy(w => ChainKey(w.Line, true)))
                    snapshot[chain.Key] = chain.ToList();

                var active = snapshot.Values.SelectMany(v => v).OrderBy(w => w.Line.Id).ToList();
                var weights = active.Select(w => Math.Abs(w.Line.CalculatedAmount)).ToArray();
                var total = weights.Sum();
                if (total == 0m)
                {
                    weights = active.Select(_ => 1m).ToArray();
                    total = weights.Length;
                }

                var countNow = first && rows.All(w => (w.Line.PreviousCalculatedAmount ?? 0m) == 0m);
                var indexById = active.Select((w, i) => (w.Line.Id, i)).ToDictionary(x => x.Id, x => x.i);

                foreach (var row in rows)
                    row.GyDelta = new Dictionary<int, (decimal, decimal)>();

                foreach (var candidate in rows[0].Candidates)
                {
                    var hours = Split(Math.Max(candidate.Hours, 0m), weights, total, HoursScale);
                    var fte = Split(CandidateFte(candidate, rows[0].Year), weights, total, HoursScale);
                    foreach (var row in rows)
                    {
                        var i = indexById[row.Line.Id];
                        var level = row.Levels[candidate.Id];
                        level.Hours = hours[i];
                        level.Fte = fte[i];
                        if (countNow)
                            row.GyDelta![candidate.Id] = (hours[i], fte[i]);
                    }
                }

                first = false;
            }
        }

        private static List<MeitarShare> BuildShares(Work item, Work? previous)
        {
            var isFirst = (item.Line.PreviousCalculatedAmount ?? 0m) == 0m;
            var shares = new List<MeitarShare>(item.Levels.Count);

            decimal[] fallback = Array.Empty<decimal>();
            var ids = item.Levels.Keys.ToList();
            if (!isFirst && previous == null && ids.Count > 0)
            {
                var ratios = ids.Select(id => item.Levels[id].Ratio).ToArray();
                fallback = Split(item.Line.CalculatedDifference ?? 0m, ratios, 1m, AmountScale);
            }

            for (var i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                var now = item.Levels[id];
                decimal hours, fte, amount;
                if (isFirst)
                {
                    (hours, fte, amount) = (now.Hours, now.Fte, now.Amount);
                }
                else if (previous != null)
                {
                    var before = previous.Levels.GetValueOrDefault(id) ?? new Level();
                    (hours, fte, amount) = (now.Hours - before.Hours, now.Fte - before.Fte, now.Amount - before.Amount);
                }
                else
                {
                    (hours, fte, amount) = (0m, 0m, fallback[i]);
                }

                if (item.GyDelta != null)
                    (hours, fte) = item.GyDelta.GetValueOrDefault(id);

                shares.Add(new MeitarShare(id, now.Hours, now.Fte, now.Amount, hours, fte, amount));
            }

            // An entitlement that dropped out on a correction gives back its earlier share.
            if (previous != null)
            {
                foreach (var (id, before) in previous.Levels)
                {
                    if (!item.Levels.ContainsKey(id))
                        shares.Add(new MeitarShare(id, 0m, 0m, 0m, -before.Hours, -before.Fte, -before.Amount));
                }
            }

            return shares;
        }

        /// <summary>
        /// Splits <paramref name="value"/> by weight / basis. Rounding the running total keeps the
        /// parts summing exactly to the rounded share of the whole.
        /// </summary>
        private static decimal[] Split(decimal value, decimal[] weights, decimal basis, int scale)
        {
            var parts = new decimal[weights.Length];
            if (basis <= 0m || value == 0m)
                return parts;

            decimal running = 0m, allocated = 0m;
            for (var i = 0; i < weights.Length; i++)
            {
                running += weights[i];
                var target = Math.Round(value * Math.Min(running, basis) / basis, scale, MidpointRounding.AwayFromZero);
                parts[i] = target - allocated;
                allocated = target;
            }
            return parts;
        }
    }
}
