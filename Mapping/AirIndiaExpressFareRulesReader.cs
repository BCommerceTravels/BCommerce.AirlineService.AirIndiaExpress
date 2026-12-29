using System.Net;
using System.Text.RegularExpressions;
using BCommerce.AirlineService.AirIndiaExpress.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>
    /// Reads the rule text out of a <c>POST api/nsk/v1/resources/settings</c> answer for one product class (design doc §7):
    /// <c>data.data</c> holds the rules as plain text with CRLF line breaks. The text comes back as plain text (any
    /// supplier HTML is reduced to its words; the caller encodes it when drawing).
    /// </summary>
    internal static class AirIndiaExpressFareRulesReader
    {
        private const string LineBreak = "\n";
        private const string ParagraphBreak = "\n\n";
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

        private static readonly Regex LineBreakTags = new(@"<\s*(br\s*/?|/\s*p|/\s*div|/\s*li|/\s*tr)\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled, RegexTimeout);
        private static readonly Regex AnyTag = new(@"<[^>]*>", RegexOptions.Compiled, RegexTimeout);
        private static readonly Regex BlankLines = new(@"\n\s*\n(\s*\n)+", RegexOptions.Compiled, RegexTimeout);

        /// <summary>The rule text of the class; empty when the answer holds none.</summary>
        internal static string ReadText(NavitaireResourceSetting? setting) =>
            string.IsNullOrWhiteSpace(setting?.Data) ? string.Empty : Plain(setting.Data);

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
