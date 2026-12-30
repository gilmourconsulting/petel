using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Services
{
    public class ClassAssistantEntitlementFileProcessor
    {
        private const string TypeClassHelp = "class_help";
        private const string InstituteHeaderSymbol = "סמל מוסד";
        private const string ClassHeaderGrade = "שכבה";

        /// <summary>
        /// Excel סוג כיתה wording → characterization foreign/id code from MoE table.
        /// </summary>
        private static readonly Dictionary<string, int> ClassificationAliases = new(StringComparer.Ordinal)
        {
            [NormalizeName("הפרעות התנהגותיות/רגשיות קשות")] = 17,
            [NormalizeName("הפרעות התנהגות/רגשיות")] = 17,
            [NormalizeName("רצף האוטיזם")] = 21,
            [NormalizeName("הפרעות נפשיות קשות (ח\"נ)")] = 28,
            [NormalizeName("הפרעות נפשיות קשות")] = 28,
            [NormalizeName("ליקויי למידה ר\"ב")] = 20,
            [NormalizeName("ליקויי למידה רב")] = 20,
            [NormalizeName("מוגבלות בשמיעה/חירשות")] = 11,
            [NormalizeName("מוגבלות בראייה/עיוורון")] = 12,
            [NormalizeName("מוגבלות שכלית בינונית")] = 15,
            [NormalizeName("מוגבלות שכלית קלה")] = 16,
            [NormalizeName("סי.פי ונכויות פיזיות קשות")] = 19,
            [NormalizeName("משכל גבולי ר\"ב")] = 23,
            [NormalizeName("מעוכבי התפתחות")] = 29,
            [NormalizeName("מעוכבי שפה")] = 30,
        };

        private readonly AssistDbContext _context;
        private readonly SharedDbContext _sharedContext;
        private readonly EntitlementService _entitlementService;
        private readonly ILogger<ClassAssistantEntitlementFileProcessor> _logger;

        public ClassAssistantEntitlementFileProcessor(
            AssistDbContext context,
            SharedDbContext sharedContext,
            EntitlementService entitlementService,
            ILogger<ClassAssistantEntitlementFileProcessor> logger)
        {
            _context = context;
            _sharedContext = sharedContext;
            _entitlementService = entitlementService;
            _logger = logger;
        }

        public async Task<ClassAssistantFilePreviewResult> PreviewAsync(IFormFile file, int yearId)
        {
            await RequireYearAsync(yearId);
            var parsed = ParseAndExpand(file);
            var classifications = await _sharedContext.ClassClassifications.AsNoTracking()
                .Where(c => c.IsActive)
                .ToListAsync();
            var rates = await LoadRatesAsync(yearId);
            var institutions = await LoadInstitutionsBySymbolAsync(yearId);

            var parseErrors = new List<string>();
            var institutes = new Dictionary<string, ClassAssistantPreviewInstitute>(StringComparer.Ordinal);
            var sample = new List<ClassAssistantExpandedRow>();
            var expandedOk = 0;

            foreach (var row in parsed)
            {
                if (row.ParseError)
                {
                    parseErrors.Add($"שורה {row.SourceRowNumber}: {row.ParseErrorMessage}");
                    continue;
                }

                var symbol = NormalizeSymbol(row.InstitutionSymbol);
                if (!institutes.TryGetValue(symbol, out var instituteSummary))
                {
                    instituteSummary = new ClassAssistantPreviewInstitute
                    {
                        Symbol = symbol,
                        Name = row.InstitutionName
                    };
                    institutes[symbol] = instituteSummary;
                }

                var resolved = ResolveRow(row, classifications, institutions, rates);
                if (resolved.ParseError)
                {
                    parseErrors.Add($"שורה {resolved.SourceRowNumber} ({resolved.ClassName}): {resolved.ParseErrorMessage}");
                    continue;
                }

                expandedOk++;
                if (sample.Count < 40)
                    sample.Add(resolved);
            }

            RecalcInstituteSummaries(parsed, institutes);

            return new ClassAssistantFilePreviewResult
            {
                InstituteCount = institutes.Count,
                ClassRowCount = institutes.Values.Sum(i => i.ClassRowCount),
                ExpandedEntitlementCount = expandedOk,
                Institutes = institutes.Values.OrderBy(i => i.Symbol).ToList(),
                SampleRows = sample,
                ParseErrors = parseErrors.Take(100).ToList()
            };
        }

        public async Task<ClassAssistantFileProcessingResult> ProcessUploadAsync(
            int entityId,
            int? userId,
            int yearId,
            string? fileName,
            IFormFile file)
        {
            await using var shareBatch = _entitlementService.BeginShareMatchBatch();

            var year = await RequireYearAsync(yearId);

            var classHelp = await _sharedContext.AssistantTypes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Name == TypeClassHelp && t.IsActive)
                ?? throw new InvalidOperationException("סוג סייעת כיתתית לא נמצא");

            var classifications = await _sharedContext.ClassClassifications.AsNoTracking()
                .Where(c => c.IsActive)
                .ToListAsync();
            var rates = await LoadRatesAsync(yearId);
            var institutions = await LoadInstitutionsBySymbolAsync(yearId);

            var existing = await _context.Entitlements
                .Where(e => e.HebrewYearId == yearId && e.IsLastVersion && !e.IsCancelled)
                .Where(e => e.AssistantTypeId == classHelp.Id)
                .ToListAsync();

            var existingByKey = existing
                .GroupBy(e => BuildLookupKey(e.AssistantTypeId, e.InstitutionId, e.SourceInstitutionSymbol, e.ClassName))
                .ToDictionary(g => g.Key, g => g.First());

            var now = DateTime.UtcNow;
            var process = new EntitlementUploadProcess
            {
                EntityId = entityId,
                HebrewYearId = yearId,
                FileName = fileName,
                CreatedAt = now,
                UserId = userId,
                UpdatedAt = now,
                UpdateUser = userId
            };
            _context.EntitlementUploadProcesses.Add(process);
            await _context.SaveChangesAsync();

            var result = new ClassAssistantFileProcessingResult { ProcessId = process.Id };
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            var parsed = ParseAndExpand(file);

            foreach (var raw in parsed)
            {
                try
                {
                    if (raw.ParseError)
                    {
                        result.Errors++;
                        result.ErrorList.Add($"שורה {raw.SourceRowNumber}: {raw.ParseErrorMessage}");
                        continue;
                    }

                    var row = ResolveRow(raw, classifications, institutions, rates);
                    if (row.ParseError)
                    {
                        result.Errors++;
                        result.ErrorList.Add($"שורה {row.SourceRowNumber} ({row.ClassName}): {row.ParseErrorMessage}");
                        continue;
                    }

                    var symbol = NormalizeSymbol(row.InstitutionSymbol);
                    institutions.TryGetValue(symbol, out var institution);
                    var institutionId = institution!.InstitutionId;

                    var validity = new EntitlementUploadValidity
                    {
                        SourceInstitutionSymbol = symbol,
                        SourceInstitutionName = institution.Name
                    };

                    var key = BuildLookupKey(classHelp.Id, institutionId, symbol, row.ClassName);
                    var unmatchedKey = BuildUnmatchedKey(classHelp.Id, symbol, row.ClassName);
                    seenKeys.Add(key);
                    seenKeys.Add(unmatchedKey);

                    existingByKey.TryGetValue(key, out var current);
                    if (current == null)
                        existingByKey.TryGetValue(unmatchedKey, out current);

                    var participation = row.MinistryParticipationPct!.Value;
                    var classificationId = row.ClassClassificationId;

                    if (current != null)
                    {
                        var exact =
                            current.Hours == row.WeeklyHours &&
                            current.HoursUnit == HoursUnits.Weekly &&
                            current.MinistryParticipationPct == participation &&
                            current.ClassClassificationId == classificationId &&
                            current.InstitutionId == institutionId &&
                            current.IsValid == validity.IsValid &&
                            string.Equals(current.InvalidReasons, validity.ReasonsCsv, StringComparison.Ordinal);

                        if (exact)
                        {
                            result.Skipped++;
                            continue;
                        }

                        await _entitlementService.ApplyUploadVersionAsync(
                            userId,
                            current.Id,
                            row.WeeklyHours,
                            HoursUnits.Weekly,
                            participation,
                            classificationId,
                            institutionId,
                            validity);

                        var refreshed = await _context.Entitlements
                            .FirstAsync(e => e.MasterEntitlementId == current.MasterEntitlementId && e.IsLastVersion);
                        existingByKey.Remove(unmatchedKey);
                        existingByKey[key] = refreshed;
                        result.Versioned++;
                        continue;
                    }

                    var createdId = await _entitlementService.CreateEntitlementAsync(
                        entityId,
                        userId,
                        new CreateEntitlementRequest
                        {
                            HebrewYearId = yearId,
                            AssistantTypeId = classHelp.Id,
                            StartDate = year.StartDate,
                            EndDate = year.EndDate,
                            Hours = row.WeeklyHours,
                            HoursUnit = HoursUnits.Weekly,
                            MinistryParticipationPct = participation,
                            InstitutionId = institutionId,
                            ClassName = row.ClassName,
                            ClassClassificationId = classificationId
                        },
                        validity);

                    var created = await _context.Entitlements.FirstAsync(e => e.Id == createdId);
                    existingByKey[key] = created;
                    result.Created++;
                }
                catch (Exception ex)
                {
                    result.Errors++;
                    result.ErrorList.Add($"שורה {raw.SourceRowNumber}: {ex.Message}");
                    _logger.LogWarning(ex, "Class assistant entitlement upload row {Row} failed", raw.SourceRowNumber);
                }
            }

            var orphanCandidates = await _context.Entitlements
                .AsNoTracking()
                .Include(e => e.Institution)
                .Where(e => e.HebrewYearId == yearId && e.IsLastVersion && !e.IsCancelled)
                .Where(e => e.AssistantTypeId == classHelp.Id)
                .ToListAsync();

            foreach (var entitlement in orphanCandidates)
            {
                var key = BuildLookupKey(
                    entitlement.AssistantTypeId,
                    entitlement.InstitutionId,
                    entitlement.SourceInstitutionSymbol,
                    entitlement.ClassName);
                if (seenKeys.Contains(key))
                    continue;

                result.Orphans.Add(new EntitlementOrphanDto
                {
                    Id = entitlement.Id,
                    InstitutionName = entitlement.Institution?.Name ?? string.Empty,
                    AssistantTypeName = classHelp.DisplayName,
                    ClassName = entitlement.ClassName,
                    Hours = entitlement.Hours,
                    HoursUnit = entitlement.HoursUnit,
                    MinistryParticipationPct = entitlement.MinistryParticipationPct
                });
            }

            process.CreatedCount = result.Created;
            process.VersionedCount = result.Versioned;
            process.SkippedCount = result.Skipped;
            process.ErrorCount = result.Errors;
            process.UpdatedAt = DateTime.UtcNow;
            process.UpdateUser = userId;
            await _context.SaveChangesAsync();

            return result;
        }

        public async Task<int> CancelOrphansAsync(int? userId, int yearId, List<int> entitlementIds)
        {
            await using var shareBatch = _entitlementService.BeginShareMatchBatch();

            if (entitlementIds.Count == 0)
                return 0;

            var classHelp = await _sharedContext.AssistantTypes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Name == TypeClassHelp)
                ?? throw new InvalidOperationException("סוג סייעת כיתתית לא נמצא");

            var ids = entitlementIds.Distinct().ToList();
            var entitlements = await _context.Entitlements.AsNoTracking()
                .Where(e => ids.Contains(e.Id)
                            && e.HebrewYearId == yearId
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && e.AssistantTypeId == classHelp.Id)
                .Select(e => e.Id)
                .ToListAsync();

            var cancelled = 0;
            foreach (var id in entitlements)
            {
                await _entitlementService.DeactivateEntitlementAsync(userId, id);
                cancelled++;
            }

            return cancelled;
        }

        public List<ClassAssistantExpandedRow> ParseAndExpand(IFormFile file)
        {
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext is not (".xls" or ".xlsx"))
                throw new InvalidOperationException("פורמט קובץ לא נתמך. יש להשתמש ב-XLS או XLSX");

            using var stream = file.OpenReadStream();
            using var workbook = new XLWorkbook(stream);
            var worksheet = workbook.Worksheets.FirstOrDefault()
                ?? throw new InvalidOperationException("הקובץ אינו מכיל גיליונות");

            var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 0;
            if (lastRow < 2)
                throw new InvalidOperationException("הקובץ ריק או חסר נתונים");

            var firstA = CellText(worksheet.Cell(1, 1));
            if (!string.Equals(firstA, InstituteHeaderSymbol, StringComparison.Ordinal))
                throw new InvalidOperationException($"שורה 1 חייבת להתחיל ב-{InstituteHeaderSymbol}");

            var expanded = new List<ClassAssistantExpandedRow>();
            string? currentSymbol = null;
            string? currentName = null;
            var awaitingClassHeader = false;
            var gradeCounters = new Dictionary<string, int>(StringComparer.Ordinal);

            for (var r = 2; r <= lastRow; r++)
            {
                var a = CellText(worksheet.Cell(r, 1));
                var b = CellText(worksheet.Cell(r, 2));
                var c = CellText(worksheet.Cell(r, 3));
                var d = CellText(worksheet.Cell(r, 4));

                if (string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b) &&
                    string.IsNullOrWhiteSpace(c) && string.IsNullOrWhiteSpace(d))
                    continue;

                if (string.Equals(a, ClassHeaderGrade, StringComparison.Ordinal))
                {
                    if (currentSymbol == null)
                    {
                        expanded.Add(ErrorRow(r, "כותרת שכבה לפני פרטי מוסד"));
                        continue;
                    }

                    awaitingClassHeader = false;
                    continue;
                }

                if (TryParseSymbol(a, out var symbol))
                {
                    currentSymbol = symbol;
                    currentName = b;
                    awaitingClassHeader = true;
                    gradeCounters = new Dictionary<string, int>(StringComparer.Ordinal);
                    continue;
                }

                if (currentSymbol == null)
                {
                    expanded.Add(ErrorRow(r, "שורה ללא מוסד פעיל"));
                    continue;
                }

                if (awaitingClassHeader)
                {
                    expanded.Add(ErrorRow(r, $"צפויה כותרת '{ClassHeaderGrade}' אחרי פרטי המוסד"));
                    continue;
                }

                var grade = a.Trim();
                if (string.IsNullOrWhiteSpace(grade))
                {
                    expanded.Add(ErrorRow(r, "שכבה חסרה", currentSymbol, currentName));
                    continue;
                }

                if (!TryParsePositiveInt(b, out var classCount))
                {
                    expanded.Add(ErrorRow(r, "מספר כיתות לא תקין", currentSymbol, currentName, grade, c));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(c))
                {
                    expanded.Add(ErrorRow(r, "סוג כיתה חסר", currentSymbol, currentName, grade));
                    continue;
                }

                if (!TryParseDecimal(d, out var approvedHours) || approvedHours <= 0)
                {
                    expanded.Add(ErrorRow(r, "שעות מאושרות לא תקינות", currentSymbol, currentName, grade, c));
                    continue;
                }

                var hoursPerClass = Round2(approvedHours / classCount);
                if (hoursPerClass <= 0)
                {
                    expanded.Add(ErrorRow(r, "שעות לשכבה אינן תקינות", currentSymbol, currentName, grade, c));
                    continue;
                }

                if (!gradeCounters.TryGetValue(grade, out var nextIndex))
                    nextIndex = 0;

                for (var i = 1; i <= classCount; i++)
                {
                    nextIndex++;
                    expanded.Add(new ClassAssistantExpandedRow
                    {
                        SourceRowNumber = r,
                        InstitutionSymbol = currentSymbol,
                        InstitutionName = currentName ?? string.Empty,
                        GradeLayer = grade,
                        ClassName = $"{grade}{nextIndex}",
                        ClassTypeName = c.Trim(),
                        WeeklyHours = hoursPerClass
                    });
                }

                gradeCounters[grade] = nextIndex;
            }

            if (expanded.Count == 0)
                throw new InvalidOperationException("לא נמצאו שורות כיתות בקובץ");

            return expanded;
        }

        private ClassAssistantExpandedRow ResolveRow(
            ClassAssistantExpandedRow row,
            List<ClassClassification> classifications,
            Dictionary<string, InstitutionYearSettings> institutions,
            Dictionary<(string SchoolLevel, bool IsSpecialEducation, int ClassificationId), ClassAssistantBudgetHours> rates)
        {
            if (row.ParseError)
                return row;

            var resolved = new ClassAssistantExpandedRow
            {
                SourceRowNumber = row.SourceRowNumber,
                InstitutionSymbol = row.InstitutionSymbol,
                InstitutionName = row.InstitutionName,
                GradeLayer = row.GradeLayer,
                ClassName = row.ClassName,
                ClassTypeName = row.ClassTypeName,
                WeeklyHours = row.WeeklyHours
            };

            var classificationId = ResolveClassificationId(classifications, row.ClassTypeName);
            if (classificationId == null)
            {
                resolved.ParseError = true;
                resolved.ParseErrorMessage = $"סוג כיתה לא מוכר: {row.ClassTypeName}";
                return resolved;
            }

            resolved.ClassClassificationId = classificationId;

            var symbol = NormalizeSymbol(row.InstitutionSymbol);
            if (!institutions.TryGetValue(symbol, out var institution))
            {
                resolved.ParseError = true;
                resolved.ParseErrorMessage =
                    "מוסד לא נמצא ברשימת השנה (נדרש לקביעת אחוז השתתפות מטבלת ניהול שנה)";
                return resolved;
            }

            // Rate band from class grade (שכבה), not institution school_level.
            var schoolLevel = SchoolLevels.FromGradeLayer(row.GradeLayer);
            if (schoolLevel == null)
            {
                resolved.ParseError = true;
                resolved.ParseErrorMessage = $"שכבה לא מוכרת לקביעת רמה: {row.GradeLayer}";
                return resolved;
            }

            if (schoolLevel == SchoolLevels.Upper && !institution.IsSpecialEducation)
            {
                resolved.ParseError = true;
                resolved.ParseErrorMessage =
                    "לשכבות י–יב אין אחוז השתתפות במסגרת רגילה (חנ״מ בלבד בטבלת משרד החינוך)";
                return resolved;
            }

            if (!rates.TryGetValue((schoolLevel, institution.IsSpecialEducation, classificationId.Value), out var rate))
            {
                resolved.ParseError = true;
                resolved.ParseErrorMessage =
                    $"חסר אחוז השתתפות בניהול שנה לסיווג / רמה לפי שכבה ({schoolLevel}) / חנ״מ={institution.IsSpecialEducation}";
                return resolved;
            }

            if (rate.MinistryParticipationPct < 0 || rate.MinistryParticipationPct > 100)
            {
                resolved.ParseError = true;
                resolved.ParseErrorMessage = "אחוז השתתפות במטריצה אינו תקין";
                return resolved;
            }

            resolved.MinistryParticipationPct = rate.MinistryParticipationPct;
            resolved.InstitutionName = institution.Name;
            return resolved;
        }

        private async Task<HebrewYear> RequireYearAsync(int yearId)
        {
            var year = await _sharedContext.HebrewYears.AsNoTracking()
                .FirstOrDefaultAsync(y => y.Id == yearId)
                ?? throw new InvalidOperationException("שנה עברית לא נמצאה");

            if (!year.StartDate.HasValue || !year.EndDate.HasValue)
                throw new InvalidOperationException("יש להגדיר תאריכי התחלה וסיום לשנה העברית");

            return year;
        }

        private async Task<Dictionary<string, InstitutionYearSettings>> LoadInstitutionsBySymbolAsync(int yearId)
        {
            var yearInstitutions = await _context.InstitutionYearSettings.AsNoTracking()
                .Where(s => s.HebrewYearId == yearId && s.Symbol != null && s.Symbol != "")
                .ToListAsync();

            return yearInstitutions
                .GroupBy(i => NormalizeSymbol(i.Symbol!), StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        }

        private async Task<Dictionary<(string SchoolLevel, bool IsSpecialEducation, int ClassificationId), ClassAssistantBudgetHours>> LoadRatesAsync(int yearId)
        {
            var rows = await _sharedContext.ClassAssistantBudgetHours.AsNoTracking()
                .Where(r => r.HebrewYearId == yearId)
                .ToListAsync();

            return rows
                .GroupBy(r => (SchoolLevels.Normalize(r.SchoolLevel) ?? r.SchoolLevel, r.IsSpecialEducation, r.ClassClassificationId))
                .ToDictionary(g => g.Key, g => g.First());
        }

        private static int? ResolveClassificationId(List<ClassClassification> classifications, string rawName)
        {
            var normalized = NormalizeName(rawName);
            if (string.IsNullOrEmpty(normalized))
                return null;

            if (ClassificationAliases.TryGetValue(normalized, out var code))
            {
                var byCode = classifications.FirstOrDefault(c => c.Id == code)
                    ?? classifications.FirstOrDefault(c => c.ForeignId == code);
                if (byCode != null)
                    return byCode.Id;
            }

            var exact = classifications.FirstOrDefault(c =>
                string.Equals(NormalizeName(c.Name), normalized, StringComparison.Ordinal));
            if (exact != null)
                return exact.Id;

            var partial = classifications
                .Where(c =>
                {
                    var n = NormalizeName(c.Name);
                    return n.Contains(normalized, StringComparison.Ordinal) ||
                           normalized.Contains(n, StringComparison.Ordinal);
                })
                .ToList();

            if (partial.Count == 1)
                return partial[0].Id;

            return null;
        }

        private static void RecalcInstituteSummaries(
            List<ClassAssistantExpandedRow> parsed,
            Dictionary<string, ClassAssistantPreviewInstitute> institutes)
        {
            foreach (var group in parsed.Where(r => !r.ParseError).GroupBy(r => NormalizeSymbol(r.InstitutionSymbol)))
            {
                if (!institutes.TryGetValue(group.Key, out var inst))
                    continue;

                inst.ExpandedEntitlementCount = group.Count();
                var bySource = group.GroupBy(r => r.SourceRowNumber).ToList();
                inst.ClassRowCount = bySource.Count;
                inst.ApprovedHours = bySource.Sum(g => Round2(g.First().WeeklyHours * g.Count()));
            }
        }

        private static ClassAssistantExpandedRow ErrorRow(
            int rowNumber,
            string message,
            string? symbol = null,
            string? name = null,
            string? grade = null,
            string? classType = null)
            => new()
            {
                SourceRowNumber = rowNumber,
                InstitutionSymbol = symbol ?? string.Empty,
                InstitutionName = name ?? string.Empty,
                GradeLayer = grade ?? string.Empty,
                ClassTypeName = classType ?? string.Empty,
                ParseError = true,
                ParseErrorMessage = message
            };

        private static string CellText(IXLCell cell)
        {
            var formatted = cell.GetFormattedString()?.Trim();
            if (!string.IsNullOrEmpty(formatted))
                return formatted;
            return cell.GetValue<string>()?.Trim() ?? string.Empty;
        }

        private static bool TryParseSymbol(string raw, out string symbol)
        {
            symbol = string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var trimmed = raw.Trim();
            if (trimmed.EndsWith(".0", StringComparison.Ordinal) &&
                trimmed.Length > 2 &&
                trimmed[..^2].All(char.IsDigit))
                trimmed = trimmed[..^2];

            if (!trimmed.All(char.IsDigit))
                return false;

            if (!decimal.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                return false;

            symbol = trimmed;
            return true;
        }

        private static bool TryParsePositiveInt(string raw, out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var trimmed = raw.Trim();
            if (trimmed.EndsWith(".0", StringComparison.Ordinal))
                trimmed = trimmed[..^2];

            return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0;
        }

        private static bool TryParseDecimal(string raw, out decimal value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var trimmed = raw.Trim().Replace(",", string.Empty);
            return decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
                || decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.GetCultureInfo("he-IL"), out value);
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

        private static string NormalizeName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            var s = value.Trim()
                .Replace("\"", string.Empty, StringComparison.Ordinal)
                .Replace("״", string.Empty, StringComparison.Ordinal)
                .Replace("\u05f4", string.Empty, StringComparison.Ordinal)
                .Replace("'", string.Empty, StringComparison.Ordinal)
                .Replace("׳", string.Empty, StringComparison.Ordinal)
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace("-", string.Empty, StringComparison.Ordinal)
                .Replace("/", string.Empty, StringComparison.Ordinal)
                .Replace("\\", string.Empty, StringComparison.Ordinal)
                .Replace("(", string.Empty, StringComparison.Ordinal)
                .Replace(")", string.Empty, StringComparison.Ordinal);

            return Regex.Replace(s, "\\s+", string.Empty);
        }

        private static string BuildLookupKey(
            int assistantTypeId,
            int? institutionId,
            string? sourceSymbol,
            string? className)
            => institutionId.HasValue
                ? $"{assistantTypeId}|{institutionId.Value}|{className ?? string.Empty}"
                : BuildUnmatchedKey(assistantTypeId, sourceSymbol, className);

        private static string BuildUnmatchedKey(int assistantTypeId, string? sourceSymbol, string? className)
            => $"{assistantTypeId}|sym:{sourceSymbol ?? string.Empty}|{className ?? string.Empty}";

        private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
