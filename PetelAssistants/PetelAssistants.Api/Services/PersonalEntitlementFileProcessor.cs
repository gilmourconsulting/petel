using System.Globalization;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Services
{
    public class PersonalEntitlementFileProcessor
    {
        private const string TypeStudentHelp = "student_help";
        private const string TypeSchoolHelp = "school_help";

        private readonly AssistDbContext _context;
        private readonly SharedDbContext _sharedContext;
        private readonly EntitlementService _entitlementService;
        private readonly ApprovalTypeWordingResolver _wordingResolver;
        private readonly ILogger<PersonalEntitlementFileProcessor> _logger;

        public PersonalEntitlementFileProcessor(
            AssistDbContext context,
            SharedDbContext sharedContext,
            EntitlementService entitlementService,
            ApprovalTypeWordingResolver wordingResolver,
            ILogger<PersonalEntitlementFileProcessor> logger)
        {
            _context = context;
            _sharedContext = sharedContext;
            _entitlementService = entitlementService;
            _wordingResolver = wordingResolver;
            _logger = logger;
        }

        public static Dictionary<string, string> GetAvailableFields() => new()
        {
            { "approval_kind", "סוג אישור" },
            { "approval_status", "סטטוס" },
            { "pupil_id_number", "ת.ז. תלמיד" },
            { "pupil_first_name", "שם פרטי" },
            { "pupil_last_name", "שם משפחה" },
            { "institution_symbol", "סמל מוסד" },
            { "institution_name", "שם מוסד" },
            { "council_name", "שם רשות" },
            { "hours", "שעות" },
            { "authority_participation_pct", "השתתפות הרשות" },
            { "start_date", "מתאריך" },
            { "end_date", "עד תאריך" },
            { "approval_date", "תאריך אישור" },
            { "support_code", "קוד תומכת חינוך" },
            { "ignore", "התעלם" }
        };

        public static string? ValidateMapping(Dictionary<string, string> mapping)
        {
            // Core columns always required. Pupil columns remain required for backward-compatible
            // Excel files that are student_help-only; school_help/cancel rows may leave them blank.
            string[] required =
            [
                "institution_symbol",
                "hours",
                "authority_participation_pct",
                "start_date",
                "end_date"
            ];

            foreach (var field in required)
            {
                if (!mapping.ContainsKey(field) || string.IsNullOrWhiteSpace(mapping[field]))
                    return $"יש למפות את השדה: {GetAvailableFields().GetValueOrDefault(field, field)}";
            }

            var hasKind = mapping.ContainsKey("approval_kind") &&
                          !string.IsNullOrWhiteSpace(mapping["approval_kind"]);
            if (!hasKind)
            {
                string[] pupilRequired = ["pupil_id_number", "pupil_first_name", "pupil_last_name"];
                foreach (var field in pupilRequired)
                {
                    if (!mapping.ContainsKey(field) || string.IsNullOrWhiteSpace(mapping[field]))
                        return $"יש למפות את השדה: {GetAvailableFields().GetValueOrDefault(field, field)}";
                }
            }

            var headers = mapping.Values.Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
            if (headers.Count != headers.Distinct(StringComparer.OrdinalIgnoreCase).Count())
                return "לא ניתן למפות את אותה עמודת קובץ לשני שדות מערכת";

            return null;
        }

        public static Dictionary<string, string> GenerateSuggestedMappings(List<string> headers)
        {
            var mappings = new Dictionary<string, string>();
            var fieldPatterns = new Dictionary<string, string[]>
            {
                { "approval_kind", ["סוג אישור", "approval_kind", "assistant_type"] },
                { "approval_status", ["סטטוס", "approval_status", "status"] },
                { "pupil_id_number", ["ת.ז. תלמיד", "ת.ז", "תז תלמיד", "pupil_id", "student_id"] },
                { "pupil_first_name", ["שם פרטי", "first_name", "pupil_first_name"] },
                { "pupil_last_name", ["שם משפחה", "last_name", "pupil_last_name"] },
                { "institution_symbol", ["סמל מוסד", "סמל", "symbol", "institution_symbol"] },
                { "institution_name", ["שם מוסד", "institution_name", "institution name"] },
                { "council_name", ["שם רשות", "council_name", "רשות"] },
                { "hours", ["שעות", "hours"] },
                { "authority_participation_pct", ["השתתפות הרשות", "השתתפות", "participation"] },
                { "start_date", ["מתאריך", "תאריך התחלה", "start_date"] },
                { "end_date", ["עד תאריך", "תאריך סיום", "end_date"] },
                { "approval_date", ["תאריך אישור", "approval_date"] },
                { "support_code", ["קוד תומכת חינוך", "קוד תומכת", "support_code"] }
            };

            foreach (var header in headers)
            {
                var normalized = header.Trim().ToLowerInvariant();
                foreach (var field in fieldPatterns)
                {
                    if (!field.Value.Any(p =>
                            normalized.Contains(p.ToLowerInvariant()) ||
                            p.ToLowerInvariant().Contains(normalized)))
                        continue;

                    if (field.Key == "institution_symbol" &&
                        (normalized.Contains("שם") || normalized.Contains("name") || normalized.Contains("רשות")))
                        continue;
                    if (field.Key == "institution_name" &&
                        (normalized.Contains("רשות") || normalized.Contains("סמל") || normalized.Contains("symbol")))
                        continue;
                    if (field.Key == "council_name" &&
                        (normalized.Contains("מוסד") || normalized.Contains("סמל")))
                        continue;
                    if (field.Key == "pupil_first_name" && normalized.Contains("משפחה"))
                        continue;
                    if (field.Key == "pupil_last_name" && normalized.Contains("פרטי"))
                        continue;
                    if (field.Key == "start_date" &&
                        (normalized.Contains("אישור") || normalized.Contains("עד")))
                        continue;
                    if (field.Key == "end_date" && normalized.Contains("מתאריך"))
                        continue;
                    if (field.Key == "approval_date" &&
                        (normalized.Contains("מתאריך") || normalized.Contains("עד")))
                        continue;
                    if (field.Key == "hours" &&
                        (normalized.Contains("משרה") || normalized.Contains("שנתי")))
                        continue;
                    if (field.Key == "support_code" && normalized.Contains("סוג"))
                        continue;
                    if (field.Key == "approval_kind" && normalized.Contains("סטטוס"))
                        continue;
                    if (field.Key == "approval_status" && normalized.Contains("סוג"))
                        continue;

                    if (!mappings.ContainsKey(header))
                        mappings[header] = field.Key;
                    break;
                }
            }

            return mappings;
        }

        public async Task<PersonalEntitlementFieldMapping?> GetSavedMappingAsync()
            => await _context.PersonalEntitlementFieldMappings.AsNoTracking().FirstOrDefaultAsync();

        public async Task SaveMappingAsync(int entityId, int? userId, Dictionary<string, string> mapping)
        {
            var existing = await _context.PersonalEntitlementFieldMappings.FirstOrDefaultAsync();
            var json = JsonSerializer.Serialize(mapping);
            var now = DateTime.UtcNow;

            if (existing == null)
            {
                _context.PersonalEntitlementFieldMappings.Add(new PersonalEntitlementFieldMapping
                {
                    EntityId = entityId,
                    MappingJson = json,
                    CreatedAt = now,
                    UserId = userId,
                    UpdatedAt = now,
                    UpdateUser = userId
                });
            }
            else
            {
                existing.MappingJson = json;
                existing.UpdatedAt = now;
                existing.UpdateUser = userId;
            }

            await _context.SaveChangesAsync();
        }

        public List<string> ReadHeaders(IFormFile file)
        {
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            using var stream = file.OpenReadStream();

            if (ext == ".csv")
                return ReadCsvHeaders(stream);

            if (ext is ".xls" or ".xlsx")
            {
                using var workbook = new XLWorkbook(stream);
                var worksheet = workbook.Worksheets.FirstOrDefault()
                    ?? throw new InvalidOperationException("הקובץ אינו מכיל גיליונות");
                var firstRow = worksheet.FirstRowUsed();
                if (firstRow == null || !firstRow.CellsUsed().Any())
                    throw new InvalidOperationException("לא נמצאו כותרות בקובץ או הקובץ ריק");

                return firstRow.CellsUsed()
                    .Select(c => c.GetValue<string>()?.Trim() ?? string.Empty)
                    .Where(h => !string.IsNullOrEmpty(h))
                    .ToList();
            }

            throw new InvalidOperationException("פורמט קובץ לא נתמך. יש להשתמש ב-CSV, XLS או XLSX");
        }

        public async Task<List<PersonalEntitlementFileRow>> ParseFileAsync(
            IFormFile file,
            Dictionary<string, string> mapping,
            CancellationToken cancellationToken = default)
        {
            var wordingEntries = await _wordingResolver.LoadActiveAsync(cancellationToken);
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            using var stream = file.OpenReadStream();

            if (ext == ".csv")
                return ParseCsv(stream, mapping, wordingEntries);

            if (ext is ".xls" or ".xlsx")
                return ParseExcel(stream, mapping, wordingEntries);

            throw new InvalidOperationException("פורמט קובץ לא נתמך. יש להשתמש ב-CSV, XLS או XLSX");
        }

        public async Task<PersonalEntitlementFileProcessingResult> ProcessUploadAsync(
            int entityId,
            int? userId,
            int yearId,
            string? fileName,
            List<PersonalEntitlementFileRow> rows)
        {
            await using var shareBatch = _entitlementService.BeginShareMatchBatch();

            var year = await _sharedContext.HebrewYears.AsNoTracking()
                .FirstOrDefaultAsync(y => y.Id == yearId)
                ?? throw new InvalidOperationException("שנה עברית לא נמצאה");

            if (!year.StartDate.HasValue || !year.EndDate.HasValue)
                throw new InvalidOperationException("יש להגדיר תאריכי התחלה וסיום לשנה העברית");

            var schoolHelp = await _sharedContext.AssistantTypes.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Name == TypeSchoolHelp && t.IsActive)
                ?? throw new InvalidOperationException("סוג סייעת school_help לא נמצא במערכת");

            var assistantTypes = await _sharedContext.AssistantTypes.AsNoTracking()
                .Where(t => t.IsActive)
                .ToListAsync();
            var typeByName = assistantTypes
                .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var institutions = await _context.InstitutionYearSettings.AsNoTracking()
                .Where(s => s.HebrewYearId == yearId && s.Symbol != null && s.Symbol != string.Empty)
                .Select(s => new InstitutionRef(s.InstitutionId, s.Symbol!, s.Name ?? string.Empty))
                .ToListAsync();

            var institutionBySymbol = institutions
                .GroupBy(i => NormalizeSymbol(i.Symbol), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var upsertRows = rows.Where(r => !r.IsCancellation).ToList();
            var cancelRows = rows.Where(r => r.IsCancellation).ToList();

            var personalTypeNames = upsertRows
                .Concat(cancelRows)
                .Where(r => !string.Equals(r.ApprovalKind, ApprovalKinds.SchoolHelp, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.ApprovalKind)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (!personalTypeNames.Contains(TypeStudentHelp, StringComparer.OrdinalIgnoreCase))
                personalTypeNames.Add(TypeStudentHelp);

            foreach (var name in personalTypeNames)
            {
                if (!typeByName.ContainsKey(name))
                    throw new InvalidOperationException($"סוג סייעת לא נמצא במערכת: {name}");
            }

            var personalTypeIds = personalTypeNames.Select(n => typeByName[n].Id).Distinct().ToList();
            var typeIds = personalTypeIds.Append(schoolHelp.Id).Distinct().ToArray();

            var existing = await _context.Entitlements
                .Where(e => e.HebrewYearId == yearId
                            && typeIds.Contains(e.AssistantTypeId)
                            && e.IsLastVersion
                            && !e.IsCancelled)
                .ToListAsync();

            // Keyed by "{assistantTypeId}|{pupilId}" so integration_help / student_help don't collide.
            var existingByPupil = existing
                .Where(e => personalTypeIds.Contains(e.AssistantTypeId) && !string.IsNullOrWhiteSpace(e.PupilIdNumber))
                .GroupBy(e => $"{e.AssistantTypeId}|{e.PupilIdNumber}", StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            var existingBySchoolKey = existing
                .Where(e => e.AssistantTypeId == schoolHelp.Id)
                .GroupBy(e => BuildSchoolKey(e.InstitutionId, e.SourceInstitutionSymbol, e.StartDate))
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var now = DateTime.UtcNow;
            var process = new EntitlementUploadProcess
            {
                EntityId = entityId,
                HebrewYearId = yearId,
                FileName = fileName,
                CreatedCount = 0,
                VersionedCount = 0,
                SkippedCount = 0,
                ErrorCount = 0,
                CreatedAt = now,
                UserId = userId,
                UpdatedAt = now,
                UpdateUser = userId
            };
            _context.EntitlementUploadProcesses.Add(process);
            await _context.SaveChangesAsync();

            var result = new PersonalEntitlementFileProcessingResult { ProcessId = process.Id };
            var seenStudentKeys = new HashSet<string>(StringComparer.Ordinal);
            var seenSchoolKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var hadPersonalApproval = upsertRows.Any(r =>
                !string.Equals(r.ApprovalKind, ApprovalKinds.SchoolHelp, StringComparison.OrdinalIgnoreCase));
            var hadSchoolApproval = upsertRows.Any(r =>
                string.Equals(r.ApprovalKind, ApprovalKinds.SchoolHelp, StringComparison.OrdinalIgnoreCase));

            var studentDupes = new HashSet<string>(
                upsertRows.Where(r => !r.ParseError
                                      && !string.Equals(r.ApprovalKind, ApprovalKinds.SchoolHelp, StringComparison.OrdinalIgnoreCase))
                    .Select(r =>
                    {
                        var id = NormalizePupilId(r.PupilIdNumber);
                        return string.IsNullOrEmpty(id) ? null : $"{r.ApprovalKind}|{id}";
                    })
                    .Where(id => id != null)
                    .Select(id => id!)
                    .GroupBy(id => id, StringComparer.Ordinal)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key),
                StringComparer.Ordinal);

            var schoolDupes = new HashSet<string>(
                upsertRows.Where(r => !r.ParseError
                                      && string.Equals(r.ApprovalKind, ApprovalKinds.SchoolHelp, StringComparison.OrdinalIgnoreCase))
                    .Select(r => BuildSchoolKey(
                        null,
                        NormalizeSymbol(r.InstitutionSymbol),
                        r.StartDate ?? default))
                    .GroupBy(k => k, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key),
                StringComparer.OrdinalIgnoreCase);

            foreach (var row in upsertRows)
            {
                try
                {
                    if (row.ParseError)
                    {
                        result.Errors++;
                        result.ErrorList.Add($"שורה {row.RowNumber}: {row.ParseErrorMessage}");
                        continue;
                    }

                    if (string.Equals(row.ApprovalKind, ApprovalKinds.SchoolHelp, StringComparison.OrdinalIgnoreCase))
                    {
                        await ProcessSchoolHelpRowAsync(
                            entityId, userId, yearId, row, schoolHelp.Id,
                            institutionBySymbol, existingBySchoolKey,
                            schoolDupes, seenSchoolKeys, result);
                    }
                    else
                    {
                        if (!typeByName.TryGetValue(row.ApprovalKind, out var personalType))
                            throw new InvalidOperationException($"סוג סייעת לא נמצא במערכת: {row.ApprovalKind}");

                        await ProcessStudentHelpRowAsync(
                            entityId, userId, yearId, row, personalType.Id,
                            institutionBySymbol, existingByPupil,
                            studentDupes, seenStudentKeys, result);
                    }
                }
                catch (InvalidOperationException ex)
                {
                    result.Errors++;
                    result.ErrorList.Add($"שורה {row.RowNumber}: {ex.Message}");
                    _logger.LogWarning(ex, "Approval entitlement row {Row} failed", row.RowNumber);
                }
                catch (Exception ex)
                {
                    result.Errors++;
                    result.ErrorList.Add($"שורה {row.RowNumber}: שגיאה בעיבוד השורה");
                    _logger.LogError(ex, "Unexpected error on approval entitlement row {Row}", row.RowNumber);
                }
            }

            foreach (var row in cancelRows)
            {
                try
                {
                    if (row.ParseError)
                    {
                        result.Errors++;
                        result.ErrorList.Add($"שורה {row.RowNumber}: {row.ParseErrorMessage}");
                        continue;
                    }

                    var cancelTypeName = string.IsNullOrWhiteSpace(row.ApprovalKind)
                        ? TypeStudentHelp
                        : row.ApprovalKind;
                    if (!typeByName.TryGetValue(cancelTypeName, out var cancelType))
                        throw new InvalidOperationException($"סוג סייעת לא נמצא במערכת: {cancelTypeName}");

                    await ProcessCancellationRowAsync(
                        userId, yearId, row, cancelType.Id, existingByPupil, result);
                }
                catch (InvalidOperationException ex)
                {
                    result.Errors++;
                    result.ErrorList.Add($"שורה {row.RowNumber}: {ex.Message}");
                    _logger.LogWarning(ex, "Cancellation row {Row} failed", row.RowNumber);
                }
                catch (Exception ex)
                {
                    result.Errors++;
                    result.ErrorList.Add($"שורה {row.RowNumber}: שגיאה בביטול");
                    _logger.LogError(ex, "Unexpected error on cancellation row {Row}", row.RowNumber);
                }
            }

            var institutionNames = institutions.ToDictionary(i => i.Id, i => i.Name);
            if (hadPersonalApproval || hadSchoolApproval)
            {
                var orphanCandidates = await _context.Entitlements.AsNoTracking()
                    .Where(e => e.HebrewYearId == yearId
                                && typeIds.Contains(e.AssistantTypeId)
                                && e.IsLastVersion
                                && !e.IsCancelled)
                    .ToListAsync();

                foreach (var entitlement in orphanCandidates)
                {
                    if (entitlement.AssistantTypeId == schoolHelp.Id)
                    {
                        if (!hadSchoolApproval)
                            continue;
                        var key = BuildSchoolKey(
                            entitlement.InstitutionId,
                            entitlement.SourceInstitutionSymbol,
                            entitlement.StartDate);
                        if (seenSchoolKeys.Contains(key))
                            continue;

                        result.Orphans.Add(ToOrphanDto(
                            entitlement, ApprovalKinds.SchoolHelp, institutionNames));
                    }
                    else if (personalTypeIds.Contains(entitlement.AssistantTypeId))
                    {
                        if (!hadPersonalApproval)
                            continue;
                        var key = entitlement.PupilIdNumber;
                        if (string.IsNullOrWhiteSpace(key) || seenStudentKeys.Contains(key))
                            continue;

                        var orphanType = assistantTypes.FirstOrDefault(t => t.Id == entitlement.AssistantTypeId);
                        var typeName = orphanType?.Name ?? TypeStudentHelp;
                        result.Orphans.Add(ToOrphanDto(
                            entitlement, typeName, institutionNames,
                            orphanType?.DisplayName));
                    }
                }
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

        private async Task ProcessStudentHelpRowAsync(
            int entityId,
            int? userId,
            int yearId,
            PersonalEntitlementFileRow row,
            int studentHelpTypeId,
            Dictionary<string, InstitutionRef> institutionBySymbol,
            Dictionary<string, Entitlement> existingByPupil,
            HashSet<string> studentDupes,
            HashSet<string> seenStudentKeys,
            PersonalEntitlementFileProcessingResult result)
        {
            var (pupilId, idHardError, idInvalid) = _entitlementService.EvaluatePupilId(row.PupilIdNumber);
            if (idHardError != null || string.IsNullOrEmpty(pupilId))
            {
                result.Errors++;
                result.ErrorList.Add($"שורה {row.RowNumber}: {idHardError ?? "תעודת זהות תלמיד נדרשת"}");
                return;
            }

            var pupilTypeKey = $"{studentHelpTypeId}|{pupilId}";
            var dupeKey = $"{row.ApprovalKind}|{pupilId}";
            if (studentDupes.Contains(dupeKey))
            {
                result.Errors++;
                result.ErrorList.Add($"שורה {row.RowNumber}: ת.ז. {pupilId} מופיעה יותר מפעם אחת בקובץ");
                return;
            }

            if (string.IsNullOrWhiteSpace(row.PupilFirstName) || string.IsNullOrWhiteSpace(row.PupilLastName))
            {
                result.Errors++;
                result.ErrorList.Add($"שורה {row.RowNumber}: שם פרטי ושם משפחה נדרשים");
                return;
            }

            if (!TryValidateUpsertCommon(row, out var weeklyHours, out var ministryPct, out var startDate, out var endDate, out var err))
            {
                result.Errors++;
                result.ErrorList.Add($"שורה {row.RowNumber}: {err}");
                return;
            }

            var symbol = NormalizeSymbol(row.InstitutionSymbol);
            institutionBySymbol.TryGetValue(symbol, out var institution);
            int? institutionId = institution?.Id;

            var firstName = row.PupilFirstName.Trim();
            var lastName = row.PupilLastName.Trim();
            var validity = BuildPersonalValidity(idInvalid, row, symbol, institutionId);
            if (!validity.IsValid)
            {
                result.Invalid++;
                result.InvalidList.Add(
                    $"שורה {row.RowNumber}: יובאה כלא תקינה — {EntitlementInvalidReasons.ToHebrewList(validity.ReasonsCsv)}");
            }

            seenStudentKeys.Add(pupilId);

            if (existingByPupil.TryGetValue(pupilTypeKey, out var current))
            {
                var exact =
                    current.Hours == weeklyHours &&
                    current.HoursUnit == HoursUnits.Weekly &&
                    current.MinistryParticipationPct == ministryPct &&
                    current.InstitutionId == institutionId &&
                    current.StartDate == startDate &&
                    current.EndDate == endDate &&
                    current.ApprovalDate == row.ApprovalDate &&
                    string.Equals(current.PupilFirstName, firstName, StringComparison.Ordinal) &&
                    string.Equals(current.PupilLastName, lastName, StringComparison.Ordinal) &&
                    current.IsValid == validity.IsValid &&
                    string.Equals(current.InvalidReasons, validity.ReasonsCsv, StringComparison.Ordinal);

                if (exact)
                {
                    result.Skipped++;
                    return;
                }

                await _entitlementService.ApplyPersonalUploadVersionAsync(
                    userId, current.Id, institutionId, weeklyHours, HoursUnits.Weekly,
                    ministryPct, startDate, endDate, firstName, lastName,
                    approvalDate: row.ApprovalDate,
                    uploadValidity: validity);

                var refreshed = await _context.Entitlements
                    .FirstAsync(e => e.MasterEntitlementId == current.MasterEntitlementId && e.IsLastVersion);
                existingByPupil[pupilTypeKey] = refreshed;
                result.Versioned++;
                return;
            }

            await _entitlementService.CreateEntitlementAsync(
                entityId,
                userId,
                new CreateEntitlementRequest
                {
                    HebrewYearId = yearId,
                    AssistantTypeId = studentHelpTypeId,
                    StartDate = startDate,
                    EndDate = endDate,
                    ApprovalDate = row.ApprovalDate,
                    Hours = weeklyHours,
                    HoursUnit = HoursUnits.Weekly,
                    MinistryParticipationPct = ministryPct,
                    InstitutionId = institutionId,
                    PupilIdNumber = pupilId,
                    PupilFirstName = firstName,
                    PupilLastName = lastName
                },
                validity);

            var created = await _context.Entitlements
                .FirstAsync(e => e.HebrewYearId == yearId
                                 && e.AssistantTypeId == studentHelpTypeId
                                 && e.PupilIdNumber == pupilId
                                 && e.IsLastVersion
                                 && !e.IsCancelled);
            existingByPupil[pupilTypeKey] = created;
            result.Created++;
        }

        private async Task ProcessSchoolHelpRowAsync(
            int entityId,
            int? userId,
            int yearId,
            PersonalEntitlementFileRow row,
            int schoolHelpTypeId,
            Dictionary<string, InstitutionRef> institutionBySymbol,
            Dictionary<string, Entitlement> existingBySchoolKey,
            HashSet<string> schoolDupes,
            HashSet<string> seenSchoolKeys,
            PersonalEntitlementFileProcessingResult result)
        {
            if (!TryValidateUpsertCommon(row, out var weeklyHours, out var ministryPct, out var startDate, out var endDate, out var err))
            {
                result.Errors++;
                result.ErrorList.Add($"שורה {row.RowNumber}: {err}");
                return;
            }

            var symbol = NormalizeSymbol(row.InstitutionSymbol);
            if (string.IsNullOrEmpty(symbol))
            {
                result.Errors++;
                result.ErrorList.Add($"שורה {row.RowNumber}: סמל מוסד נדרש");
                return;
            }

            var schoolKey = BuildSchoolKey(null, symbol, startDate);
            if (schoolDupes.Contains(schoolKey))
            {
                result.Errors++;
                result.ErrorList.Add($"שורה {row.RowNumber}: תגבור מוסדי למוסד {symbol} מתאריך {startDate:dd/MM/yyyy} מופיע יותר מפעם אחת בקובץ");
                return;
            }

            institutionBySymbol.TryGetValue(symbol, out var institution);
            int? institutionId = institution?.Id;

            var validity = BuildSchoolValidity(row, symbol, institutionId);
            if (!validity.IsValid)
            {
                result.Invalid++;
                result.InvalidList.Add(
                    $"שורה {row.RowNumber}: יובאה כלא תקינה — {EntitlementInvalidReasons.ToHebrewList(validity.ReasonsCsv)}");
            }

            var lookupKey = institutionId.HasValue
                ? BuildSchoolKey(institutionId, null, startDate)
                : BuildSchoolKey(null, symbol, startDate);
            seenSchoolKeys.Add(lookupKey);
            if (institutionId.HasValue)
                seenSchoolKeys.Add(BuildSchoolKey(null, symbol, startDate));

            Entitlement? current = null;
            if (!existingBySchoolKey.TryGetValue(lookupKey, out current) && institutionId.HasValue)
                existingBySchoolKey.TryGetValue(BuildSchoolKey(null, symbol, startDate), out current);

            if (current != null)
            {
                var exact =
                    current.Hours == weeklyHours &&
                    current.HoursUnit == HoursUnits.Weekly &&
                    current.MinistryParticipationPct == ministryPct &&
                    current.InstitutionId == institutionId &&
                    current.StartDate == startDate &&
                    current.EndDate == endDate &&
                    current.ApprovalDate == row.ApprovalDate &&
                    current.IsValid == validity.IsValid &&
                    string.Equals(current.InvalidReasons, validity.ReasonsCsv, StringComparison.Ordinal);

                if (exact)
                {
                    result.Skipped++;
                    return;
                }

                await _entitlementService.ApplySchoolHelpUploadVersionAsync(
                    userId, current.Id, institutionId, weeklyHours, HoursUnits.Weekly,
                    ministryPct, startDate, endDate,
                    approvalDate: row.ApprovalDate,
                    uploadValidity: validity);

                var refreshed = await _context.Entitlements
                    .FirstAsync(e => e.MasterEntitlementId == current.MasterEntitlementId && e.IsLastVersion);
                existingBySchoolKey.Remove(BuildSchoolKey(null, symbol, startDate));
                existingBySchoolKey[BuildSchoolKey(refreshed.InstitutionId, refreshed.SourceInstitutionSymbol, refreshed.StartDate)] =
                    refreshed;
                result.Versioned++;
                return;
            }

            await _entitlementService.CreateEntitlementAsync(
                entityId,
                userId,
                new CreateEntitlementRequest
                {
                    HebrewYearId = yearId,
                    AssistantTypeId = schoolHelpTypeId,
                    StartDate = startDate,
                    EndDate = endDate,
                    ApprovalDate = row.ApprovalDate,
                    Hours = weeklyHours,
                    HoursUnit = HoursUnits.Weekly,
                    MinistryParticipationPct = ministryPct,
                    InstitutionId = institutionId
                },
                validity);

            var created = await _context.Entitlements
                .Where(e => e.HebrewYearId == yearId
                            && e.AssistantTypeId == schoolHelpTypeId
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && e.StartDate == startDate)
                .OrderByDescending(e => e.Id)
                .FirstAsync();
            existingBySchoolKey[BuildSchoolKey(created.InstitutionId, created.SourceInstitutionSymbol, created.StartDate)] =
                created;
            result.Created++;
        }

        private async Task ProcessCancellationRowAsync(
            int? userId,
            int yearId,
            PersonalEntitlementFileRow row,
            int studentHelpTypeId,
            Dictionary<string, Entitlement> existingByPupil,
            PersonalEntitlementFileProcessingResult result)
        {
            var (pupilId, idHardError, _) = _entitlementService.EvaluatePupilId(row.PupilIdNumber);
            if (idHardError != null || string.IsNullOrEmpty(pupilId))
            {
                result.Errors++;
                result.ErrorList.Add($"שורה {row.RowNumber}: {idHardError ?? "תעודת זהות תלמיד נדרשת לביטול"}");
                return;
            }

            var pupilTypeKey = $"{studentHelpTypeId}|{pupilId}";
            if (!existingByPupil.TryGetValue(pupilTypeKey, out var current))
            {
                // Reload in case created earlier in same upload, or not in initial cache
                current = await _context.Entitlements
                    .Where(e => e.HebrewYearId == yearId
                                && e.AssistantTypeId == studentHelpTypeId
                                && e.PupilIdNumber == pupilId
                                && e.IsLastVersion
                                && !e.IsCancelled)
                    .FirstOrDefaultAsync();
            }

            if (current == null)
            {
                result.Skipped++;
                return;
            }

            await _entitlementService.DeactivateEntitlementAsync(userId, current.Id);
            existingByPupil.Remove(pupilTypeKey);
            result.Cancelled++;
        }

        private static bool TryValidateUpsertCommon(
            PersonalEntitlementFileRow row,
            out decimal weeklyHours,
            out decimal ministryPct,
            out DateOnly startDate,
            out DateOnly endDate,
            out string error)
        {
            weeklyHours = 0;
            ministryPct = 0;
            startDate = default;
            endDate = default;
            error = string.Empty;

            if (row.Hours <= 0)
            {
                error = "שעות חייבות להיות גדולות מאפס";
                return false;
            }

            if (row.AuthorityParticipationPct < 0 || row.AuthorityParticipationPct > 100)
            {
                error = "אחוז השתתפות הרשות חייב להיות בין 0 ל-100";
                return false;
            }

            if (!row.StartDate.HasValue || !row.EndDate.HasValue)
            {
                error = "תאריכי התחלה וסיום נדרשים";
                return false;
            }

            weeklyHours = Round2(row.Hours);
            ministryPct = Round2(100m - row.AuthorityParticipationPct);
            if (ministryPct < 0 || ministryPct > 100)
            {
                error = "אחוז השתתפות משרד מחושב אינו תקין";
                return false;
            }

            startDate = row.StartDate.Value;
            endDate = row.EndDate.Value;
            return true;
        }

        private static PersonalEntitlementOrphanDto ToOrphanDto(
            Entitlement entitlement,
            string kind,
            Dictionary<int, string> institutionNames,
            string? kindLabel = null) =>
            new()
            {
                Id = entitlement.Id,
                ApprovalKind = kind,
                ApprovalKindLabel = kindLabel ?? ApprovalKinds.ToLabel(kind),
                PupilIdNumber = entitlement.PupilIdNumber,
                PupilFirstName = entitlement.PupilFirstName,
                PupilLastName = entitlement.PupilLastName,
                InstitutionName = entitlement.InstitutionId.HasValue &&
                                  institutionNames.TryGetValue(entitlement.InstitutionId.Value, out var n)
                    ? n
                    : string.Empty,
                Hours = entitlement.Hours,
                HoursUnit = entitlement.HoursUnit,
                MinistryParticipationPct = entitlement.MinistryParticipationPct,
                StartDate = entitlement.StartDate.ToString("dd/MM/yyyy"),
                EndDate = entitlement.EndDate.ToString("dd/MM/yyyy")
            };

        private static string BuildSchoolKey(int? institutionId, string? sourceSymbol, DateOnly startDate)
        {
            if (institutionId.HasValue)
                return $"id:{institutionId.Value}|{startDate:yyyy-MM-dd}";
            return $"sym:{NormalizeSymbol(sourceSymbol ?? string.Empty)}|{startDate:yyyy-MM-dd}";
        }

        public async Task<int> CancelOrphansAsync(int? userId, int yearId, List<int> entitlementIds)
        {
            await using var shareBatch = _entitlementService.BeginShareMatchBatch();

            if (entitlementIds.Count == 0)
                return 0;

            var allowedTypes = await _sharedContext.AssistantTypes.AsNoTracking()
                .Where(t => t.Name == TypeStudentHelp || t.Name == TypeSchoolHelp)
                .Select(t => t.Id)
                .ToListAsync();

            if (allowedTypes.Count == 0)
                return 0;

            var ids = entitlementIds.Distinct().ToList();
            var entitlements = await _context.Entitlements.AsNoTracking()
                .Where(e => ids.Contains(e.Id)
                            && e.HebrewYearId == yearId
                            && e.IsLastVersion
                            && !e.IsCancelled
                            && allowedTypes.Contains(e.AssistantTypeId))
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

        private sealed record InstitutionRef(int Id, string Symbol, string Name);

        private static EntitlementUploadValidity BuildPersonalValidity(
            bool idInvalid,
            PersonalEntitlementFileRow row,
            string symbol,
            int? institutionId)
        {
            var validity = new EntitlementUploadValidity
            {
                SourceInstitutionSymbol = string.IsNullOrEmpty(symbol) ? null : symbol,
                SourceInstitutionName = NormalizeOptionalName(row.InstitutionName),
                SourceCouncilName = NormalizeOptionalName(row.CouncilName),
                SourceSupportCode = string.IsNullOrWhiteSpace(row.SupportCode) ? null : row.SupportCode.Trim()
            };

            if (idInvalid)
                validity.Reasons.Add(EntitlementInvalidReasons.InvalidPupilId);

            if (row.SupportCodeMapped)
            {
                var code = (row.SupportCode ?? string.Empty).Trim();
                if (code != "1")
                    validity.Reasons.Add(EntitlementInvalidReasons.InvalidSupportCode);
            }

            if (!institutionId.HasValue)
                validity.Reasons.Add(EntitlementInvalidReasons.MissingInstitution);

            return validity;
        }

        private static EntitlementUploadValidity BuildSchoolValidity(
            PersonalEntitlementFileRow row,
            string symbol,
            int? institutionId)
        {
            var validity = new EntitlementUploadValidity
            {
                SourceInstitutionSymbol = string.IsNullOrEmpty(symbol) ? null : symbol,
                SourceInstitutionName = NormalizeOptionalName(row.InstitutionName),
                SourceCouncilName = NormalizeOptionalName(row.CouncilName),
                SourceSupportCode = string.IsNullOrWhiteSpace(row.SupportCode) ? null : row.SupportCode.Trim()
            };

            if (!institutionId.HasValue)
                validity.Reasons.Add(EntitlementInvalidReasons.MissingInstitution);

            return validity;
        }

        private static string? NormalizeOptionalName(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string NormalizeSymbol(string symbol)
        {
            var trimmed = symbol.Trim();
            if (trimmed.EndsWith(".0", StringComparison.Ordinal) &&
                trimmed.Length > 2 &&
                trimmed[..^2].All(char.IsDigit))
                trimmed = trimmed[..^2];
            return trimmed;
        }

        private static string NormalizePupilId(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            var digits = new string(raw.Trim().Where(char.IsDigit).ToArray());
            if (digits.Length == 0)
                return string.Empty;
            if (digits.Length < 9)
                return digits.PadLeft(9, '0');
            if (digits.Length > 9)
                return digits[^9..];
            return digits;
        }

        private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private List<PersonalEntitlementFileRow> ParseExcel(
            Stream stream,
            Dictionary<string, string> mapping,
            IReadOnlyList<ApprovalTypeWordingEntry> wordingEntries)
        {
            var rows = new List<PersonalEntitlementFileRow>();
            using var workbook = new XLWorkbook(stream);
            var worksheet = workbook.Worksheets.FirstOrDefault();
            if (worksheet == null)
                return rows;

            var headerRow = worksheet.Row(1);
            var headers = headerRow.CellsUsed()
                .Select(c => c.GetValue<string>()?.Trim() ?? string.Empty)
                .ToList();

            var rowNumber = 1;
            foreach (var excelRow in worksheet.RowsUsed().Skip(1))
            {
                rowNumber++;
                var values = BuildValueMap(headers, i =>
                {
                    var cell = excelRow.Cell(i + 1);
                    return cell.GetFormattedString()?.Trim()
                        ?? cell.GetValue<string>()?.Trim()
                        ?? string.Empty;
                });

                var row = BuildRow(rowNumber, values, mapping, wordingEntries);
                if (row != null)
                    rows.Add(row);
            }

            return rows;
        }

        private List<PersonalEntitlementFileRow> ParseCsv(
            Stream stream,
            Dictionary<string, string> mapping,
            IReadOnlyList<ApprovalTypeWordingEntry> wordingEntries)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var headerLine = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(headerLine))
                return [];

            var delimiter = headerLine.Contains('\t') ? '\t' : ',';
            var headers = SplitCsvLine(headerLine, delimiter)
                .Select(h => h.Trim().Trim('"'))
                .ToList();

            var rows = new List<PersonalEntitlementFileRow>();
            var rowNumber = 1;
            while (!reader.EndOfStream)
            {
                var line = reader.ReadLine();
                rowNumber++;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var cells = SplitCsvLine(line, delimiter);
                var values = BuildValueMap(headers, i => i < cells.Count ? cells[i].Trim().Trim('"') : string.Empty);
                var row = BuildRow(rowNumber, values, mapping, wordingEntries);
                if (row != null)
                    rows.Add(row);
            }

            return rows;
        }

        private static List<string> ReadCsvHeaders(Stream stream)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var headerLine = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(headerLine))
                return [];

            var delimiter = headerLine.Contains('\t') ? '\t' : ',';
            return SplitCsvLine(headerLine, delimiter)
                .Select(h => h.Trim().Trim('"'))
                .Where(h => !string.IsNullOrEmpty(h))
                .ToList();
        }

        private static Dictionary<string, string> BuildValueMap(List<string> headers, Func<int, string> getCell)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < headers.Count; i++)
            {
                var header = headers[i];
                if (string.IsNullOrEmpty(header) || values.ContainsKey(header))
                    continue;
                values[header] = getCell(i);
            }
            return values;
        }

        private PersonalEntitlementFileRow? BuildRow(
            int rowNumber,
            Dictionary<string, string> values,
            Dictionary<string, string> mapping,
            IReadOnlyList<ApprovalTypeWordingEntry> wordingEntries)
        {
            string Get(string field)
            {
                if (!mapping.TryGetValue(field, out var header) || string.IsNullOrWhiteSpace(header))
                    return string.Empty;
                return values.TryGetValue(header, out var v) ? v : string.Empty;
            }

            var kindMatch = _wordingResolver.ResolveKind(wordingEntries, Get("approval_kind"));
            var isCancellation = _wordingResolver.IsCancellation(wordingEntries, Get("approval_status"));
            var approvalKind = kindMatch.AssistantTypeName;
            var requiredFields = isCancellation
                ? wordingEntries
                    .Where(e => e.IsCancellation
                                && string.Equals(e.AssistantTypeName, approvalKind, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.SortOrder)
                    .Select(e => e.RequiredFields)
                    .FirstOrDefault()
                  ?? kindMatch.RequiredFields
                : kindMatch.RequiredFields;

            var pupilId = Get("pupil_id_number");
            var firstName = Get("pupil_first_name");
            var lastName = Get("pupil_last_name");
            var symbol = Get("institution_symbol");
            var hoursRaw = Get("hours");
            var pctRaw = Get("authority_participation_pct");
            var startRaw = Get("start_date");
            var endRaw = Get("end_date");
            var approvalRaw = Get("approval_date");
            var supportCodeMapped = mapping.ContainsKey("support_code") &&
                                    !string.IsNullOrWhiteSpace(mapping["support_code"]);
            var supportCode = supportCodeMapped ? Get("support_code") : string.Empty;

            if (string.IsNullOrWhiteSpace(pupilId) &&
                string.IsNullOrWhiteSpace(firstName) &&
                string.IsNullOrWhiteSpace(lastName) &&
                string.IsNullOrWhiteSpace(symbol) &&
                string.IsNullOrWhiteSpace(hoursRaw) &&
                string.IsNullOrWhiteSpace(Get("approval_kind")) &&
                string.IsNullOrWhiteSpace(Get("approval_status")))
                return null;

            var row = new PersonalEntitlementFileRow
            {
                RowNumber = rowNumber,
                ApprovalKind = approvalKind,
                IsCancellation = isCancellation,
                PupilIdNumber = pupilId,
                PupilFirstName = firstName,
                PupilLastName = lastName,
                InstitutionSymbol = symbol,
                InstitutionName = Get("institution_name"),
                CouncilName = Get("council_name"),
                SupportCode = supportCode,
                SupportCodeMapped = supportCodeMapped
            };

            if (!string.IsNullOrWhiteSpace(approvalRaw) && TryParseDate(approvalRaw, out var approvalDate))
                row.ApprovalDate = approvalDate;

            var missingRequired = GetMissingRequiredFields(row, requiredFields, Get, isCancellation);
            if (missingRequired.Count > 0)
            {
                var labels = GetAvailableFields();
                row.ParseError = true;
                row.ParseErrorMessage = "חסרים שדות חובה: " +
                    string.Join(", ", missingRequired.Select(f => labels.GetValueOrDefault(f, f)));
                return row;
            }

            if (isCancellation)
            {
                if (!string.IsNullOrWhiteSpace(hoursRaw) && TryParseDecimal(hoursRaw, out var cancelHours))
                    row.Hours = cancelHours;
                if (!string.IsNullOrWhiteSpace(startRaw) && TryParseDate(startRaw, out var cancelStart))
                    row.StartDate = cancelStart;
                return row;
            }

            if (!TryParseDecimal(hoursRaw, out var hours))
            {
                row.ParseError = true;
                row.ParseErrorMessage = "שעות אינן מספר תקין";
                return row;
            }

            if (!TryParseParticipationPct(pctRaw, out var pct))
            {
                row.ParseError = true;
                row.ParseErrorMessage = "אחוז השתתפות הרשות אינו מספר תקין";
                return row;
            }

            if (!TryParseDate(startRaw, out var startDate))
            {
                row.ParseError = true;
                row.ParseErrorMessage = "תאריך התחלה אינו תקין";
                return row;
            }

            if (!TryParseDate(endRaw, out var endDate))
            {
                row.ParseError = true;
                row.ParseErrorMessage = "תאריך סיום אינו תקין";
                return row;
            }

            row.Hours = hours;
            row.AuthorityParticipationPct = pct;
            row.StartDate = startDate;
            row.EndDate = endDate;
            return row;
        }

        private static List<string> GetMissingRequiredFields(
            PersonalEntitlementFileRow row,
            IReadOnlyList<string> requiredFields,
            Func<string, string> getRaw,
            bool isCancellation)
        {
            var missing = new List<string>();
            foreach (var field in requiredFields)
            {
                if (string.IsNullOrWhiteSpace(field))
                    continue;

                var key = field.Trim();
                var empty = key.ToLowerInvariant() switch
                {
                    "pupil_id_number" => string.IsNullOrWhiteSpace(row.PupilIdNumber),
                    "pupil_first_name" => string.IsNullOrWhiteSpace(row.PupilFirstName),
                    "pupil_last_name" => string.IsNullOrWhiteSpace(row.PupilLastName),
                    "institution_symbol" => string.IsNullOrWhiteSpace(row.InstitutionSymbol),
                    "institution_name" => string.IsNullOrWhiteSpace(row.InstitutionName),
                    "council_name" => string.IsNullOrWhiteSpace(row.CouncilName),
                    "hours" => string.IsNullOrWhiteSpace(getRaw("hours")),
                    "authority_participation_pct" => string.IsNullOrWhiteSpace(getRaw("authority_participation_pct")),
                    "start_date" => string.IsNullOrWhiteSpace(getRaw("start_date")),
                    "end_date" => string.IsNullOrWhiteSpace(getRaw("end_date")),
                    "approval_date" => !row.ApprovalDate.HasValue && string.IsNullOrWhiteSpace(getRaw("approval_date")),
                    "support_code" => string.IsNullOrWhiteSpace(row.SupportCode),
                    "approval_kind" => string.IsNullOrWhiteSpace(getRaw("approval_kind")),
                    "approval_status" => string.IsNullOrWhiteSpace(getRaw("approval_status")),
                    "framework" => false, // Excel import has no framework column mapping
                    _ => string.IsNullOrWhiteSpace(getRaw(key))
                };

                // Cancellation rows often omit hours/dates — only enforce listed keys.
                if (empty)
                    missing.Add(key);
            }

            _ = isCancellation;
            return missing;
        }

        private static bool TryParseDecimal(string raw, out decimal value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var cleaned = raw.Trim().Replace("%", string.Empty, StringComparison.Ordinal).Replace(",", string.Empty);
            return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
                   || decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.GetCultureInfo("he-IL"), out value);
        }

        /// <summary>
        /// Parses municipality participation. Handles "30%", "30", and Excel fraction 0.30.
        /// </summary>
        private static bool TryParseParticipationPct(string raw, out decimal value)
        {
            value = 0;
            if (!TryParseDecimal(raw, out var parsed))
                return false;

            // Excel percentage cells often surface as 0–1 fractions when not formatted with %
            if (parsed > 0 && parsed <= 1 && !raw.Contains('%', StringComparison.Ordinal))
                parsed *= 100m;

            value = Round2(parsed);
            return true;
        }

        private static bool TryParseDate(string raw, out DateOnly date)
        {
            date = default;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var trimmed = raw.Trim();
            string[] formats =
            [
                "dd/MM/yyyy",
                "d/M/yyyy",
                "dd/MM/yy",
                "d/M/yy",
                "yyyy-MM-dd",
                "dd-MM-yyyy",
                "d-M-yyyy"
            ];

            if (DateOnly.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                return true;

            if (DateOnly.TryParse(trimmed, CultureInfo.GetCultureInfo("he-IL"), DateTimeStyles.None, out date))
                return true;

            if (DateOnly.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                return true;

            // Excel serial date as number
            if (double.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var oa) &&
                oa > 20000 && oa < 80000)
            {
                try
                {
                    date = DateOnly.FromDateTime(DateTime.FromOADate(oa));
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        private static List<string> SplitCsvLine(string line, char delimiter)
        {
            var result = new List<string>();
            var current = new StringBuilder();
            var inQuotes = false;

            foreach (var ch in line)
            {
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                    continue;
                }

                if (ch == delimiter && !inQuotes)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    continue;
                }

                current.Append(ch);
            }

            result.Add(current.ToString());
            return result;
        }
    }
}
