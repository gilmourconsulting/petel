using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Components;

namespace PetelAssistants.BlazorServer.Components.Shared
{
    /// <summary>
    /// Display formatting for numbers in Razor markup. Negative values are wrapped in
    /// <c>span.num-negative</c> so the minus stays on the left and the value is red.
    /// </summary>
    public static class NumberDisplay
    {
        private const string DefaultEmpty = "—";

        public static MarkupString ToDisplay(this decimal value, string format, string suffix = "") =>
            Render(value.ToString(format) + suffix, value < 0);

        public static MarkupString ToDisplay(this decimal? value, string format, string suffix = "", string? empty = DefaultEmpty) =>
            value.HasValue ? value.Value.ToDisplay(format, suffix) : Plain(empty);

        public static MarkupString ToDisplay(this double value, string format, string suffix = "") =>
            Render(value.ToString(format) + suffix, value < 0);

        public static MarkupString ToDisplay(this double? value, string format, string suffix = "", string? empty = DefaultEmpty) =>
            value.HasValue ? value.Value.ToDisplay(format, suffix) : Plain(empty);

        public static MarkupString ToDisplay(this int value, string format, string suffix = "") =>
            Render(value.ToString(format) + suffix, value < 0);

        public static MarkupString ToDisplay(this int? value, string format, string suffix = "", string? empty = DefaultEmpty) =>
            value.HasValue ? value.Value.ToDisplay(format, suffix) : Plain(empty);

        /// <summary>Styles an already formatted number when it is negative.</summary>
        public static MarkupString FromFormatted(string text)
        {
            var trimmed = text.TrimStart('\u200E', '\u200F', '\u061C');
            var negative = trimmed.Length > 1
                && (trimmed[0] == '-' || trimmed[0] == '\u2212')
                && char.IsDigit(trimmed[1]);
            return Render(text, negative);
        }

        public static MarkupString Plain(string? text) => new(WebUtility.HtmlEncode(text ?? ""));

        /// <summary>Appends plain text, such as a unit label, after a displayed number.</summary>
        public static MarkupString WithLabel(this MarkupString number, string? label) =>
            new($"{number.Value} {WebUtility.HtmlEncode(label ?? "")}");

        private static MarkupString Render(string text, bool negative)
        {
            // A tiny negative that rounds to zero is shown as zero.
            if (!negative || !text.Any(c => c is >= '1' and <= '9'))
                return Plain(text);

            var sign = CultureInfo.CurrentCulture.NumberFormat.NegativeSign;
            var normalized = text;
            if (sign != "-" && normalized.StartsWith(sign, StringComparison.Ordinal))
                normalized = "-" + normalized[sign.Length..];
            normalized = normalized.TrimStart('\u200E', '\u200F', '\u061C');

            return new MarkupString($"<span class=\"num-negative\">{WebUtility.HtmlEncode(normalized)}</span>");
        }
    }
}
