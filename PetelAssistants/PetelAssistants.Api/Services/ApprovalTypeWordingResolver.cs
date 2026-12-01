using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.DTOs;

namespace PetelAssistants.Api.Services
{
    public class ApprovalTypeWordingEntry
    {
        public int Id { get; init; }
        public string Wording { get; init; } = string.Empty;
        public string MatchMode { get; init; } = "contains";
        public int AssistantTypeId { get; init; }
        public string AssistantTypeName { get; init; } = ApprovalKinds.StudentHelp;
        public string? AssistantTypeDisplayName { get; init; }
        public bool IsCancellation { get; init; }
        public IReadOnlyList<string> RequiredFields { get; init; } = Array.Empty<string>();
        public string? ExcelLabel { get; init; }
        public int SortOrder { get; init; }
    }

    public class ApprovalTypeWordingMatch
    {
        public int AssistantTypeId { get; init; }
        public string AssistantTypeName { get; init; } = ApprovalKinds.StudentHelp;
        public string? AssistantTypeDisplayName { get; init; }
        public bool IsCancellation { get; init; }
        public IReadOnlyList<string> RequiredFields { get; init; } = Array.Empty<string>();
        public string? ExcelLabel { get; init; }
        public string? MatchedWording { get; init; }
    }

    public class ApprovalTypeWordingResolver
    {
        public const string MatchContains = "contains";
        public const string MatchExact = "exact";

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly SharedDbContext _sharedContext;

        public ApprovalTypeWordingResolver(SharedDbContext sharedContext)
        {
            _sharedContext = sharedContext;
        }

        public async Task<IReadOnlyList<ApprovalTypeWordingEntry>> LoadActiveAsync(
            CancellationToken cancellationToken = default)
        {
            var rows = await _sharedContext.ApprovalTypeWordings.AsNoTracking()
                .Where(w => w.IsActive)
                .Join(
                    _sharedContext.AssistantTypes.AsNoTracking(),
                    w => w.AssistantTypeId,
                    t => t.Id,
                    (w, t) => new { Wording = w, Type = t })
                .OrderBy(x => x.Wording.SortOrder)
                .ThenByDescending(x => x.Wording.Wording.Length)
                .ThenBy(x => x.Wording.Id)
                .ToListAsync(cancellationToken);

            return rows.Select(x => new ApprovalTypeWordingEntry
            {
                Id = x.Wording.Id,
                Wording = x.Wording.Wording,
                MatchMode = NormalizeMatchMode(x.Wording.MatchMode),
                AssistantTypeId = x.Wording.AssistantTypeId,
                AssistantTypeName = x.Type.Name,
                AssistantTypeDisplayName = x.Type.DisplayName,
                IsCancellation = x.Wording.IsCancellation,
                RequiredFields = ParseRequiredFields(x.Wording.RequiredFields),
                ExcelLabel = x.Wording.ExcelLabel,
                SortOrder = x.Wording.SortOrder
            }).ToList();
        }

        /// <summary>
        /// Resolve from a long string (PDF page text). First match by sort_order, then longest wording.
        /// </summary>
        public ApprovalTypeWordingMatch ResolveFromText(
            IReadOnlyList<ApprovalTypeWordingEntry> entries,
            string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return DefaultPersonalMatch(entries);

            var trimmed = text.Trim();
            var source = entries.Count > 0 ? entries : BuiltInFallbackEntries;
            var match = FindBestMatch(source, trimmed, cancellationOnly: false);
            return match ?? DefaultPersonalMatch(entries);
        }

        /// <summary>
        /// Resolve assistant kind from Excel סוג אישור (ignores cancellation-only rows unless they also match as kind).
        /// Prefers exact, then contains.
        /// </summary>
        public ApprovalTypeWordingMatch ResolveKind(
            IReadOnlyList<ApprovalTypeWordingEntry> entries,
            string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return DefaultPersonalMatch(entries);

            var source = entries.Count > 0 ? entries : BuiltInFallbackEntries;
            var candidates = source.Where(e => !e.IsCancellation).ToList();
            var match = FindBestMatch(candidates, raw.Trim(), cancellationOnly: false);
            return match ?? DefaultPersonalMatch(entries);
        }

