using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Components;

namespace PetelAssistants.BlazorServer.Components.Shared
{
    public sealed record MeitarFilterOption(string Value, bool IsNumber);

    public sealed class MeitarFilterRequest
    {
        public required IReadOnlyList<MeitarFilterOption> Options { get; init; }
        public IReadOnlySet<string>? Selected { get; init; }
        public required Action<IReadOnlyCollection<string>?> Apply { get; init; }
        public double X { get; init; }
        public double Y { get; init; }
    }

    /// <summary>One Meitar table column: how its value is shown, filtered, sorted, and totaled.</summary>
    public sealed class MeitarColumn<T>
    {
        public required string Key { get; init; }
        public string Header { get; init; } = "";
        public bool Sortable { get; init; }
        public bool AlwaysVisible { get; init; }
        public bool IsNumber { get; private init; }
        public string? TotalFormat { get; init; }
        public Func<T, RenderFragment>? Cell { get; init; }

        private Func<T, string> TextOf { get; init; } = _ => "";
        private Func<T, IComparable?>? OrderOf { get; init; }
        private Func<T, decimal?>? NumberOf { get; init; }

        public static MeitarColumn<T> Text(string key, Func<T, string?> get, string title = "", bool sortable = false) => new()
        {
            Key = key,
            Header = title,
            Sortable = sortable,
            TextOf = row => get(row) is { } v && !string.IsNullOrWhiteSpace(v) ? v : ""
        };

        public static MeitarColumn<T> Date(string key, Func<T, DateOnly?> get, string title = "", bool sortable = false, bool alwaysVisible = false) => new()
        {
            Key = key,
            Header = title,
            Sortable = sortable,
            AlwaysVisible = alwaysVisible,
            TextOf = row => get(row)?.ToString("dd/MM/yyyy") ?? "",
            OrderOf = row => get(row)
        };

        public static MeitarColumn<T> Number(string key, Func<T, decimal?> get, string format, string suffix = "",
            string title = "", bool sortable = false, string? totalFormat = null, Func<T, RenderFragment>? cell = null) => new()
        {
            Key = key,
            Header = title,
            Sortable = sortable,
            AlwaysVisible = cell != null,
            IsNumber = true,
            TotalFormat = totalFormat,
            Cell = cell,
            TextOf = row => get(row) is { } v ? v.ToString(format) + suffix : "",
            OrderOf = row => get(row),
            NumberOf = row => get(row)
        };

        /// <summary>Displayed text, or an empty string when the row has no value.</summary>
        public string TextFor(T row) => TextOf(row);

        public bool HasValue(T row) => TextOf(row).Length > 0;

        public IComparable? OrderFor(T row) => OrderOf != null ? OrderOf(row) : TextOf(row);

        public RenderFragment Render(T row) => Cell != null
            ? Cell(row)
            : builder =>
            {
                var text = TextOf(row);
                if (text.Length == 0)
                    builder.AddContent(0, "—");
                else if (IsNumber)
                    builder.AddContent(1, NumberDisplay.FromFormatted(text));
                else
                    builder.AddContent(2, text);
            };

        public MarkupString RenderTotal(IEnumerable<T> rows) =>
            TotalFormat != null && NumberOf != null
                ? rows.Sum(r => NumberOf(r) ?? 0).ToDisplay(TotalFormat)
                : NumberDisplay.Plain("");
    }

    public abstract class MeitarColumnFilters
    {
        public const string QueryParam = "colFilters";

        public abstract bool Any { get; }
        public abstract bool IsActive(string key);
        public abstract void Clear();
        public abstract string? Serialize();
        public abstract void Restore(string? serialized);
        public abstract MeitarFilterRequest CreateRequest(string key, double x, double y);
    }

    /// <summary>Per-table column filter state: the allowed values for each filtered column.</summary>
    public sealed class MeitarColumnFilters<T> : MeitarColumnFilters
    {
        private const int MaxSerializedLength = 3000;
        private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private readonly Dictionary<string, MeitarColumn<T>> _byKey;
        private readonly Dictionary<string, HashSet<string>> _active = new();

        public MeitarColumnFilters(params MeitarColumn<T>[] columns)
        {
            Columns = columns;
            _byKey = columns.ToDictionary(c => c.Key);
        }

        public IReadOnlyList<MeitarColumn<T>> Columns { get; }

        public override bool Any => _active.Count > 0;

        public override bool IsActive(string key) => _active.ContainsKey(key);

        public override void Clear() => _active.Clear();

        private IEnumerable<T> _source = [];

        public IEnumerable<T> Apply(IEnumerable<T> rows)
        {
            _source = rows;
            return Filter(rows, null);
        }

        private IEnumerable<T> Filter(IEnumerable<T> rows, string? exceptKey)
        {
            foreach (var (key, allowed) in _active)
            {
                if (key == exceptKey)
                    continue;
                var column = _byKey[key];
                rows = rows.Where(r => allowed.Contains(column.TextFor(r)));
            }
            return rows;
        }

        public IReadOnlyList<MeitarColumn<T>> VisibleColumns { get; private set; } = [];

        /// <summary>Shows only columns with a value in at least one row, plus those marked always visible.</summary>
        public void UpdateVisibleColumns(IReadOnlyCollection<T> rows)
        {
            VisibleColumns = Columns.Where(c => c.AlwaysVisible || rows.Any(c.HasValue)).ToList();
            foreach (var key in _active.Keys.Where(k => VisibleColumns.All(c => c.Key != k)).ToList())
                _active.Remove(key);
        }

        /// <summary>Options come from the rows left by every other filter on the last <see cref="Apply"/>.</summary>
        public override MeitarFilterRequest CreateRequest(string key, double x, double y)
        {
            var column = _byKey[key];
            var options = Filter(_source, key)
                .GroupBy(column.TextFor)
                .Select(g => (Text: g.Key, Order: column.OrderFor(g.First())))
                .OrderBy(o => o.Text.Length == 0)
                .ThenBy(o => o.Order)
                .Select(o => new MeitarFilterOption(o.Text, column.IsNumber))
                .ToList();

            _active.TryGetValue(key, out var selected);
            return new MeitarFilterRequest
            {
                Options = options,
                Selected = selected,
                Apply = values =>
                {
                    if (values == null)
                        _active.Remove(key);
                    else
                        _active[key] = new HashSet<string>(values);
                },
                X = x,
                Y = y
            };
        }

        public override string? Serialize()
        {
            if (_active.Count == 0)
                return null;
            var json = JsonSerializer.Serialize(_active, JsonOptions);
            // Keep the return URL within request limits.
            return Uri.EscapeDataString(json).Length <= MaxSerializedLength ? json : null;
        }

        public override void Restore(string? serialized)
        {
            if (string.IsNullOrWhiteSpace(serialized))
                return;
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(serialized);
                if (parsed == null)
                    return;
                foreach (var (key, values) in parsed)
                {
                    if (_byKey.ContainsKey(key) && values is { Count: > 0 })
                        _active[key] = new HashSet<string>(values.Select(v => v ?? ""));
                }
            }
            catch (JsonException)
            {
            }
        }
    }
}
