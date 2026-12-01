using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using PetelAssistants.Api.DTOs;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace PetelAssistants.Api.Services
{
    public class PersonalApprovalsPdfParser
    {
        private const long MaxFileBytes = 20 * 1024 * 1024;
        private static readonly Regex DateRegex = new(@"\d{2}/\d{2}/\d{4}", RegexOptions.Compiled);

        private readonly ApprovalTypeWordingResolver _wordingResolver;

        public PersonalApprovalsPdfParser(ApprovalTypeWordingResolver wordingResolver)
        {
            _wordingResolver = wordingResolver;
        }

        private sealed class TextRun
        {
            public double Y { get; init; }
            public double X { get; init; }
            public string Text { get; init; } = string.Empty;
        }

        public async Task<PersonalApprovalsPdfConvertResult> ConvertToExcelAsync(
            Stream pdfStream,
            string? originalFileName,
            CancellationToken cancellationToken = default)
        {
            if (pdfStream.CanSeek)
                pdfStream.Position = 0;

            using var ms = new MemoryStream();
            await pdfStream.CopyToAsync(ms, cancellationToken);
            if (ms.Length == 0)
                return Fail("הקובץ ריק");
            if (ms.Length > MaxFileBytes)
                return Fail("גודל הקובץ חורג מהמותר (20MB)");

            var wordingEntries = await _wordingResolver.LoadActiveAsync(cancellationToken);
            var rows = new List<PersonalApprovalRow>();
            var errors = new List<string>();

            try
            {
                ms.Position = 0;
                using var document = PdfDocument.Open(ms);
                for (var pageNumber = 1; pageNumber <= document.NumberOfPages; pageNumber++)
                {
                    var page = document.GetPage(pageNumber);
                    var pageRows = ParsePage(page, pageNumber, wordingEntries);
                    foreach (var row in pageRows)
                    {
                        rows.Add(row);
                        if (!string.IsNullOrWhiteSpace(row.Error))
                            errors.Add($"עמוד {pageNumber}: {row.Error}");
                    }
                }
            }
            catch (Exception ex)
            {
                return Fail($"שגיאה בקריאת PDF: {ex.Message}");
            }

            if (rows.Count == 0)
                return Fail("לא נמצאו עמודים בקובץ");

            var excelBytes = BuildExcel(rows, wordingEntries);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
            var fileName = $"assistant-approvals-{stamp}.xlsx";

            return new PersonalApprovalsPdfConvertResult
            {
                Success = true,
                FileName = fileName,
                ContentBase64 = Convert.ToBase64String(excelBytes),
                RowCount = rows.Count,
                ErrorCount = errors.Count,
                Errors = errors.Take(50).ToList(),
                Message = string.IsNullOrWhiteSpace(originalFileName)
                    ? null
                    : $"עובד: {originalFileName}"
            };
        }

        private static PersonalApprovalsPdfConvertResult Fail(string message) => new()
        {
            Success = false,
            Message = message,
            Errors = new List<string> { message }
        };

        private List<PersonalApprovalRow> ParsePage(
            Page page,
            int pageNumber,
            IReadOnlyList<ApprovalTypeWordingEntry> wordingEntries)
        {
            var runs = ExtractRuns(page);
            var pageText = string.Join(' ', runs.Select(r => r.Text));
            var match = _wordingResolver.ResolveFromText(wordingEntries, pageText);

            if (match.IsCancellation)
                return [ParsePersonalCancellation(runs, pageNumber, match)];

            if (string.Equals(match.AssistantTypeName, ApprovalKinds.SchoolHelp, StringComparison.OrdinalIgnoreCase))
                return ParseSchoolHelp(runs, pageNumber, match);

            return [ParsePersonalApproval(runs, pageNumber, match)];
        }

        private static PersonalApprovalRow ParsePersonalApproval(
            List<TextRun> runs,
            int pageNumber,
            ApprovalTypeWordingMatch match)
        {
            var row = new PersonalApprovalRow
            {
                PageNumber = pageNumber,
                ApprovalKind = match.AssistantTypeName,
                ApprovalStatus = ApprovalStatuses.Active
            };
            var issues = new List<string>();

            SetApprovalDate(runs, row);
            ParseLearnerLine(runs, row, issues);
            ParseStudentName(runs, row, issues);
            ParseStudentId(runs, row, issues);
            ParseInstitution(runs, row, issues);
            ParseHoursAndDates(runs, row, issues, requireEndDate: true);
            ParseParticipation(runs, row, issues);
            ParseCouncil(runs, row);

            ApplyRequiredFieldIssues(row, match.RequiredFields, issues);

            if (issues.Count > 0)
                row.Error = string.Join("; ", issues.Distinct());

            return row;
        }

        private static PersonalApprovalRow ParsePersonalCancellation(
            List<TextRun> runs,
            int pageNumber,
            ApprovalTypeWordingMatch match)
        {
            var row = new PersonalApprovalRow
            {
                PageNumber = pageNumber,
                ApprovalKind = match.AssistantTypeName,
                ApprovalStatus = ApprovalStatuses.Cancelled
            };
            var issues = new List<string>();

            SetApprovalDate(runs, row);
            ParseLearnerLine(runs, row, issues);
            ParseStudentName(runs, row, issues);
            ParseStudentId(runs, row, issues);
            ParseInstitution(runs, row, issues);
            ParseCancellationStartAndHours(runs, row, issues);
            ParseCouncil(runs, row);

            ApplyRequiredFieldIssues(row, match.RequiredFields, issues);

            if (issues.Count > 0)
                row.Error = string.Join("; ", issues.Distinct());

            return row;
        }

        private static List<PersonalApprovalRow> ParseSchoolHelp(
            List<TextRun> runs,
            int pageNumber,
            ApprovalTypeWordingMatch match)
        {
            var template = new PersonalApprovalRow
            {
                PageNumber = pageNumber,
                ApprovalKind = match.AssistantTypeName,
                ApprovalStatus = ApprovalStatuses.Active
            };
            var issues = new List<string>();

            SetApprovalDate(runs, template);
            ParseInstitution(runs, template, issues);
            ParseParticipation(runs, template, issues);
            ParseCouncil(runs, template);

            var periods = ExtractSchoolHelpPeriods(runs);
            if (periods.Count == 0)
            {
                ApplyRequiredFieldIssues(template, match.RequiredFields, issues);
                if (issues.Count == 0)
                    issues.Add("חסרים שעות ותאריכי תוקף");
                template.Error = string.Join("; ", issues.Distinct());
                return [template];
            }

            var rows = new List<PersonalApprovalRow>();
            foreach (var period in periods)
            {
                var row = new PersonalApprovalRow
                {
                    PageNumber = pageNumber,
                    ApprovalKind = match.AssistantTypeName,
                    ApprovalStatus = ApprovalStatuses.Active,
                    ApprovalDate = template.ApprovalDate,
                    CouncilName = template.CouncilName,
                    CouncilSymbol = template.CouncilSymbol,
                    InstitutionName = template.InstitutionName,
                    InstitutionSymbol = template.InstitutionSymbol,
                    ParticipationPct = template.ParticipationPct,
                    Hours = period.Hours,
                    StartDate = period.StartDate,
                    EndDate = period.EndDate
                };

                var rowIssues = new List<string>(issues);
                ApplyRequiredFieldIssues(row, match.RequiredFields, rowIssues);

                if (rowIssues.Count > 0)
                    row.Error = string.Join("; ", rowIssues.Distinct());

                rows.Add(row);
            }

            return rows;
        }

        private static void ApplyRequiredFieldIssues(
            PersonalApprovalRow row,
            IReadOnlyList<string> requiredFields,
            List<string> issues)
        {
            if (requiredFields.Count == 0)
                return;

            var labels = PersonalEntitlementFileProcessor.GetAvailableFields();
            labels["framework"] = "מסגרת";

            foreach (var field in requiredFields)
            {
                if (string.IsNullOrWhiteSpace(field))
                    continue;
                if (!IsPdfFieldMissing(row, field))
                    continue;

                var label = labels.GetValueOrDefault(field, field);
                issues.Add($"חסר {label}");
            }
        }

        private static bool IsPdfFieldMissing(PersonalApprovalRow row, string field) =>
            field.Trim().ToLowerInvariant() switch
            {
                "pupil_id_number" => string.IsNullOrWhiteSpace(row.StudentId),
                "pupil_first_name" => string.IsNullOrWhiteSpace(row.StudentFirstName),
                "pupil_last_name" => string.IsNullOrWhiteSpace(row.StudentLastName),
                "institution_symbol" => string.IsNullOrWhiteSpace(row.InstitutionSymbol),
                "institution_name" => string.IsNullOrWhiteSpace(row.InstitutionName),
                "council_name" => string.IsNullOrWhiteSpace(row.CouncilName),
                "hours" => string.IsNullOrWhiteSpace(row.Hours),
                "start_date" => string.IsNullOrWhiteSpace(row.StartDate),
                "end_date" => string.IsNullOrWhiteSpace(row.EndDate),
                "authority_participation_pct" => !row.ParticipationPct.HasValue,
                "approval_date" => string.IsNullOrWhiteSpace(row.ApprovalDate),
                "support_code" => string.IsNullOrWhiteSpace(row.SupportCode),
                "framework" => string.IsNullOrWhiteSpace(row.Framework),
                _ => false
            };

        private sealed class PeriodBlock
        {
            public string? Hours { get; init; }
            public string? StartDate { get; init; }
            public string? EndDate { get; init; }
        }

        private static List<PeriodBlock> ExtractSchoolHelpPeriods(List<TextRun> runs)
        {
            // Hours blocks top→bottom (PdfPig Y descends down the page).
            var hoursBlocks = runs
                .Select(r =>
                {
                    var m = Regex.Match(r.Text, @"בהיקף של\s+(\d{1,3}(?:\.\d+)?)\b");
                    return m.Success ? (Y: r.Y, Hours: m.Groups[1].Value) : ((double Y, string Hours)?)null;
                })
                .Where(x => x.HasValue)
                .Select(x => x!.Value)
                .OrderByDescending(x => x.Y)
                .ToList();

            if (hoursBlocks.Count == 0)
                return [];

            // Validity date pairs live near the hours lines — exclude letter/header dates.
            var minY = hoursBlocks.Min(h => h.Y) - 35;
            var maxY = hoursBlocks.Max(h => h.Y) + 35;

            // Prefer explicit מתאריך/עד pairs on a single run.
            var datePairs = runs
                .Where(r => r.Y >= minY && r.Y <= maxY)
                .Where(r =>
                    r.Text.Contains("מתאריך", StringComparison.Ordinal) ||
                    r.Text.Contains("עד תאריך", StringComparison.Ordinal))
                .Select(r =>
                {
                    var dates = DateRegex.Matches(r.Text).Select(m => m.Value).ToList();
                    return dates.Count >= 2
                        ? (Y: r.Y, Start: dates[0], End: dates[1])
                        : ((double Y, string Start, string End)?)null;
                })
                .Where(x => x.HasValue)
                .Select(x => x!.Value)
                .OrderByDescending(x => x.Y)
                .ToList();

            // Fallback: pair body dates in reading order (start/end per period).
            if (datePairs.Count < hoursBlocks.Count)
            {
                var bodyDates = runs
                    .Where(r => r.Y >= minY && r.Y <= maxY)
                    .OrderByDescending(r => r.Y)
                    .ThenBy(r => r.X)
                    .SelectMany(r => DateRegex.Matches(r.Text).Cast<Match>().Select(m => m.Value))
                    .ToList();

                datePairs = [];
                for (var i = 0; i + 1 < bodyDates.Count; i += 2)
                {
                    var hoursIdx = Math.Min(i / 2, hoursBlocks.Count - 1);
                    var (start, end) = OrderDatePair(bodyDates[i], bodyDates[i + 1]);
                    datePairs.Add((Y: hoursBlocks[hoursIdx].Y, Start: start, End: end));
                }
            }

            var periods = new List<PeriodBlock>();
            var usedDateIndexes = new HashSet<int>();

            foreach (var hours in hoursBlocks)
            {
                string? start = null;
                string? end = null;

                var bestIdx = -1;
                var bestDist = double.MaxValue;
                for (var i = 0; i < datePairs.Count; i++)
                {
                    if (usedDateIndexes.Contains(i))
                        continue;
                    var dist = Math.Abs(datePairs[i].Y - hours.Y);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestIdx = i;
                    }
                }

                if (bestIdx >= 0 && bestDist < 80)
                {
                    usedDateIndexes.Add(bestIdx);
                    (start, end) = OrderDatePair(datePairs[bestIdx].Start, datePairs[bestIdx].End);
                }

                periods.Add(new PeriodBlock
                {
                    Hours = hours.Hours,
                    StartDate = start,
                    EndDate = end
                });
            }

            return periods;
        }

        private static (string Start, string End) OrderDatePair(string a, string b)
        {
            if (DateOnly.TryParseExact(a, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var da) &&
                DateOnly.TryParseExact(b, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var db) &&
                db < da)
            {
                return (b, a);
            }

            return (a, b);
        }

        private static void SetApprovalDate(List<TextRun> runs, PersonalApprovalRow row)
        {
            var allDates = runs
                .SelectMany(r => DateRegex.Matches(r.Text).Cast<Match>().Select(m => (r.Y, Date: m.Value)))
                .OrderByDescending(x => x.Y)
                .Select(x => x.Date)
                .ToList();
            if (allDates.Count > 0)
                row.ApprovalDate = allDates[0];
        }

        private static void ParseLearnerLine(List<TextRun> runs, PersonalApprovalRow row, List<string> issues)
        {
            var learner = runs.FirstOrDefault(r =>
                r.Text.Contains("תלמיד הלומד", StringComparison.Ordinal) ||
                r.Text.Contains("תלמידה הלומדת", StringComparison.Ordinal));

            if (learner == null)
            {
                // Cancellation pages still have "קוד תומכת חינוך" near learner context
                var codeOnly = runs.FirstOrDefault(r => r.Text.Contains("קוד תומכת חינוך", StringComparison.Ordinal));
                if (codeOnly != null)
                {
                    var m = Regex.Match(codeOnly.Text, @"קוד תומכת חינוך\s+(\d{1,3})");
                    if (!m.Success)
                        m = Regex.Match(codeOnly.Text, @"\b(\d{1,3})\b");
                    if (m.Success)
                        row.SupportCode = m.Groups[1].Value;
                }

                var frameworkRun = runs.FirstOrDefault(r =>
                    r.Text.Contains("בגן", StringComparison.Ordinal) ||
                    r.Text.Contains("בכיתה", StringComparison.Ordinal) ||
                    r.Text.Contains("חינוך מיוחד", StringComparison.Ordinal));
                if (frameworkRun != null)
                {
                    if (frameworkRun.Text.Contains("בגן", StringComparison.Ordinal))
                        row.Framework = "גן";
                    else if (frameworkRun.Text.Contains("בכיתה", StringComparison.Ordinal))
                        row.Framework = "כיתה";
                    else if (frameworkRun.Text.Contains("חינוך מיוחד", StringComparison.Ordinal))
                        row.Framework = "חינוך מיוחד";
                }

                if (row.ApprovalStatus != ApprovalStatuses.Cancelled)
                    issues.Add("לא נמצאה שורת תלמיד הלומד");
                return;
            }

            if (learner.Text.Contains("בגן", StringComparison.Ordinal))
                row.Framework = "גן";
            else if (learner.Text.Contains("בכיתה", StringComparison.Ordinal))
                row.Framework = "כיתה";
            else if (learner.Text.Contains("חינוך מיוחד", StringComparison.Ordinal))
                row.Framework = "חינוך מיוחד";

            var codeMatch = Regex.Match(learner.Text, @"קוד תומכת חינוך\s+(\d{1,3})");
            if (!codeMatch.Success)
                codeMatch = Regex.Match(learner.Text, @"\s(\d{1,3})\s+לשנה");
            if (codeMatch.Success)
                row.SupportCode = codeMatch.Groups[1].Value;
            else if (row.ApprovalStatus != ApprovalStatuses.Cancelled)
                issues.Add("חסר קוד תומכת חינוך");
        }

        private static void ParseStudentName(List<TextRun> runs, PersonalApprovalRow row, List<string> issues)
        {
            string? fullName = null;
            foreach (var run in runs)
            {
                if (!TryExtractAfterLabel(run.Text, "שם", out var value))
                    continue;

                // Skip other "שם …" labels (רשות / מוסד / משפחה / פרטי).
                if (string.IsNullOrWhiteSpace(value) ||
                    value.StartsWith("רשות", StringComparison.Ordinal) ||
                    value.StartsWith("מוסד", StringComparison.Ordinal) ||
                    value.StartsWith("משפחה", StringComparison.Ordinal) ||
                    value.StartsWith("פרטי", StringComparison.Ordinal))
                    continue;

                fullName = value;
                break;
            }

            if (string.IsNullOrWhiteSpace(fullName))
            {
                issues.Add("לא נמצא שם תלמיד");
                return;
            }

            var (first, last) = SplitStudentName(fullName);
            row.StudentFirstName = first;
            row.StudentLastName = last;
            if (string.IsNullOrWhiteSpace(last))
                issues.Add("שם משפחה חסר");
        }

        internal static (string First, string Last) SplitStudentName(string fullName)
        {
            var tokens = fullName
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(StripNameTokenJunk)
                .Where(t => t.Length > 0)
                .ToList();

            if (tokens.Count == 0)
                return (string.Empty, string.Empty);
            if (tokens.Count == 1)
                return (tokens[0], string.Empty);
            if (tokens.Count == 2)
                return (tokens[0], tokens[1]);
            if (tokens.Count == 3 && tokens[1] == "בן")
                return (tokens[0], $"בן {tokens[2]}");

            return (string.Join(' ', tokens.Take(tokens.Count - 1)), tokens[^1]);
        }

        private static string StripNameTokenJunk(string token)
        {
            if (string.IsNullOrEmpty(token))
                return token;

            token = StripLeadingLabelJunk(token);
            // Trailing apostrophe/geresh left over from RTL reverse quirks
            while (token.Length > 0)
            {
                var c = token[^1];
                if (c is '\'' or '"' or '`' or '´' or '׳' or '״' or '‘' or '’' or '“' or '”')
                    token = token[..^1];
                else
                    break;
            }

            return token;
        }

        private static void ParseStudentId(List<TextRun> runs, PersonalApprovalRow row, List<string> issues)
        {
            string? id = null;
            foreach (var run in runs)
            {
                if (run.Text.Contains("ת ז", StringComparison.Ordinal) ||
                    run.Text.Contains("ת.ז", StringComparison.Ordinal) ||
                    run.Text.Contains("ת.ז.", StringComparison.Ordinal))
                {
                    var m = Regex.Match(run.Text, @"\b(\d{8,9})\b");
                    if (m.Success)
                    {
                        id = m.Groups[1].Value;
                        break;
                    }
                }
            }

            id ??= runs
                .Select(r => Regex.Match(r.Text, @"\b(\d{9})\b"))
                .FirstOrDefault(m => m.Success)?.Groups[1].Value;

            if (id == null)
                issues.Add("חסר ת.ז.");
            else
                row.StudentId = id.PadLeft(9, '0');
        }

        private static void ParseInstitution(List<TextRun> runs, PersonalApprovalRow row, List<string> issues)
        {
            // Body line is usually "במוסד {name} {6-digit}"; CC line may be "למוסד {name} {address} {7-digit}".
            // Prefer במסד, then למסד, then מוסד — never treat "מוסדית" (as in תגבור מוסדית) as an institution label.
            if (!TryFindInstitutionLine(runs, out var line, out var rest))
            {
                issues.Add("לא נמצא מוסד");
                return;
            }

            ApplyInstitutionFromText(rest, row, preferSixDigitSymbol: true);

            if (string.IsNullOrWhiteSpace(row.InstitutionSymbol) ||
                string.IsNullOrWhiteSpace(row.InstitutionName))
            {
                var nearby = runs
                    .Where(r => Math.Abs(r.Y - line.Y) < 60)
                    .OrderBy(r => Math.Abs(r.Y - line.Y))
                    .Select(r => r.Text)
                    .ToList();
                foreach (var text in nearby)
                {
                    ApplyInstitutionFromText(text, row, preferSixDigitSymbol: true);
                    if (!string.IsNullOrWhiteSpace(row.InstitutionSymbol) &&
                        !string.IsNullOrWhiteSpace(row.InstitutionName))
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(row.InstitutionSymbol))
                issues.Add("חסר סמל מוסד");
            if (string.IsNullOrWhiteSpace(row.InstitutionName))
                issues.Add("חסר שם מוסד");
        }

        private static bool TryFindInstitutionLine(
            List<TextRun> runs,
            out TextRun line,
            out string rest)
        {
            line = null!;
            rest = string.Empty;

            foreach (var label in new[] { "במוסד", "למוסד", "מוסד" })
            {
                foreach (var run in runs)
                {
                    if (!TryExtractInstitutionRest(run.Text, label, out var after))
                        continue;
                    line = run;
                    rest = after;
                    return true;
                }
            }

            return false;
        }

        private static bool TryExtractInstitutionRest(string text, string label, out string rest)
        {
            rest = string.Empty;
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(label))
                return false;

            if (TryExtractAfterLabel(text, label, out rest))
            {
                if (label == "מוסד" && rest.StartsWith("ית", StringComparison.Ordinal))
                    return false; // "מוסדית"
                return true;
            }

            var cleaned = StripLeadingLabelJunk(text);
            var idx = cleaned.IndexOf(label, StringComparison.Ordinal);
            while (idx >= 0)
            {
                var afterIdx = idx + label.Length;
                if (label == "מוסד" &&
                    afterIdx + 1 < cleaned.Length &&
                    cleaned.Substring(afterIdx, Math.Min(2, cleaned.Length - afterIdx)) == "ית")
                {
                    idx = cleaned.IndexOf(label, afterIdx, StringComparison.Ordinal);
                    continue;
                }

                if (afterIdx < cleaned.Length)
                {
                    var next = cleaned[afterIdx];
                    if (!char.IsWhiteSpace(next) && next is not (':' or '-' or '–' or '—' or '.'))
                    {
                        idx = cleaned.IndexOf(label, afterIdx, StringComparison.Ordinal);
                        continue;
                    }
                }

                // Avoid matching מוסד inside a longer Hebrew token start (e.g. mid-word).
                if (idx > 0 && ContainsHebrew(cleaned[idx - 1].ToString()) &&
                    label == "מוסד" &&
                    cleaned[idx - 1] is not ('ב' or 'ל' or 'ה' or 'ו' or 'מ' or 'ש'))
                {
                    idx = cleaned.IndexOf(label, afterIdx, StringComparison.Ordinal);
                    continue;
                }

                rest = StripLeadingLabelJunk(cleaned[afterIdx..].TrimStart(':', '-', '–', '—', '.', ' '));
                return true;
            }

            return false;
        }

        private static void ApplyInstitutionFromText(
            string rest,
            PersonalApprovalRow row,
            bool preferSixDigitSymbol = false)
        {
            if (string.IsNullOrWhiteSpace(rest))
                return;

            // Prefer an exact 6-digit symbol when the line does not also end with a 7-digit run.
            // 7-digit runs are common (leading junk digit before the real 6-digit סמל, e.g. 3+672773).
            var endNum = Regex.Match(rest, @"(\d{6,7})\s*$");
            if (endNum.Success)
            {
                var digits = endNum.Groups[1].Value;
                row.InstitutionSymbol ??= NormalizeInstitutionSymbolDigits(digits);

                var name = rest[..^digits.Length].Trim();
                name = TrimInstitutionNameNoise(name);
                if (!string.IsNullOrWhiteSpace(name) &&
                    !name.Contains("בהיקף", StringComparison.Ordinal) &&
                    !DateRegex.IsMatch(name))
                    row.InstitutionName ??= name;
                return;
            }

            var six = Regex.Match(rest, @"\b(\d{6})\b");
            if (six.Success)
            {
                row.InstitutionSymbol ??= six.Groups[1].Value;
                var name = rest.Replace(six.Groups[1].Value, " ").Trim();
                name = Regex.Replace(name, @"\s+", " ").Trim();
                name = TrimInstitutionNameNoise(name);
                if (!string.IsNullOrWhiteSpace(name) &&
                    !name.Contains("בהיקף", StringComparison.Ordinal) &&
                    !DateRegex.IsMatch(name) &&
                    !Regex.IsMatch(name, @"^\d+$"))
                    row.InstitutionName ??= name;
                return;
            }

            _ = preferSixDigitSymbol;

            if (!string.IsNullOrWhiteSpace(rest) &&
                !rest.Contains("בהיקף", StringComparison.Ordinal) &&
                !DateRegex.IsMatch(rest) &&
                ContainsHebrew(rest))
            {
                row.InstitutionName ??= TrimInstitutionNameNoise(rest);
            }
        }

        /// <summary>
        /// Ministry letters sometimes glue a leading junk digit onto the 6-digit symbol (often "3").
        /// </summary>
        private static string NormalizeInstitutionSymbolDigits(string digits)
        {
            if (string.IsNullOrWhiteSpace(digits))
                return digits;
            digits = digits.Trim();
            if (digits.Length == 6)
                return digits;
            if (digits.Length == 7 && digits[0] == '3')
                return digits[1..];
            if (digits.Length == 7)
                return digits[1..]; // leading junk digit before סמל
            if (digits.Length > 7)
                return digits[^6..];
            return digits;
        }

        /// <summary>
        /// CC lines look like "פסגת אמיר אורן 60 חריש" — keep the school name, drop street/city tail.
        /// </summary>
        private static string TrimInstitutionNameNoise(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return name;

            name = Regex.Replace(name, @"\s+", " ").Trim();
            // Strip a trailing street-number + locality pattern: "… אורן 60 חריש"
            name = Regex.Replace(name, @"\s+\S+\s+\d{1,4}\s+\S+$", "").Trim();
            return name;
        }

        private static void ParseHoursAndDates(
            List<TextRun> runs,
            PersonalApprovalRow row,
            List<string> issues,
            bool requireEndDate)
        {
            var line = runs.FirstOrDefault(r =>
                r.Text.Contains("בהיקף", StringComparison.Ordinal) &&
                r.Text.Contains("מתאריך", StringComparison.Ordinal));

            line ??= runs.FirstOrDefault(r => r.Text.Contains("בהיקף", StringComparison.Ordinal));

            if (line == null)
            {
                issues.Add("חסרים תאריכי תוקף");
                return;
            }

            var hoursMatch = Regex.Match(line.Text, @"בהיקף של\s+(\d{1,3}(?:\.\d+)?)\b");
            if (hoursMatch.Success)
                row.Hours = hoursMatch.Groups[1].Value;

            var combined = line.Text;
            if (!DateRegex.IsMatch(combined) || !combined.Contains("מתאריך", StringComparison.Ordinal))
            {
                combined = string.Join(' ', runs
                    .Where(r => Math.Abs(r.Y - line.Y) < 55)
                    .OrderByDescending(r => r.Y)
                    .Select(r => r.Text));
            }

            var dates = DateRegex.Matches(combined).Select(m => m.Value).ToList();
            if (dates.Count >= 2)
            {
                row.StartDate = dates[0];
                row.EndDate = dates[1];
            }
            else if (dates.Count == 1)
            {
                row.StartDate = dates[0];
            }

            if (string.IsNullOrWhiteSpace(row.StartDate) ||
                (requireEndDate && string.IsNullOrWhiteSpace(row.EndDate)))
                issues.Add("חסרים תאריכי תוקף");
        }

        private static void ParseCancellationStartAndHours(
            List<TextRun> runs,
            PersonalApprovalRow row,
            List<string> issues)
        {
            var hoursLine = runs.FirstOrDefault(r => r.Text.Contains("בהיקף", StringComparison.Ordinal));
            if (hoursLine != null)
            {
                var hoursMatch = Regex.Match(hoursLine.Text, @"בהיקף של\s+(\d{1,3}(?:\.\d+)?)\b");
                if (hoursMatch.Success)
                    row.Hours = hoursMatch.Groups[1].Value;
            }

            var startLine = runs.FirstOrDefault(r =>
                r.Text.Contains("תחילת הביטול", StringComparison.Ordinal) ||
                (r.Text.Contains("הביטול", StringComparison.Ordinal) && r.Text.Contains("מתאריך", StringComparison.Ordinal)));

            startLine ??= runs.FirstOrDefault(r => r.Text.Contains("מתאריך", StringComparison.Ordinal));

            if (startLine != null)
            {
                var dates = DateRegex.Matches(startLine.Text).Select(m => m.Value).ToList();
                if (dates.Count == 0)
                {
                    dates = runs
                        .Where(r => Math.Abs(r.Y - startLine.Y) < 40)
                        .SelectMany(r => DateRegex.Matches(r.Text).Cast<Match>().Select(m => m.Value))
                        .ToList();
                }

                if (dates.Count > 0)
                    row.StartDate = dates[0];
            }

            if (string.IsNullOrWhiteSpace(row.StartDate))
                issues.Add("חסר תאריך תחילת ביטול");
        }

        private static void ParseParticipation(List<TextRun> runs, PersonalApprovalRow row, List<string> issues)
        {
            var pct = runs
                .Select(r => Regex.Match(r.Text, @"\b(\d{1,3})%"))
                .FirstOrDefault(m => m.Success);

            if (pct is not { Success: true })
            {
                issues.Add("חסר אחוז השתתפות");
                return;
            }

            if (decimal.TryParse(pct.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                row.ParticipationPct = value;
            else
                issues.Add("אחוז השתתפות לא תקין");
        }

        private static void ParseCouncil(List<TextRun> runs, PersonalApprovalRow row)
        {
            var line = runs.FirstOrDefault(r =>
                r.Text.Contains("מקומית", StringComparison.Ordinal) ||
                (StripLeadingLabelJunk(r.Text).StartsWith("אל ", StringComparison.Ordinal) && ContainsHebrew(r.Text)));

            if (line != null)
            {
                var name = StripLeadingLabelJunk(line.Text);
                if (name.StartsWith("אל ", StringComparison.Ordinal))
                    name = name["אל ".Length..].Trim();
                name = RepairCouncilName(name);

                if (!name.Contains("מועצה", StringComparison.Ordinal) && name.Contains("מקומית", StringComparison.Ordinal))
                {
                    var locality = name
                        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .FirstOrDefault(p => p is not ("מקומית" or "מ" or "מועצה" or "אל"));
                    name = locality != null ? $"מועצה מקומית {locality}" : $"מועצה {name}";
                }

                row.CouncilName = name;

                row.CouncilSymbol = runs
                    .Where(r => r.Y < line.Y && line.Y - r.Y < 40 && Regex.IsMatch(r.Text.Trim(), @"^\d{7,8}$"))
                    .OrderByDescending(r => r.Y)
                    .Select(r => r.Text.Trim())
                    .FirstOrDefault();
            }

            row.CouncilSymbol ??= runs
                .Where(r => Regex.IsMatch(r.Text.Trim(), @"^\d{7,8}$"))
                .Select(r => r.Text.Trim())
                .FirstOrDefault();
        }

        private static string RepairCouncilName(string name)
        {
            name = Regex.Replace(name, @"\s+", " ").Trim();
            name = Regex.Replace(name, @"\bמ\s+מקומית\b", "מועצה מקומית");
            name = Regex.Replace(name, @"מקומית\s+מ\b", "מקומית");
            if (name.StartsWith("מ ", StringComparison.Ordinal))
                name = name[2..].Trim();
            return name;
        }

        /// <summary>
        /// Match a Hebrew field label that may be preceded by PDF junk
        /// (ASCII/Unicode apostrophe, geresh/gershayim, quotes, bullets).
        /// </summary>
        private static bool TryExtractAfterLabel(string text, string label, out string value)
        {
            value = string.Empty;
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(label))
                return false;

            var cleaned = StripLeadingLabelJunk(text);
            if (!cleaned.StartsWith(label, StringComparison.Ordinal))
                return false;

            if (cleaned.Length > label.Length)
            {
                var next = cleaned[label.Length];
                if (!char.IsWhiteSpace(next) && next is not (':' or '-' or '–' or '—' or '.'))
                    return false; // e.g. "שמות" must not match "שם"
            }

            value = StripLeadingLabelJunk(cleaned[label.Length..].TrimStart(':', '-', '–', '—', '.', ' '));
            return true;
        }

        private static string StripLeadingLabelJunk(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            var i = 0;
            while (i < text.Length)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c) ||
                    c is '\'' or '"' or '`' or '´' or '*' or '·' or '•' or
                        '׳' or '״' or '‘' or '’' or '“' or '”' or
                        '[' or '(' or '{' or '‹' or '«' or '‚' or '„')
                {
                    i++;
                    continue;
                }

                break;
            }

            return i == 0 ? text : text[i..];
        }

        private static List<TextRun> ExtractRuns(Page page)
        {
            var letters = page.Letters
                .Select(l => (
                    Y: (l.GlyphRectangle.Bottom + l.GlyphRectangle.Top) / 2.0,
                    X: l.GlyphRectangle.Left,
                    W: l.GlyphRectangle.Width,
                    Ch: DecodeChar(l.Value)
                ))
                .Where(l => l.Ch.Length > 0)
                .OrderByDescending(l => l.Y)
                .ThenBy(l => l.X)
                .ToList();

            var runs = new List<TextRun>();
            if (letters.Count == 0)
                return runs;

            var clusters = new List<List<(double Y, double X, double W, string Ch)>>();
            foreach (var letter in letters)
            {
                var cluster = clusters.Count > 0 ? clusters[^1] : null;
                if (cluster == null || Math.Abs(cluster.Average(c => c.Y) - letter.Y) > 5.0)
                    clusters.Add(new List<(double, double, double, string)> { letter });
                else
                    cluster.Add(letter);
            }

            foreach (var cluster in clusters)
            {
                var ordered = cluster.OrderBy(c => c.X).ToList();
                var sb = new StringBuilder();
                double? lastRight = null;
                var startX = ordered[0].X;
                foreach (var c in ordered)
                {
                    if (lastRight.HasValue && c.X - lastRight.Value > 3.5)
                        sb.Append(' ');
                    sb.Append(c.Ch);
                    lastRight = c.X + Math.Max(c.W, 1);
                }

                var text = NormalizeRunText(sb.ToString());
                if (!string.IsNullOrWhiteSpace(text))
                {
                    runs.Add(new TextRun
                    {
                        Y = cluster.Average(c => c.Y),
                        X = startX,
                        Text = text
                    });
                }
            }

            return runs;
        }

        private static string DecodeChar(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            var sb = new StringBuilder(value.Length);
            foreach (var c in value)
            {
                var o = (int)c;
                if (o >= 0x02A0 && o <= 0x02BA)
                    sb.Append((char)(o + 0x330));
                else if (o < 32)
                    continue;
                else
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static string NormalizeRunText(string raw)
        {
            raw = Regex.Replace(raw, @"(\d{2}/\d{2}/\d{4})", " $1 ");
            raw = Regex.Replace(raw, @"(\d{1,3}%)", " $1 ");
            raw = Regex.Replace(raw, @"(\d{5,9})", " $1 ");
            raw = Regex.Replace(raw, @"\s+", " ").Trim();
            if (string.IsNullOrEmpty(raw))
                return raw;

            var tokens = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(t => ContainsHebrew(t) ? Reverse(t) : t)
                .Reverse()
                .ToArray();

            return string.Join(' ', tokens);
        }

        private static string Reverse(string s)
        {
            var chars = s.ToCharArray();
            Array.Reverse(chars);
            return new string(chars);
        }

        private static bool ContainsHebrew(string text) =>
            text.Any(c => c is >= '\u05D0' and <= '\u05EA');

        private byte[] BuildExcel(
            List<PersonalApprovalRow> rows,
            IReadOnlyList<ApprovalTypeWordingEntry> wordingEntries)
        {
            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add("אישורים");

            string[] headers =
            {
                "סוג אישור",
                "סטטוס",
                "תאריך אישור",
                "שם רשות",
                "סמל רשות",
                "שם פרטי",
                "שם משפחה",
                "ת.ז. תלמיד",
                "קוד תומכת חינוך",
                "מסגרת",
                "שם מוסד",
                "סמל מוסד",
                "שעות",
                "מתאריך",
                "עד תאריך",
                "השתתפות הרשות"
            };

            for (var i = 0; i < headers.Length; i++)
                ws.Cell(1, i + 1).Value = headers[i];

            ws.Row(1).Style.Font.Bold = true;

            var r = 2;
            foreach (var row in rows)
            {
                var isCancel = string.Equals(
                    row.ApprovalStatus, ApprovalStatuses.Cancelled, StringComparison.Ordinal);
                ws.Cell(r, 1).Value = _wordingResolver.ToExcelLabel(
                    wordingEntries, row.ApprovalKind, isCancel);
                ws.Cell(r, 2).Value = row.ApprovalStatus;
                ws.Cell(r, 3).Value = row.ApprovalDate ?? "";
                ws.Cell(r, 4).Value = row.CouncilName ?? "";
                ws.Cell(r, 5).Value = row.CouncilSymbol ?? "";
                ws.Cell(r, 6).Value = row.StudentFirstName ?? "";
                ws.Cell(r, 7).Value = row.StudentLastName ?? "";
                ws.Cell(r, 8).Value = row.StudentId ?? "";
                ws.Cell(r, 9).Value = row.SupportCode ?? "";
                ws.Cell(r, 10).Value = row.Framework ?? "";
                ws.Cell(r, 11).Value = row.InstitutionName ?? "";
                ws.Cell(r, 12).Value = row.InstitutionSymbol ?? "";
                ws.Cell(r, 13).Value = row.Hours ?? "";
                ws.Cell(r, 14).Value = row.StartDate ?? "";
                ws.Cell(r, 15).Value = row.EndDate ?? "";
                if (row.ParticipationPct.HasValue)
                {
                    ws.Cell(r, 16).Value = row.ParticipationPct.Value / 100m;
                    ws.Cell(r, 16).Style.NumberFormat.Format = "0%";
                }
                else
                {
                    ws.Cell(r, 16).Value = "";
                }
                r++;
            }

            ws.Columns().AdjustToContents();

            using var outStream = new MemoryStream();
            workbook.SaveAs(outStream);
            return outStream.ToArray();
        }
    }
}