        public bool IsCancellation(
            IReadOnlyList<ApprovalTypeWordingEntry> entries,
            string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var source = entries.Count > 0 ? entries : BuiltInFallbackEntries;
            var cancelEntries = source.Where(e => e.IsCancellation).ToList();
            return FindBestMatch(cancelEntries, raw.Trim(), cancellationOnly: true) != null;
        }

        public string ToExcelLabel(
            IReadOnlyList<ApprovalTypeWordingEntry> entries,
            string assistantTypeName,
            bool isCancellation)
        {
            var preferred = entries
                .Where(e => e.IsCancellation == isCancellation
                            && string.Equals(e.AssistantTypeName, assistantTypeName, StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(e.ExcelLabel))
                .OrderBy(e => e.SortOrder)
                .ThenByDescending(e => e.Wording.Length)
                .FirstOrDefault();

            if (preferred?.ExcelLabel != null)
                return preferred.ExcelLabel;

            return ApprovalKinds.ToLabel(assistantTypeName);
        }

        public static IReadOnlyList<string> ParseRequiredFields(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return Array.Empty<string>();

            try
            {
                var list = JsonSerializer.Deserialize<List<string>>(json, JsonOptions);
                return list?
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList()
                    ?? (IReadOnlyList<string>)Array.Empty<string>();
            }
            catch (JsonException)
            {
                return Array.Empty<string>();
            }
        }

        public static string SerializeRequiredFields(IEnumerable<string>? fields)
        {
            var list = (fields ?? Enumerable.Empty<string>())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return JsonSerializer.Serialize(list);
        }

        public static string NormalizeMatchMode(string? mode)
        {
            if (string.Equals(mode, MatchExact, StringComparison.OrdinalIgnoreCase))
                return MatchExact;
            return MatchContains;
        }

        private static ApprovalTypeWordingMatch? FindBestMatch(
            IReadOnlyList<ApprovalTypeWordingEntry> entries,
            string text,
            bool cancellationOnly)
        {
            _ = cancellationOnly;

            ApprovalTypeWordingEntry? bestExact = null;
            foreach (var entry in entries.Where(e => e.MatchMode == MatchExact))
            {
                if (!string.Equals(text, entry.Wording, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (bestExact == null
                    || entry.SortOrder < bestExact.SortOrder
                    || (entry.SortOrder == bestExact.SortOrder && entry.Wording.Length > bestExact.Wording.Length))
                {
                    bestExact = entry;
                }
            }

            if (bestExact != null)
                return ToMatch(bestExact);

            ApprovalTypeWordingEntry? bestContains = null;
            foreach (var entry in entries.Where(e => e.MatchMode == MatchContains))
            {
                if (string.IsNullOrEmpty(entry.Wording))
                    continue;
                if (!text.Contains(entry.Wording, StringComparison.Ordinal)
                    && !text.Contains(entry.Wording, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (bestContains == null
                    || entry.SortOrder < bestContains.SortOrder
                    || (entry.SortOrder == bestContains.SortOrder && entry.Wording.Length > bestContains.Wording.Length))
                {
                    bestContains = entry;
                }
            }

            return bestContains == null ? null : ToMatch(bestContains);
        }

        private static ApprovalTypeWordingMatch ToMatch(ApprovalTypeWordingEntry entry) => new()
        {
            AssistantTypeId = entry.AssistantTypeId,
            AssistantTypeName = entry.AssistantTypeName,
            AssistantTypeDisplayName = entry.AssistantTypeDisplayName,
            IsCancellation = entry.IsCancellation,
            RequiredFields = entry.RequiredFields,
            ExcelLabel = entry.ExcelLabel,
            MatchedWording = entry.Wording
        };

        /// <summary>
        /// Used only when <c>approval_type_wordings</c> has no active rows (SQL not applied yet).
        /// </summary>
        private static readonly IReadOnlyList<ApprovalTypeWordingEntry> BuiltInFallbackEntries =
        [
            new()
            {
                Wording = "ביטול",
                MatchMode = MatchContains,
                AssistantTypeName = ApprovalKinds.StudentHelp,
                IsCancellation = true,
                RequiredFields = ["pupil_id_number"],
                ExcelLabel = ApprovalKinds.StudentHelpLabel,
                SortOrder = 10
            },
            new()
            {
                Wording = "בוטל",
                MatchMode = MatchContains,
                AssistantTypeName = ApprovalKinds.StudentHelp,
                IsCancellation = true,
                RequiredFields = ["pupil_id_number"],
                ExcelLabel = ApprovalKinds.StudentHelpLabel,
                SortOrder = 10
            },
            new()
            {
                Wording = "תגבור מוסדית",
                MatchMode = MatchContains,
                AssistantTypeName = ApprovalKinds.SchoolHelp,
                IsCancellation = false,
                RequiredFields =
                [
                    "institution_symbol", "hours", "start_date", "end_date", "authority_participation_pct"
                ],
                ExcelLabel = ApprovalKinds.SchoolHelpLabel,
                SortOrder = 20
            },
            new()
            {
                Wording = "תגבור מוסדי",
                MatchMode = MatchContains,
                AssistantTypeName = ApprovalKinds.SchoolHelp,
                IsCancellation = false,
                RequiredFields =
                [
                    "institution_symbol", "hours", "start_date", "end_date", "authority_participation_pct"
                ],
                ExcelLabel = ApprovalKinds.SchoolHelpLabel,
                SortOrder = 20
            },
            new()
            {
                Wording = "תגבור מוסד",
                MatchMode = MatchContains,
                AssistantTypeName = ApprovalKinds.SchoolHelp,
                IsCancellation = false,
                RequiredFields =
                [
                    "institution_symbol", "hours", "start_date", "end_date", "authority_participation_pct"
                ],
                ExcelLabel = ApprovalKinds.SchoolHelpLabel,
                SortOrder = 20
            },
            new()
            {
                Wording = "תומכת חינוך אישית",
                MatchMode = MatchContains,
                AssistantTypeName = ApprovalKinds.StudentHelp,
                IsCancellation = false,
                RequiredFields = ["pupil_id_number", "pupil_first_name", "pupil_last_name", "hours"],
                ExcelLabel = ApprovalKinds.StudentHelpLabel,
                SortOrder = 30
            }
        ];

        private static ApprovalTypeWordingMatch DefaultPersonalMatch(
            IReadOnlyList<ApprovalTypeWordingEntry> entries)
        {
            // Unmatched personal pages (no תגבור/ביטול marker): use the configured non-school
            // approval type — not a hardcoded student_help — so remapping to e.g. integration_help works.
            var personal = entries
                .Where(e => !e.IsCancellation
                            && !string.Equals(e.AssistantTypeName, ApprovalKinds.SchoolHelp, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.SortOrder)
                .ThenByDescending(e => e.Wording.Length)
                .ThenBy(e => e.Id)
                .FirstOrDefault();

            if (personal != null)
            {
                return new ApprovalTypeWordingMatch
                {
                    AssistantTypeId = personal.AssistantTypeId,
                    AssistantTypeName = personal.AssistantTypeName,
                    AssistantTypeDisplayName = personal.AssistantTypeDisplayName,
                    IsCancellation = false,
                    RequiredFields = personal.RequiredFields.Count > 0
                        ? personal.RequiredFields
                        : new[] { "pupil_id_number", "pupil_first_name", "pupil_last_name", "hours" },
                    ExcelLabel = personal.ExcelLabel
                        ?? personal.AssistantTypeDisplayName
                        ?? ApprovalKinds.StudentHelpLabel,
                    MatchedWording = null
                };
            }

            return new ApprovalTypeWordingMatch
            {
                AssistantTypeName = ApprovalKinds.StudentHelp,
                IsCancellation = false,
                RequiredFields = new[] { "pupil_id_number", "pupil_first_name", "pupil_last_name", "hours" },
                ExcelLabel = ApprovalKinds.StudentHelpLabel
            };
        }
    }
}
