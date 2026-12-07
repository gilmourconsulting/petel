using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Services.Ai
{
    /// <summary>
    /// Read-only, tenant-scoped queries exposed as AI tools. Results are JSON for the model.
    /// </summary>
    public class AiDomainQueryService
    {
        private const int MaxRows = 50;

        private static readonly string[] KindergartenTeacherTypeNames =
        [
            "kindergarden_teacher",
            "kindergarden_main",
            "kindergarden_help",
            "kindergarden_second_help"
        ];

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        };

        private readonly AssistDbContext _context;
        private readonly SharedDbContext _shared;

        public AiDomainQueryService(AssistDbContext context, SharedDbContext shared)
        {
            _context = context;
            _shared = shared;
        }

        /// <summary>
        /// People paid in the given calendar month with no matched allocation.
        /// When <paramref name="kindergartenTeachersOnly"/> is true, limit to departments
        /// mapped to kindergarten-teacher assistant types.
        /// </summary>
        public async Task<string> FindPaidWithoutAllocationAsync(
            int year,
            int month,
            bool kindergartenTeachersOnly = true,
            CancellationToken cancellationToken = default)
        {
            if (month < 1 || month > 12)
                return JsonSerializer.Serialize(new { error = "חודש לא תקין (1-12)" }, JsonOptions);

            var query = _context.Salaries.AsNoTracking()
                .Where(s => s.PeriodYear == year
                         && s.PeriodMonth == month
                         && s.MatchedPersonId != null
                         && s.MatchedAllocationId == null);

            if (kindergartenTeachersOnly)
            {
                var kgTypeIds = await _shared.AssistantTypes.AsNoTracking()
                    .Where(t => t.IsActive && KindergartenTeacherTypeNames.Contains(t.Name))
                    .Select(t => t.Id)
                    .ToListAsync(cancellationToken);

                if (kgTypeIds.Count == 0)
                {
                    return JsonSerializer.Serialize(new
                    {
                        year,
                        month,
                        kindergartenTeachersOnly,
                        message = "לא נמצאו סוגי סייעת של גננות במערכת",
                        count = 0,
                        items = Array.Empty<object>()
                    }, JsonOptions);
                }

                var deptIds = await _context.SalaryDepartmentMappings.AsNoTracking()
                    .Where(m => m.IsActive && kgTypeIds.Contains(m.AssistantTypeId))
                    .Select(m => m.DepartmentId)
                    .ToListAsync(cancellationToken);

                var extraDeptIds = await (
                    from mt in _context.SalaryDepartmentMappingTypes.AsNoTracking()
                    join m in _context.SalaryDepartmentMappings.AsNoTracking()
                        on mt.SalaryDepartmentMappingId equals m.Id
                    where m.IsActive && kgTypeIds.Contains(mt.AssistantTypeId)
                    select m.DepartmentId
                ).ToListAsync(cancellationToken);

                var allDeptIds = deptIds.Concat(extraDeptIds).Distinct().ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (allDeptIds.Count == 0)
                {
                    return JsonSerializer.Serialize(new
                    {
                        year,
                        month,
                        kindergartenTeachersOnly,
                        message = "אין מיפוי מחלקות שכר לסוגי גננות — לא ניתן לסנן גננות",
                        count = 0,
                        items = Array.Empty<object>()
                    }, JsonOptions);
                }

                query = query.Where(s => allDeptIds.Contains(s.DepartmentId));
            }

            var rows = await query
                .OrderBy(s => s.DepartmentId)
                .Take(MaxRows)
                .Select(s => new
                {
                    s.Id,
                    s.DepartmentId,
                    s.DepartmentName,
                    s.TotalSalary,
                    s.PositionPercentage,
                    PersonId = s.MatchedPersonId,
                    PersonName = s.MatchedPerson != null
                        ? s.MatchedPerson.Details
                            .Where(d => d.IsLastVersion)
                            .Select(d => (d.FirstName + " " + d.LastName).Trim())
                            .FirstOrDefault()
                        : null
                })
                .ToListAsync(cancellationToken);

            var totalCount = await query.CountAsync(cancellationToken);

            return JsonSerializer.Serialize(new
            {
                year,
                month,
                kindergartenTeachersOnly,
                count = totalCount,
                truncated = totalCount > MaxRows,
                items = rows
            }, JsonOptions);
        }

        /// <summary>
        /// Departments (payroll codes) with the largest salary-vs-budget deficit for the
        /// latest comparison period available in the current Gregorian year (YTD sum).
        /// </summary>
        public async Task<string> DepartmentBudgetDeficitAsync(CancellationToken cancellationToken = default)
        {
            var today = DateTime.Today;
            var calendarYear = today.Year;

            var comparisons = await _context.YearlyBudgetComparisons.AsNoTracking()
                .Where(c => c.PeriodYear == calendarYear
                         && c.PeriodMonth >= 1
                         && c.PeriodMonth <= today.Month
                         && c.AssistantTypeId != null)
                .Select(c => new
                {
                    AssistantTypeId = c.AssistantTypeId!.Value,
                    c.PeriodYear,
                    c.PeriodMonth,
                    c.BudgetAmount,
                    c.SalaryAmount
                })
                .ToListAsync(cancellationToken);

            if (comparisons.Count == 0)
            {
                // Fall back to latest available comparison month overall
                var latest = await _context.YearlyBudgetComparisons.AsNoTracking()
                    .OrderByDescending(c => c.PeriodYear)
                    .ThenByDescending(c => c.PeriodMonth)
                    .Select(c => new { c.PeriodYear, c.PeriodMonth })
                    .FirstOrDefaultAsync(cancellationToken);

                if (latest == null)
                {
                    return JsonSerializer.Serialize(new
                    {
                        message = "אין נתוני השוואת תקציב מול שכר",
                        departments = Array.Empty<object>()
                    }, JsonOptions);
                }

                comparisons = await _context.YearlyBudgetComparisons.AsNoTracking()
                    .Where(c => c.PeriodYear == latest.PeriodYear
                             && c.PeriodMonth == latest.PeriodMonth
                             && c.AssistantTypeId != null)
                    .Select(c => new
                    {
                        AssistantTypeId = c.AssistantTypeId!.Value,
                        c.PeriodYear,
                        c.PeriodMonth,
                        c.BudgetAmount,
                        c.SalaryAmount
                    })
                    .ToListAsync(cancellationToken);

                calendarYear = latest.PeriodYear;
            }

            var byType = comparisons
                .GroupBy(c => c.AssistantTypeId)
                .Select(g => new
                {
                    AssistantTypeId = g.Key,
                    BudgetAmount = g.Sum(x => x.BudgetAmount),
                    SalaryAmount = g.Sum(x => x.SalaryAmount),
                    Variance = g.Sum(x => x.SalaryAmount) - g.Sum(x => x.BudgetAmount)
                })
                .ToList();

            var typeNames = await _shared.AssistantTypes.AsNoTracking()
                .ToDictionaryAsync(t => t.Id, t => t.DisplayName, cancellationToken);

            var mappings = await _context.SalaryDepartmentMappings.AsNoTracking()
                .Where(m => m.IsActive)
                .Select(m => new { m.DepartmentId, m.DepartmentName, m.AssistantTypeId, m.Id })
                .ToListAsync(cancellationToken);

            var extras = await _context.SalaryDepartmentMappingTypes.AsNoTracking()
                .Select(t => new { t.SalaryDepartmentMappingId, t.AssistantTypeId })
                .ToListAsync(cancellationToken);

            var mappingById = mappings.ToDictionary(m => m.Id);
            var typeToDepts = new Dictionary<int, List<(string DeptId, string? DeptName)>>();

            void AddDept(int typeId, string deptId, string? deptName)
            {
                if (!typeToDepts.TryGetValue(typeId, out var list))
                {
                    list = new List<(string, string?)>();
                    typeToDepts[typeId] = list;
                }

                if (!list.Any(x => x.DeptId.Equals(deptId, StringComparison.OrdinalIgnoreCase)))
                    list.Add((deptId, deptName));
            }

            foreach (var m in mappings)
                AddDept(m.AssistantTypeId, m.DepartmentId, m.DepartmentName);

            foreach (var e in extras)
            {
                if (mappingById.TryGetValue(e.SalaryDepartmentMappingId, out var m))
                    AddDept(e.AssistantTypeId, m.DepartmentId, m.DepartmentName);
            }

            var deptAgg = new Dictionary<string, DeptDeficitRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in byType)
            {
                if (!typeToDepts.TryGetValue(row.AssistantTypeId, out var depts) || depts.Count == 0)
                {
                    var key = $"type:{row.AssistantTypeId}";
                    if (!deptAgg.TryGetValue(key, out var existing))
                    {
                        existing = new DeptDeficitRow
                        {
                            DepartmentId = null,
                            DepartmentName = typeNames.GetValueOrDefault(row.AssistantTypeId) ?? $"סוג {row.AssistantTypeId}",
                            AssistantTypeNames = new List<string>()
                        };
                        deptAgg[key] = existing;
                    }

                    existing.BudgetAmount += row.BudgetAmount;
                    existing.SalaryAmount += row.SalaryAmount;
                    existing.Variance += row.Variance;
                    var tn = typeNames.GetValueOrDefault(row.AssistantTypeId);
                    if (!string.IsNullOrEmpty(tn) && !existing.AssistantTypeNames.Contains(tn))
                        existing.AssistantTypeNames.Add(tn);
                    continue;
                }

                // Attribute full type variance to each mapped department when one type maps to one dept;
                // if multiple depts share a type, split evenly so we still surface department grain.
                var share = depts.Count;
                foreach (var (deptId, deptName) in depts)
                {
                    if (!deptAgg.TryGetValue(deptId, out var existing))
                    {
                        existing = new DeptDeficitRow
                        {
                            DepartmentId = deptId,
                            DepartmentName = deptName,
                            AssistantTypeNames = new List<string>()
                        };
                        deptAgg[deptId] = existing;
                    }

                    existing.BudgetAmount += row.BudgetAmount / share;
                    existing.SalaryAmount += row.SalaryAmount / share;
                    existing.Variance += row.Variance / share;
                    var tn = typeNames.GetValueOrDefault(row.AssistantTypeId);
                    if (!string.IsNullOrEmpty(tn) && !existing.AssistantTypeNames.Contains(tn))
                        existing.AssistantTypeNames.Add(tn);
                }
            }

            var ranked = deptAgg.Values
                .OrderBy(d => d.Variance) // most negative first = largest deficit
                .Take(MaxRows)
                .Select(d => new
                {
                    d.DepartmentId,
                    d.DepartmentName,
                    assistantTypes = d.AssistantTypeNames,
                    budgetAmount = Math.Round(d.BudgetAmount, 2),
                    salaryAmount = Math.Round(d.SalaryAmount, 2),
                    variance = Math.Round(d.Variance, 2),
                    inDeficit = d.Variance > 0
                })
                .ToList();

            var worst = ranked.FirstOrDefault(r => r.inDeficit) ?? ranked.FirstOrDefault();

            return JsonSerializer.Serialize(new
            {
                asOf = today.ToString("yyyy-MM-dd"),
                calendarYear,
                note = "גרעון = שכר בפועל גבוה מהתקציב (variance חיובי). מחלקה = מיפוי מחלקת שכר.",
                worstDepartment = worst,
                departments = ranked
            }, JsonOptions);
        }

        /// <summary>
        /// Kindergarten institutions with no Meitar MUCARIM rows for the given calendar month
        /// (no payment/recognition signal for that institution code).
        /// </summary>
        public async Task<string> InstitutionsWithoutPaymentAsync(
            int year,
            int month,
            CancellationToken cancellationToken = default)
        {
            if (month < 1 || month > 12)
                return JsonSerializer.Serialize(new { error = "חודש לא תקין (1-12)" }, JsonOptions);

            var kindergartens = await _context.Institutions.AsNoTracking()
                .Where(i => i.IsActive
                         && !i.IsExternal
                         && i.InstitutionType == InstitutionTypes.Kindergarten)
                .Select(i => new { i.Id, i.Name, i.Symbol })
                .ToListAsync(cancellationToken);

            var paidSymbols = await _context.MeitarMucarim.AsNoTracking()
                .Where(m => m.PeriodYear == year
                         && m.PeriodMonth == month
                         && m.InstitutionCode != null
                         && m.InstitutionCode != "")
                .Select(m => m.InstitutionCode!)
                .Distinct()
                .ToListAsync(cancellationToken);

            var paidSet = paidSymbols.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var meitarRowCount = await _context.MeitarMucarim.AsNoTracking()
                .CountAsync(m => m.PeriodYear == year && m.PeriodMonth == month, cancellationToken);

            var unpaid = kindergartens
                .Where(k => string.IsNullOrWhiteSpace(k.Symbol) || !paidSet.Contains(k.Symbol))
                .OrderBy(k => k.Name)
                .Take(MaxRows)
                .Select(k => new { k.Id, k.Name, symbol = k.Symbol })
                .ToList();

            var unpaidCount = kindergartens.Count(k =>
                string.IsNullOrWhiteSpace(k.Symbol) || !paidSet.Contains(k.Symbol!));

            return JsonSerializer.Serialize(new
            {
                year,
                month,
                meitarMucarimRowCount = meitarRowCount,
                kindergartenCount = kindergartens.Count,
                unpaidCount,
                truncated = unpaidCount > MaxRows,
                message = meitarRowCount == 0
                    ? "אין נתוני מיתר (מוכרים) לחודש זה — ייתכן שטרם בוצע שליפה"
                    : null,
                items = unpaid
            }, JsonOptions);
        }

        private sealed class DeptDeficitRow
        {
            public string? DepartmentId { get; set; }
            public string? DepartmentName { get; set; }
            public List<string> AssistantTypeNames { get; set; } = new();
            public decimal BudgetAmount { get; set; }
            public decimal SalaryAmount { get; set; }
            public decimal Variance { get; set; }
        }
    }
}
