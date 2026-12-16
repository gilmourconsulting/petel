using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.DTOs;
using PetelAssistants.Api.Models;

namespace PetelAssistants.Api.Services
{
    public partial class SalaryFileProcessor
    {
        public static readonly string[] BatchRequiredFields =
            ["national_id", "department_id", "position_percentage", "total_salary", "period"];

        public static string? ValidateBatchMapping(Dictionary<string, string> mapping)
        {
            var error = ValidateMapping(mapping);
            if (error != null)
                return error;

            if (!mapping.TryGetValue("period", out var periodHeader) || string.IsNullOrWhiteSpace(periodHeader))
                return $"יש למפות את השדה: {GetAvailableFields().GetValueOrDefault("period", "period")}";

            return null;
        }

        public static List<string> MissingRequiredFieldLabels(
            IEnumerable<string> fileHeaders,
            Dictionary<string, string>? systemToHeader)
        {
            var labels = new List<string>();
            var headers = fileHeaders.ToList();
            foreach (var field in BatchRequiredFields)
            {
                var header = systemToHeader != null && systemToHeader.TryGetValue(field, out var mapped)
                    ? mapped
                    : null;
                var present = !string.IsNullOrWhiteSpace(header) &&
                              headers.Any(h => string.Equals(h, header, StringComparison.OrdinalIgnoreCase));
                if (!present)
                    labels.Add(GetAvailableFields().GetValueOrDefault(field, field));
            }

            return labels;
        }

        public async Task<SalaryBatchOutcome> ProcessBatchAsync(
            int entityId,
            int? userId,
            IReadOnlyList<IFormFile> files,
            Dictionary<string, string> mapping,
            bool replaceConfirmed,
            bool idIncludesCheckDigit)
        {
            if (files.Count == 0)
                throw new InvalidOperationException("לא הועלו קבצים");
            if (files.Count > MaxBatchFiles)
                throw new InvalidOperationException($"ניתן להעלות עד {MaxBatchFiles} קבצים");

            var errors = new List<string>();
            var warnings = new List<string>();
            var prepared = new List<PreparedSalaryRow>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in files)
            {
                var fileName = Path.GetFileName(file.FileName);
                if (file.Length > MaxFileBytes)
                {
                    errors.Add($"{fileName}: הקובץ גדול מ-10MB");
                    continue;
                }

                List<SalaryFileRow> rows;
                try
                {
                    rows = ParseFile(file, mapping);
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException)
                {
                    errors.Add($"{fileName}: {ex.Message}");
                    continue;
                }

                foreach (var row in rows)
                {
                    if (row.ParseError)
                    {
                        errors.Add($"{fileName} שורה {row.RowNumber}: {row.ParseErrorMessage}");
                        continue;
                    }

                    if (row.PeriodYear < 2000 || row.PeriodMonth is < 1 or > 12)
                    {
                        errors.Add($"{fileName} שורה {row.RowNumber}: תקופה לא תקינה");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(row.NationalId))
                    {
                        errors.Add($"{fileName} שורה {row.RowNumber}: תעודת זהות חסרה");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(row.DepartmentId))
                    {
                        errors.Add($"{fileName} שורה {row.RowNumber}: מזהה מחלקה חסר");
                        continue;
                    }

                    var (normalizedId, hasWarning, warningMessage) =
                        IsraeliIdHelper.NormalizeForImport(row.NationalId, idIncludesCheckDigit);
                    if (string.IsNullOrEmpty(normalizedId))
                    {
                        errors.Add($"{fileName} שורה {row.RowNumber}: תעודת זהות לא תקינה");
                        continue;
                    }

                    var departmentId = row.DepartmentId.Trim();
                    var key = $"{row.PeriodYear}|{row.PeriodMonth}|{normalizedId}|{departmentId}";
                    if (!seenKeys.Add(key))
                    {
                        errors.Add($"{fileName} שורה {row.RowNumber}: רשומה כפולה בהעלאה");
                        continue;
                    }

                    prepared.Add(new PreparedSalaryRow
                    {
                        FileName = fileName,
                        RowNumber = row.RowNumber,
                        PeriodYear = row.PeriodYear,
                        PeriodMonth = row.PeriodMonth,
                        NationalId = normalizedId,
                        DepartmentId = departmentId,
                        DepartmentName = string.IsNullOrWhiteSpace(row.DepartmentName) ? null : row.DepartmentName.Trim(),
                        PositionPercentage = row.PositionPercentage,
                        TotalSalary = row.TotalSalary,
                        HasIdWarning = hasWarning,
                        WarningMessage = warningMessage
                    });
                }
            }

            if (prepared.Count == 0)
            {
                return new SalaryBatchOutcome
                {
                    Errors = errors,
                    Warnings = warnings,
                    UserName = await GetUserNameAsync(userId)
                };
            }

            var conflicts = await FindConflictsAsync(prepared);
            if (conflicts.Count > 0 && !replaceConfirmed)
            {
                return new SalaryBatchOutcome
                {
                    NeedsConfirmation = true,
                    Conflicts = conflicts,
                    Errors = errors,
                    Warnings = warnings,
                    UserName = await GetUserNameAsync(userId)
                };
            }

