using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Helpers;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Services
{
    /// <summary>
    /// Development-only helper for generating test/demo entitlement allocations from
    /// unallocated paid salary rows in a period.
    /// Runs three deterministic passes per assistant type:
    /// 1) 1-to-1 exact match (within tolerance) -> full entitlement hours.
    /// 2) 1-to-1 underallocate assistant (paid > entitlement, closest fit) -> full entitlement hours.
    /// 3) Best-fit multi-assistant packing on remaining entitlements (paid <= remaining) -> paid hours.
    /// </summary>
    public class SalaryAutoAllocationService
    {
        private const decimal PercentageExactTolerance = 1.0m;
        private const decimal HoursExactTolerance = 0.5m;
        private const decimal FitEpsilon = 0.01m;
        private const decimal DefaultPositionHours = 42.5m;

        private readonly AssistDbContext _context;
        private readonly SharedDbContext _sharedContext;
        private readonly SalaryFileProcessor _salaryFileProcessor;
        private readonly LocalityComparisonSplitService _splitService;
        private readonly ILogger<SalaryAutoAllocationService> _logger;

        public SalaryAutoAllocationService(
            AssistDbContext context,
            SharedDbContext sharedContext,
            SalaryFileProcessor salaryFileProcessor,
            LocalityComparisonSplitService splitService,
            ILogger<SalaryAutoAllocationService> logger)
        {
            _context = context;
            _sharedContext = sharedContext;
            _salaryFileProcessor = salaryFileProcessor;
            _splitService = splitService;
            _logger = logger;
        }

        /// <summary>
        /// Mirrors MainLayout.razor debug button visibility:
        /// shared_schema.system_attributes Id == 9999 or Name == "Show debug button" with value "true" or "1".
        /// </summary>
        public async Task<bool> IsDevToolsEnabledAsync()
        {
            var debugAttr = await _sharedContext.SystemAttributes
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == 9999 || a.Name == "Show debug button");

            if (debugAttr == null || string.IsNullOrWhiteSpace(debugAttr.Value))
                return false;

            var value = debugAttr.Value.Trim();
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";
        }

        public async Task<DevAutoAllocatePreviewDto> PreviewAsync(int periodYear, int periodMonth)
        {
            return await BuildPlanAsync(periodYear, periodMonth);
        }

        public async Task<DevAutoAllocateApplyResultDto> ApplyAsync(
            int entityId,
            int periodYear,
            int periodMonth,
            int? userId)
        {
            var plan = await BuildPlanAsync(periodYear, periodMonth);

            var createdCount = 0;
            if (plan.PlannedMatches.Count > 0)
            {
                var now = DateTime.UtcNow;
                var allocations = plan.PlannedMatches.Select(m => new EntitlementAllocation
                {
                    EntityId = entityId,
                    EntitlementId = m.EntitlementId,
                    PersonId = m.PersonId,
                    StartDate = m.EntitlementStartDate,
                    EndDate = m.EntitlementEndDate,
                    Hours = m.AllocatedHours,
                    HoursUnit = m.EntitlementHoursUnit,
                    IsActive = true,
                    CreatedAt = now,
                    UserId = userId,
                    UpdatedAt = now,
                    UpdateUser = userId
                }).ToList();

                _context.EntitlementAllocations.AddRange(allocations);
                await _context.SaveChangesAsync();
                createdCount = allocations.Count;

                _logger.LogInformation(
                    "Dev auto-allocated {Count} allocations for entity {EntityId} period {Year}/{Month} (P1={P1}, P2={P2}, P3={P3})",
                    createdCount, entityId, periodYear, periodMonth,
                    plan.Pass1Count, plan.Pass2Count, plan.Pass3Count);
            }

            var recheck = createdCount > 0
                ? await _salaryFileProcessor.RecheckPeriodAsync(periodYear, periodMonth, userId)
                : new SalaryRecheckResult();

            return new DevAutoAllocateApplyResultDto
            {
                CreatedAllocationsCount = createdCount,
                Pass1Count = plan.Pass1Count,
                Pass2Count = plan.Pass2Count,
                Pass3Count = plan.Pass3Count,
                UnmatchedCount = plan.UnmatchedCount,
                SkippedCount = plan.SkippedCount,
                Recheck = recheck,
                PlannedMatches = plan.PlannedMatches,
                SkippedItems = plan.SkippedItems
            };
        }

        private async Task<DevAutoAllocatePreviewDto> BuildPlanAsync(int periodYear, int periodMonth)
        {
            if (periodMonth < 1 || periodMonth > 12)
                throw new InvalidOperationException("חודש לא תקין");

            var monthStart = new DateOnly(periodYear, periodMonth, 1);
            var monthEnd = monthStart.AddMonths(1).AddDays(-1);

            // Load full Salary entities so encrypted NationalId is decrypted via value converter.
            var unallocatedSalaries = await _context.Salaries
                .AsNoTracking()
                .Where(s => s.PeriodYear == periodYear
                         && s.PeriodMonth == periodMonth
                         && s.MatchedPersonId != null
                         && s.MatchedAllocationId == null)
                .ToListAsync();

            var preview = new DevAutoAllocatePreviewDto
            {
                PeriodYear = periodYear,
                PeriodMonth = periodMonth,
                TotalUnallocatedPayments = unallocatedSalaries.Count
            };

            if (unallocatedSalaries.Count == 0)
                return preview;

            var personIds = unallocatedSalaries
                .Select(s => s.MatchedPersonId!.Value)
                .Distinct()
                .ToList();

            var personNames = await _context.PersonDetails
                .AsNoTracking()
                .Where(pd => pd.IsLastVersion && personIds.Contains(pd.PersonId))
                .Select(pd => new { pd.PersonId, pd.FirstName, pd.LastName })
                .ToDictionaryAsync(pd => pd.PersonId, pd => $"{pd.FirstName} {pd.LastName}".Trim());

            var mappings = await _context.SalaryDepartmentMappings
                .AsNoTracking()
                .Where(m => m.IsActive)
                .ToListAsync();

            var mapByDept = mappings
                .GroupBy(m => m.DepartmentId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().AssistantTypeId, StringComparer.Ordinal);

            var mappedTypeIds = unallocatedSalaries
                .Where(s => mapByDept.ContainsKey(s.DepartmentId))
                .Select(s => mapByDept[s.DepartmentId])
                .Distinct()
                .ToList();

            var assistantTypes = mappedTypeIds.Count == 0
                ? new Dictionary<int, AssistantType>()
                : await _sharedContext.AssistantTypes
                    .AsNoTracking()
                    .Where(t => mappedTypeIds.Contains(t.Id))
                    .ToDictionaryAsync(t => t.Id, t => t);

            // Build eligible payments per assistant type; record skipped rows.
            var paymentsByType = new Dictionary<int, List<PaymentCandidate>>();
            var skipped = new List<DevAutoAllocateSkippedItemDto>();

            foreach (var salary in unallocatedSalaries.OrderBy(s => s.Id))
            {
                var personId = salary.MatchedPersonId!.Value;
                var personName = personNames.GetValueOrDefault(personId) ?? string.Empty;

                if (!mapByDept.TryGetValue(salary.DepartmentId, out var assistantTypeId)
                    || !assistantTypes.TryGetValue(assistantTypeId, out var assistantType))
                {
                    skipped.Add(new DevAutoAllocateSkippedItemDto
                    {
                        SalaryId = salary.Id,
                        PersonId = personId,
                        NationalId = salary.NationalId,
                        PersonName = personName,
                        DepartmentId = salary.DepartmentId,
                        DepartmentName = salary.DepartmentName,
                        PaidPositionPercentage = salary.PositionPercentage,
                        ReasonCode = "unmapped_department",
                        ReasonMessage = $"מחלקה {salary.DepartmentId} לא ממופה לסוג סייעת"
                    });
                    continue;
                }

                if (salary.PositionPercentage <= 0m)
                {
                    skipped.Add(new DevAutoAllocateSkippedItemDto
                    {
                        SalaryId = salary.Id,
                        PersonId = personId,
                        NationalId = salary.NationalId,
                        PersonName = personName,
                        DepartmentId = salary.DepartmentId,
                        DepartmentName = salary.DepartmentName,
                        AssistantTypeId = assistantType.Id,
                        AssistantTypeName = assistantType.DisplayName,
                        PaidPositionPercentage = salary.PositionPercentage,
                        ReasonCode = "zero_position_percentage",
                        ReasonMessage = "אחוז משרה בשכר הוא 0 או שלילי"
                    });
                    continue;
                }

                var isPercentageBased = PositionTypeHelper.IsPercentage(assistantType.PositionType);
                var effectivePositionHours = ResolvePositionHours(assistantType);
                decimal demand;
                decimal? paidHours;

                if (isPercentageBased)
                {
                    demand = Round2(salary.PositionPercentage);
                    paidHours = Round2(salary.PositionPercentage / 100m * effectivePositionHours);
                }
                else
                {
                    var computedHours = Round2(salary.PositionPercentage / 100m * effectivePositionHours);
                    if (computedHours <= 0m)
                    {
                        skipped.Add(new DevAutoAllocateSkippedItemDto
                        {
                            SalaryId = salary.Id,
                            PersonId = personId,
                            NationalId = salary.NationalId,
                            PersonName = personName,
                            DepartmentId = salary.DepartmentId,
                            DepartmentName = salary.DepartmentName,
                            AssistantTypeId = assistantType.Id,
                            AssistantTypeName = assistantType.DisplayName,
                            PaidPositionPercentage = salary.PositionPercentage,
                            PaidHours = computedHours,
                            ReasonCode = "zero_position_percentage",
                            ReasonMessage = "שעות מחושבות מאחוז המשרה הן 0"
                        });
                        continue;
                    }

                    demand = computedHours;
                    paidHours = computedHours;
                }

                if (!paymentsByType.TryGetValue(assistantType.Id, out var list))
                {
                    list = new List<PaymentCandidate>();
                    paymentsByType[assistantType.Id] = list;
                }

                list.Add(new PaymentCandidate
                {
                    SalaryId = salary.Id,
                    PersonId = personId,
                    NationalId = salary.NationalId,
                    PersonName = personName,
                    DepartmentId = salary.DepartmentId,
                    DepartmentName = salary.DepartmentName,
                    AssistantTypeId = assistantType.Id,
                    AssistantTypeName = assistantType.DisplayName,
                    IsPercentageBased = isPercentageBased,
                    PaidPositionPercentage = salary.PositionPercentage,
                    PaidHours = paidHours,
                    Demand = demand
                });
            }

            preview.TotalEligiblePayments = paymentsByType.Values.Sum(l => l.Count);

            var activeTypeIds = paymentsByType.Keys.ToList();
            var candidateEntitlementsByType = activeTypeIds.Count == 0
                ? new Dictionary<int, List<EntitlementCandidate>>()
                : await LoadUnallocatedEntitlementsAsync(activeTypeIds, monthStart, monthEnd, assistantTypes);

            preview.TotalCandidateEntitlements = candidateEntitlementsByType.Values.Sum(l => l.Count);

            var plannedMatches = new List<DevAutoAllocateMatchItemDto>();
            var unmatchedCount = 0;
            var splitContext = await _splitService.LoadMatchContextAsync();

            foreach (var typeId in activeTypeIds.OrderBy(id => id))
            {
                var assistantType = assistantTypes[typeId];
                var payments = paymentsByType[typeId];
                var entitlements = candidateEntitlementsByType.GetValueOrDefault(typeId) ?? new List<EntitlementCandidate>();

                foreach (var split in splitContext.Splits)
                {
                    var splitPayments = payments
                        .Where(p => string.Equals(p.DepartmentId, split.DepartmentId, StringComparison.Ordinal))
                        .ToList();
                    if (splitPayments.Count == 0)
                        continue;

                    var splitEntitlements = entitlements
                        .Where(e => e.InstitutionId.HasValue && split.InstitutionIds.Contains(e.InstitutionId.Value))
                        .ToList();
                    var (splitMatches, splitUnmatched) = MatchTypeGroup(assistantType, splitPayments, splitEntitlements);
                    plannedMatches.AddRange(splitMatches);
                    unmatchedCount += splitUnmatched.Count;
                    skipped.AddRange(splitUnmatched);
                }

                var otherPayments = payments
                    .Where(p => !splitContext.IsSplitDepartment(p.DepartmentId))
                    .ToList();
                var otherEntitlements = entitlements
                    .Where(e => !e.InstitutionId.HasValue || !splitContext.SplitInstitutionIds.Contains(e.InstitutionId.Value))
                    .ToList();
                if (otherPayments.Count > 0)
                {
                    var (matches, unmatched) = MatchTypeGroup(assistantType, otherPayments, otherEntitlements);
                    plannedMatches.AddRange(matches);
                    unmatchedCount += unmatched.Count;
                    skipped.AddRange(unmatched);
                }
            }

            preview.PlannedMatches = plannedMatches
                .OrderBy(m => m.Pass)
                .ThenBy(m => m.AssistantTypeName)
                .ThenBy(m => m.PersonName)
                .ThenBy(m => m.SalaryId)
                .ToList();

            preview.Pass1Count = plannedMatches.Count(m => m.Pass == 1);
            preview.Pass2Count = plannedMatches.Count(m => m.Pass == 2);
            preview.Pass3Count = plannedMatches.Count(m => m.Pass == 3);
            preview.TotalPlannedAllocations = plannedMatches.Count;
            preview.UnmatchedCount = unmatchedCount;
            preview.SkippedCount = skipped.Count;
            preview.SkippedItems = skipped
                .OrderBy(s => s.ReasonCode)
                .ThenBy(s => s.PersonName)
                .ThenBy(s => s.SalaryId)
                .ToList();

            return preview;
        }

        private async Task<Dictionary<int, List<EntitlementCandidate>>> LoadUnallocatedEntitlementsAsync(
            List<int> assistantTypeIds,
            DateOnly monthStart,
            DateOnly monthEnd,
            Dictionary<int, AssistantType> assistantTypes)
        {
            var rawEntitlements = await _context.Entitlements
                .AsNoTracking()
                .Where(e => e.IsLastVersion
                         && !e.IsCancelled
                         && e.IsValid
                         && e.Hours > 0
                         && assistantTypeIds.Contains(e.AssistantTypeId)
                         && e.StartDate <= monthEnd
                         && e.EndDate >= monthStart)
                .ToListAsync();

            if (rawEntitlements.Count == 0)
                return new Dictionary<int, List<EntitlementCandidate>>();

            var masterIds = rawEntitlements
                .Select(e => e.MasterEntitlementId > 0 ? e.MasterEntitlementId : e.Id)
                .Distinct()
                .ToList();

            var allocatedMasters = await LoadAllocatedMasterIdsAsync(masterIds);

            var unallocated = rawEntitlements
                .Where(e =>
                {
                    var masterId = e.MasterEntitlementId > 0 ? e.MasterEntitlementId : e.Id;
                    return !allocatedMasters.Contains(masterId);
                })
                .ToList();

            if (unallocated.Count == 0)
                return new Dictionary<int, List<EntitlementCandidate>>();

            var institutionIds = unallocated
                .Where(e => e.InstitutionId.HasValue)
                .Select(e => e.InstitutionId!.Value)
                .Distinct()
                .ToList();
            var hebrewYearIds = unallocated
                .Select(e => e.HebrewYearId)
                .Distinct()
                .ToList();

            var yearRoster = institutionIds.Count == 0
                ? new List<InstitutionYearSettings>()
                : await _context.InstitutionYearSettings
                    .AsNoTracking()
                    .Where(s => institutionIds.Contains(s.InstitutionId)
                             && hebrewYearIds.Contains(s.HebrewYearId))
                    .ToListAsync();

            var schoolByYear = yearRoster
                .GroupBy(s => (s.HebrewYearId, s.InstitutionId))
                .ToDictionary(g => g.Key, g => g.First().Name);

            var masterSchools = institutionIds.Count == 0
                ? new Dictionary<int, string>()
                : await _context.Institutions
                    .AsNoTracking()
                    .Where(i => institutionIds.Contains(i.Id))
                    .ToDictionaryAsync(i => i.Id, i => i.Name);

            var result = new Dictionary<int, List<EntitlementCandidate>>();

            foreach (var ent in unallocated.OrderBy(e => e.Id))
            {
                if (!assistantTypes.TryGetValue(ent.AssistantTypeId, out var assistantType))
                    continue;

                var isPercentageBased = PositionTypeHelper.IsPercentage(assistantType.PositionType);
                decimal capacity;

                if (isPercentageBased)
                {
                    var pct = ent.PositionPercentage.HasValue
                        ? Round2(ent.PositionPercentage.Value * 100m)
                        : Round2(ent.Hours / ResolvePositionHours(assistantType) * 100m);

                    if (pct <= 0m)
                        continue;

                    capacity = Round2(pct);
                }
                else
                {
                    capacity = Round2(ent.Hours);
                }

                string? institutionName = null;
                if (ent.InstitutionId.HasValue)
                {
                    if (!schoolByYear.TryGetValue((ent.HebrewYearId, ent.InstitutionId.Value), out institutionName))
                        masterSchools.TryGetValue(ent.InstitutionId.Value, out institutionName);
                }

                var pupilName = !string.IsNullOrWhiteSpace(ent.PupilFirstName) || !string.IsNullOrWhiteSpace(ent.PupilLastName)
                    ? $"{ent.PupilFirstName} {ent.PupilLastName}".Trim()
                    : null;

                if (!result.TryGetValue(ent.AssistantTypeId, out var list))
                {
                    list = new List<EntitlementCandidate>();
                    result[ent.AssistantTypeId] = list;
                }

                list.Add(new EntitlementCandidate
                {
                    EntitlementId = ent.Id,
                    InstitutionId = ent.InstitutionId,
                    InstitutionName = institutionName,
                    ClassName = ent.ClassName,
                    PupilName = pupilName,
                    StartDate = ent.StartDate,
                    EndDate = ent.EndDate,
                    Hours = ent.Hours,
                    HoursUnit = ent.HoursUnit,
                    PositionPercentage = ent.PositionPercentage,
                    Capacity = capacity,
                    RemainingCapacity = capacity,
                    RemainingHours = ent.Hours
                });
            }

            return result;
        }

        private async Task<HashSet<int>> LoadAllocatedMasterIdsAsync(List<int> masterIds)
        {
            if (masterIds.Count == 0)
                return new HashSet<int>();

            var versionRows = await _context.Entitlements
                .AsNoTracking()
                .Where(e => masterIds.Contains(e.MasterEntitlementId) || masterIds.Contains(e.Id))
                .Select(e => new { e.Id, MasterId = e.MasterEntitlementId > 0 ? e.MasterEntitlementId : e.Id })
                .ToListAsync();

            var versionIds = versionRows.Select(v => v.Id).Distinct().ToList();
            if (versionIds.Count == 0)
                return new HashSet<int>();

            var allocatedVersionIds = await _context.EntitlementAllocations
                .AsNoTracking()
                .Where(a => a.IsActive && versionIds.Contains(a.EntitlementId))
                .Select(a => a.EntitlementId)
                .Distinct()
                .ToListAsync();

            if (allocatedVersionIds.Count == 0)
                return new HashSet<int>();

            var versionToMaster = versionRows
                .GroupBy(v => v.Id)
                .ToDictionary(g => g.Key, g => g.First().MasterId);

            var allocatedMasters = new HashSet<int>();
            foreach (var vid in allocatedVersionIds)
            {
                if (versionToMaster.TryGetValue(vid, out var masterId))
                    allocatedMasters.Add(masterId);
            }

            return allocatedMasters;
        }

        private static (List<DevAutoAllocateMatchItemDto> Matches, List<DevAutoAllocateSkippedItemDto> Unmatched)
            MatchTypeGroup(
                AssistantType assistantType,
                List<PaymentCandidate> payments,
                List<EntitlementCandidate> entitlements)
        {
            var isPercentageBased = PositionTypeHelper.IsPercentage(assistantType.PositionType);
            var exactTolerance = isPercentageBased ? PercentageExactTolerance : HoursExactTolerance;
            var matches = new List<DevAutoAllocateMatchItemDto>();

            // ─── Pass 1: 1-to-1 exact match (within tolerance) -> full entitlement ───
            var pass1Pairs = new List<(PaymentCandidate Payment, EntitlementCandidate Entitlement, decimal Diff)>();
            foreach (var p in payments)
            {
                foreach (var e in entitlements)
                {
                    var diff = Math.Abs(p.Demand - e.Capacity);
                    if (diff <= exactTolerance)
                        pass1Pairs.Add((p, e, diff));
                }
            }

            foreach (var (p, e, _) in pass1Pairs
                .OrderBy(x => x.Diff)
                .ThenByDescending(x => x.Entitlement.Capacity)
                .ThenBy(x => x.Payment.SalaryId)
                .ThenBy(x => x.Entitlement.EntitlementId))
            {
                if (p.Matched || e.Consumed)
                    continue;

                p.Matched = true;
                e.Consumed = true;
                e.RemainingCapacity = 0m;
                e.RemainingHours = 0m;
                e.AssignedPersonIds.Add(p.PersonId);

                matches.Add(CreateMatchDto(1, "התאמה 1-1", p, e, e.Hours));
            }

            // ─── Pass 2: Underallocate assistant (paid > entitlement, closest fit) -> full entitlement ───
            var remainingPayments = payments.Where(p => !p.Matched).ToList();
            var remainingEntitlements = entitlements.Where(e => !e.Consumed).ToList();

            var pass2Pairs = new List<(PaymentCandidate Payment, EntitlementCandidate Entitlement, decimal Gap)>();
            foreach (var p in remainingPayments)
            {
                foreach (var e in remainingEntitlements)
                {
                    if (p.Demand > e.Capacity)
                        pass2Pairs.Add((p, e, p.Demand - e.Capacity));
                }
            }

            foreach (var (p, e, _) in pass2Pairs
                .OrderBy(x => x.Gap)
                .ThenByDescending(x => x.Entitlement.Capacity)
                .ThenBy(x => x.Payment.SalaryId)
                .ThenBy(x => x.Entitlement.EntitlementId))
            {
                if (p.Matched || e.Consumed)
                    continue;

                p.Matched = true;
                e.Consumed = true;
                e.RemainingCapacity = 0m;
                e.RemainingHours = 0m;
                e.AssignedPersonIds.Add(p.PersonId);

                matches.Add(CreateMatchDto(2, "שיבוץ חסר (משרה > זכאות)", p, e, e.Hours));
            }

            // ─── Pass 3: Multi-assistant packing on remaining entitlements (paid <= remaining) ───
            var pass3Payments = payments
                .Where(p => !p.Matched)
                .OrderByDescending(p => p.Demand)
                .ThenBy(p => p.SalaryId)
                .ToList();

            var pass3Entitlements = entitlements.Where(e => !e.Consumed).ToList();

            foreach (var p in pass3Payments)
            {
                var best = pass3Entitlements
                    .Where(e => !e.Consumed
                             && e.RemainingHours > 0m
                             && e.RemainingCapacity + FitEpsilon >= p.Demand
                             && !e.AssignedPersonIds.Contains(p.PersonId))
                    .OrderBy(e => Math.Max(0m, e.RemainingCapacity - p.Demand))
                    .ThenBy(e => e.AssignedPersonIds.Count > 0 ? 0 : 1)
                    .ThenBy(e => e.EntitlementId)
                    .FirstOrDefault();

                if (best == null)
                    continue;

                var fillsEntitlement = Math.Abs(best.RemainingCapacity - p.Demand) <= FitEpsilon;
                decimal allocatedHours;

                if (fillsEntitlement)
                {
                    allocatedHours = best.RemainingHours;
                }
                else if (isPercentageBased)
                {
                    var rawHours = Round2(ResolvePositionHours(assistantType) * p.Demand / 100m);
                    allocatedHours = Math.Min(best.RemainingHours, rawHours);
                }
                else
                {
                    allocatedHours = Math.Min(best.RemainingHours, p.Demand);
                }

                if (allocatedHours <= 0m)
                    continue;

                p.Matched = true;
                best.AssignedPersonIds.Add(p.PersonId);
                best.RemainingCapacity = Math.Max(0m, Round2(best.RemainingCapacity - p.Demand));
                best.RemainingHours = Math.Max(0m, Round2(best.RemainingHours - allocatedHours));

                if (fillsEntitlement || best.RemainingCapacity <= FitEpsilon || best.RemainingHours <= FitEpsilon)
                    best.Consumed = true;

                matches.Add(CreateMatchDto(3, "איחוד סייעות בזכאות", p, best, allocatedHours));
            }

            var unmatched = payments
                .Where(p => !p.Matched)
                .Select(p => new DevAutoAllocateSkippedItemDto
                {
                    SalaryId = p.SalaryId,
                    PersonId = p.PersonId,
                    NationalId = p.NationalId,
                    PersonName = p.PersonName,
                    DepartmentId = p.DepartmentId,
                    DepartmentName = p.DepartmentName,
                    AssistantTypeId = p.AssistantTypeId,
                    AssistantTypeName = p.AssistantTypeName,
                    PaidPositionPercentage = p.PaidPositionPercentage,
                    PaidHours = p.PaidHours,
                    ReasonCode = "no_available_entitlement",
                    ReasonMessage = "לא נמצאה זכאות פנויה מתאימה לתקופה"
                })
                .ToList();

            return (matches, unmatched);
        }

        private static DevAutoAllocateMatchItemDto CreateMatchDto(
            int pass,
            string passLabel,
            PaymentCandidate payment,
            EntitlementCandidate entitlement,
            decimal allocatedHours)
        {
            return new DevAutoAllocateMatchItemDto
            {
                Pass = pass,
                PassLabel = passLabel,
                SalaryId = payment.SalaryId,
                PersonId = payment.PersonId,
                NationalId = payment.NationalId,
                PersonName = payment.PersonName,
                DepartmentId = payment.DepartmentId,
                DepartmentName = payment.DepartmentName,
                AssistantTypeId = payment.AssistantTypeId,
                AssistantTypeName = payment.AssistantTypeName,
                IsPercentageBased = payment.IsPercentageBased,
                PaidPositionPercentage = payment.PaidPositionPercentage,
                PaidHours = payment.PaidHours,
                EntitlementId = entitlement.EntitlementId,
                InstitutionName = entitlement.InstitutionName,
                ClassName = entitlement.ClassName,
                PupilName = entitlement.PupilName,
                EntitlementStartDate = entitlement.StartDate,
                EntitlementEndDate = entitlement.EndDate,
                EntitlementHours = entitlement.Hours,
                EntitlementHoursUnit = entitlement.HoursUnit,
                EntitlementPositionPercentage = entitlement.PositionPercentage.HasValue
                    ? Round2(entitlement.PositionPercentage.Value * 100m)
                    : null,
                AllocatedHours = allocatedHours
            };
        }

        private static decimal ResolvePositionHours(AssistantType type)
            => type.PositionHours is > 0 ? type.PositionHours.Value : DefaultPositionHours;

        private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private sealed class PaymentCandidate
        {
            public int SalaryId { get; init; }
            public int PersonId { get; init; }
            public string NationalId { get; init; } = string.Empty;
            public string PersonName { get; init; } = string.Empty;
            public string DepartmentId { get; init; } = string.Empty;
            public string? DepartmentName { get; init; }
            public int AssistantTypeId { get; init; }
            public string AssistantTypeName { get; init; } = string.Empty;
            public bool IsPercentageBased { get; init; }
            public decimal PaidPositionPercentage { get; init; }
            public decimal? PaidHours { get; init; }
            public decimal Demand { get; init; }
            public bool Matched { get; set; }
        }

        private sealed class EntitlementCandidate
        {
            public int EntitlementId { get; init; }
            public int? InstitutionId { get; init; }
            public string? InstitutionName { get; init; }
            public string? ClassName { get; init; }
            public string? PupilName { get; init; }
            public DateOnly StartDate { get; init; }
            public DateOnly EndDate { get; init; }
            public decimal Hours { get; init; }
            public string HoursUnit { get; init; } = HoursUnits.Weekly;
            public decimal? PositionPercentage { get; init; }
            public decimal Capacity { get; init; }
            public decimal RemainingCapacity { get; set; }
            public decimal RemainingHours { get; set; }
            public bool Consumed { get; set; }
            public HashSet<int> AssignedPersonIds { get; } = new();
        }
    }
}
