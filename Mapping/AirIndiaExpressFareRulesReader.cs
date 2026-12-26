using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>
    /// Reads the rule text out of a <c>GET api/nsk/v1/fareRules/{key}</c> answer's <c>data</c>. AIX has shown no sample and
    /// no dotREZ document gives the shape (design doc §7), so the reading is defensive: <c>data</c> as a string, an array
    /// of strings, or any string under a property whose name says it is text. Keys and codes are ignored. The text comes
    /// back as plain text (supplier HTML is reduced to its words; the caller encodes it when drawing).
    /// </summary>
    internal static class AirIndiaExpressFareRulesReader
    {
        private const int MaxDepth = 8;
        private const string LineBreak = "\n";
        private const string ParagraphBreak = "\n\n";
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

        /// <summary>Parts of a property name that mark its string value as rule text.</summary>
        private static readonly string[] TextNameParts = { "text", "description", "note", "content" };

        /// <summary>Endings of a property name that hold rules ("rules", "fareRule"); "ruleNumber" is a code, not text.</summary>
        private static readonly string[] RuleNameEndings = { "rule", "rules" };

        private static readonly Regex LineBreakTags = new(@"<\s*(br\s*/?|/\s*p|/\s*div|/\s*li|/\s*tr)\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled, RegexTimeout);
        private static readonly Regex AnyTag = new(@"<[^>]*>", RegexOptions.Compiled, RegexTimeout);
        private static readonly Regex BlankLines = new(@"\n\s*\n(\s*\n)+", RegexOptions.Compiled, RegexTimeout);

        /// <summary>The rule text, paragraphs separated by a blank line; empty when the answer holds none.</summary>
        internal static string ReadText(JsonElement data)
        {
            var parts = new List<string>();
            Collect(data, isText: true, depth: 0, parts);
            return string.Join(ParagraphBreak, parts.Select(Plain).Where(p => p.Length > 0).Distinct(StringComparer.Ordinal));
        }

        /// <summary>
        /// Strings are taken when their place says they are text: <c>data</c> itself, an element of a text array, or the
        /// value of a text-named property. Objects and arrays are walked to <see cref="MaxDepth"/>.
        /// </summary>
        private static void Collect(JsonElement element, bool isText, int depth, List<string> parts)
        {
            if (depth > MaxDepth)
            {
                return;
            }

            switch (element.ValueKind)
            {
                case JsonValueKind.String when isText:
                    parts.Add(element.GetString() ?? string.Empty);
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                    {
                        Collect(item, isText, depth + 1, parts);
                    }

                    break;
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                    {
                        Collect(property.Value, IsTextName(property.Name), depth + 1, parts);
                    }

                    break;
            }
        }

        private static bool IsTextName(string name) =>
            (TextNameParts.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase))
                || RuleNameEndings.Any(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase)))
            && !name.EndsWith("Key", StringComparison.OrdinalIgnoreCase)
            && !name.EndsWith("Code", StringComparison.OrdinalIgnoreCase);

        /// <summary>Supplier text without markup: line-break tags become line breaks, other tags go, entities are decoded.</summary>
        internal static string Plain(string text)
        {
            try
            {
                string withBreaks = LineBreakTags.Replace(text.Replace("\r\n", LineBreak, StringComparison.Ordinal), LineBreak);
                string decoded = WebUtility.HtmlDecode(AnyTag.Replace(withBreaks, string.Empty));
                return BlankLines.Replace(decoded, ParagraphBreak).Trim();
            }
            catch (RegexMatchTimeoutException)
            {
                // Fail closed: text that cannot be cleaned in time is not shown (the journey then has no rule).
                return string.Empty;
            }
        }
    }
}