            var userName = await GetUserNameAsync(userId);
            var now = DateTime.UtcNow;
            var logs = new List<SalaryBatchLogLine>();
            var created = 0;

            foreach (var periodGroup in prepared.GroupBy(r => (r.PeriodYear, r.PeriodMonth)))
            {
                var (periodYear, periodMonth) = periodGroup.Key;
                var fileNames = periodGroup.Select(r => r.FileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var process = new SalaryUploadProcess
                {
                    EntityId = entityId,
                    PeriodYear = periodYear,
                    PeriodMonth = periodMonth,
                    Source = "manual",
                    FileName = TrimFileName(string.Join(", ", fileNames)),
                    CreatedAt = now,
                    UserId = userId,
                    UpdatedAt = now,
                    UpdateUser = userId
                };
                _context.SalaryUploadProcesses.Add(process);
                await _context.SaveChangesAsync();

                await DeleteDepartmentsAsync(
                    periodYear,
                    periodMonth,
                    periodGroup.Select(r => r.DepartmentId).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    userId,
                    now);

                var inserted = new List<PreparedSalaryRow>();
                foreach (var row in periodGroup)
                {
                    try
                    {
                        var salary = new Salary
                        {
                            EntityId = entityId,
                            PeriodYear = periodYear,
                            PeriodMonth = periodMonth,
                            NationalId = row.NationalId,
                            DepartmentId = row.DepartmentId,
                            DepartmentName = row.DepartmentName,
                            PositionPercentage = row.PositionPercentage,
                            TotalSalary = row.TotalSalary,
                            HasIdWarning = row.HasIdWarning,
                            ProcessId = process.Id,
                            CreatedAt = now,
                            UserId = userId,
                            UpdatedAt = now,
                            UpdateUser = userId
                        };
                        _context.Salaries.Add(salary);
                        await _context.SaveChangesAsync();
                        inserted.Add(row);
                        created++;

                        if (row.HasIdWarning && row.WarningMessage != null)
                        {
                            _context.SalaryUploadWarnings.Add(new SalaryUploadWarning
                            {
                                EntityId = entityId,
                                ProcessId = process.Id,
                                SalaryId = salary.Id,
                                WarningType = "invalid_id_checksum",
                                Message = row.WarningMessage,
                                CreatedAt = now,
                                UserId = userId,
                                UpdatedAt = now,
                                UpdateUser = userId
                            });
                            await _context.SaveChangesAsync();
                            warnings.Add($"{row.FileName} שורה {row.RowNumber}: {row.WarningMessage}");
                        }
                    }
                    catch (DbUpdateException ex)
                    {
                        _logger.LogWarning(ex, "Duplicate or DB error on salary batch row {Row}", row.RowNumber);
                        errors.Add($"{row.FileName} שורה {row.RowNumber}: רשומה כפולה או שגיאת מסד נתונים");
                        _context.ChangeTracker.Clear();
                    }
                }

                await MatchPersonsAndAllocationsForProcessAsync(process.Id, userId);
                await AttachExistingPeriodRowsAsync(periodYear, periodMonth, process.Id);

                var periodQuery = _context.Salaries.AsNoTracking().Where(s => s.ProcessId == process.Id);
                var periodCount = await periodQuery.CountAsync();
                var periodSum = periodCount == 0 ? 0m : await periodQuery.SumAsync(s => s.TotalSalary);
                var processToUpdate = await _context.SalaryUploadProcesses.FindAsync(process.Id);
                if (processToUpdate != null)
                {
                    processToUpdate.RowCount = periodCount;
                    processToUpdate.TotalSalarySum = periodSum;
                    processToUpdate.UpdatedAt = DateTime.UtcNow;
                    processToUpdate.UpdateUser = userId;
                    await _context.SaveChangesAsync();
                }

                await _comparisonService.RebuildSalaryProcessAsync(process.Id, userId);

                foreach (var fileGroup in inserted.GroupBy(r => r.FileName, StringComparer.OrdinalIgnoreCase))
                {
                    var departments = fileGroup
                        .GroupBy(r => r.DepartmentId, StringComparer.OrdinalIgnoreCase)
                        .Select(g =>
                        {
                            var name = g.Select(r => r.DepartmentName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
                            return string.IsNullOrWhiteSpace(name) ? g.Key : $"{g.Key} {name}";
                        });
                    var departmentText = string.Join(", ", departments);
                    var log = new SalaryUploadFileLog
                    {
                        EntityId = entityId,
                        FileName = TrimFileName(fileGroup.Key),
                        PeriodYear = periodYear,
                        PeriodMonth = periodMonth,
                        Departments = departmentText,
                        RecordCount = fileGroup.Count(),
                        ProcessId = process.Id,
                        CreatedAt = now,
                        UserId = userId,
                        UpdatedAt = now,
                        UpdateUser = userId
                    };
                    _context.SalaryUploadFileLogs.Add(log);
                    logs.Add(new SalaryBatchLogLine
                    {
                        FileName = log.FileName,
                        PeriodYear = periodYear,
                        PeriodMonth = periodMonth,
                        Departments = departmentText,
                        RecordCount = log.RecordCount,
                        CreatedAt = now,
                        UserName = userName
                    });
                }

                await _context.SaveChangesAsync();
            }

            return new SalaryBatchOutcome
            {
                Created = created,
                Logs = logs,
                Errors = errors,
                Warnings = warnings,
                UserName = userName
            };
        }

        private async Task<List<SalaryBatchConflict>> FindConflictsAsync(List<PreparedSalaryRow> prepared)
        {
            var conflicts = new List<SalaryBatchConflict>();
            foreach (var periodGroup in prepared.GroupBy(r => (r.PeriodYear, r.PeriodMonth)))
            {
                var (year, month) = periodGroup.Key;
                var existing = await _context.Salaries.AsNoTracking()
                    .Where(s => s.PeriodYear == year && s.PeriodMonth == month)
                    .Select(s => new { s.DepartmentId, s.DepartmentName })
                    .ToListAsync();
                if (existing.Count == 0)
                    continue;

                foreach (var deptGroup in periodGroup.GroupBy(r => r.DepartmentId, StringComparer.OrdinalIgnoreCase))
                {
                    var matches = existing
                        .Where(s => string.Equals(s.DepartmentId?.Trim(), deptGroup.Key, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    if (matches.Count == 0)
                        continue;

                    var name = deptGroup.Select(r => r.DepartmentName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))
                               ?? matches.Select(s => s.DepartmentName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
                    conflicts.Add(new SalaryBatchConflict
                    {
                        PeriodYear = year,
                        PeriodMonth = month,
                        DepartmentId = deptGroup.Key,
                        DepartmentName = name,
                        ExistingCount = matches.Count,
                        FileNames = deptGroup.Select(r => r.FileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                    });
                }
            }

            return conflicts
                .OrderBy(c => c.PeriodYear)
                .ThenBy(c => c.PeriodMonth)
                .ThenBy(c => c.DepartmentId, StringComparer.Ordinal)
                .ToList();
        }

        private async Task DeleteDepartmentsAsync(
            int periodYear,
            int periodMonth,
            List<string> departmentIds,
            int? userId,
            DateTime now)
        {
            var existing = await _context.Salaries
                .Where(s => s.PeriodYear == periodYear && s.PeriodMonth == periodMonth)
                .ToListAsync();
            var toDelete = existing
                .Where(s => departmentIds.Any(id =>
                    string.Equals(s.DepartmentId?.Trim(), id, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (toDelete.Count == 0)
                return;

            var salaryIds = toDelete.Select(s => s.Id).ToList();
            var warnings = await _context.SalaryUploadWarnings
                .Where(w => salaryIds.Contains(w.SalaryId))
                .ToListAsync();
            if (warnings.Count > 0)
                _context.SalaryUploadWarnings.RemoveRange(warnings);

            var voidStatusId = await _shared.Statuses.AsNoTracking()
                .Where(s => s.Object == StatusObjects.DataMismatch &&
                            s.Code == DataMismatchStatusCodes.Void &&
                            s.IsActive)
                .Select(s => (int?)s.Id)
                .FirstOrDefaultAsync();
            var mismatches = await _context.DataMismatches
                .Where(m => m.IsCurrent &&
                            m.Source == DataMismatchSources.Salary &&
                            m.SalaryId != null &&
                            salaryIds.Contains(m.SalaryId.Value))
                .ToListAsync();
            foreach (var mismatch in mismatches)
            {
                mismatch.IsCurrent = false;
                if (voidStatusId != null)
                    mismatch.StatusId = voidStatusId.Value;
                mismatch.UpdatedAt = now;
                mismatch.UpdateUser = userId;
            }

            _context.Salaries.RemoveRange(toDelete);
            await _context.SaveChangesAsync();
        }

        private async Task<string> GetUserNameAsync(int? userId)
        {
            if (userId == null)
                return string.Empty;

            var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId.Value);
            if (user == null)
                return string.Empty;

            var name = $"{user.FirstName} {user.LastName}".Trim();
            return string.IsNullOrEmpty(name) ? user.Username : name;
        }

        private static string TrimFileName(string fileName)
        {
            var name = string.IsNullOrWhiteSpace(fileName) ? "קובץ" : fileName.Trim();
            return name.Length <= 255 ? name : name[..255];
        }

        private sealed class PreparedSalaryRow
        {
            public string FileName { get; set; } = string.Empty;
            public int RowNumber { get; set; }
            public int PeriodYear { get; set; }
            public int PeriodMonth { get; set; }
            public string NationalId { get; set; } = string.Empty;
            public string DepartmentId { get; set; } = string.Empty;
            public string? DepartmentName { get; set; }
            public decimal PositionPercentage { get; set; }
            public decimal TotalSalary { get; set; }
            public bool HasIdWarning { get; set; }
            public string? WarningMessage { get; set; }
        }
    }
}
