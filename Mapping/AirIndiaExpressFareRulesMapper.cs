using System.Net;
using System.Text;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.Shared;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>
    /// One <see cref="FareRule"/> per journey (design doc §7), its HTML drawn in the accordion design CoreFares and Amadeus
    /// use (owner 2026-12-17: every supplier's rules look the same): a blue title bar "I5 | DEL-BOM | fare type", then one
    /// open panel with the rule text. Native <c>&lt;details&gt;</c>, no script; every supplier value is HTML-encoded.
    /// </summary>
    internal static class AirIndiaExpressFareRulesMapper
    {
        internal const string PanelTitle = "Fare Rules";
        private const string RouteSeparator = "-";

        private const string AccordionOpen =
            "<div class='fare-rule-accordion' style='margin-bottom:16px;font-family:Arial,Helvetica,sans-serif;border:1px solid #d0d7e2;border-radius:6px;overflow:hidden;'>";
        private const string TitleOpen = "<div class='fare-rule-title' style='background:#18407B;color:#fff;padding:10px 14px;font-size:14px;'>";
        private const string TitleSeparator = " &nbsp;|&nbsp; ";
        private const string PanelOpen = "<details class='fare-rule-panel' open style='border-top:1px solid #e2e6ee;'>";
        private const string SummaryOpen =
            "<summary style='cursor:pointer;list-style:none;padding:9px 14px;background:#eef2f8;font-weight:bold;font-size:13px;color:#18407B;'>";
        private const string TextOpen = "<pre style='white-space:pre-wrap;font-size:12px;margin:0;padding:10px 14px;background:#fff;'>";

        /// <summary>The rule of the journey flown by <paramref name="group"/> (the cached flight group), with its plain rule text.</summary>
        internal static FareRule Map(FlightInfo[] group, string ruleText)
        {
            var first = group.First(f => f != null);
            var last = group.Last(f => f != null);
            string origin = Code(first.Origin?.AirportCode);
            string destination = Code(last.Destination?.AirportCode);
            string route = origin.Length > 0 && destination.Length > 0 ? origin + RouteSeparator + destination : origin + destination;

            return new FareRule
            {
                Origin = origin,
                Destination = destination,
                Airline = AirIndiaExpressConstants.CarrierCode,
                FareBasisCode = string.Empty, // search does not keep the fare basis
                FareRestriction = string.Empty,
                FareRuleKeyValue = string.Empty,
                FareInfoRef = string.Empty,
                FareRuleDetail = Accordion(route, (first.SegmentFareType ?? string.Empty).Trim(), ruleText)
            };
        }

        private static string Accordion(string route, string fareType, string ruleText)
        {
            var html = new StringBuilder(AccordionOpen).Append(TitleOpen)
                .Append("<strong>").Append(Encode(AirIndiaExpressConstants.CarrierCode)).Append("</strong>");
            foreach (var part in new[] { route, fareType }.Where(part => part.Length > 0))
            {
                html.Append(TitleSeparator).Append("<span>").Append(Encode(part)).Append("</span>");
            }

            return html.Append("</div>")
                .Append(PanelOpen).Append(SummaryOpen).Append(PanelTitle).Append("</summary>")
                .Append(TextOpen).Append(Encode(ruleText)).Append("</pre>")
                .Append("</details></div>")
                .ToString();
        }

        private static string Code(string? value) => (value ?? string.Empty).Trim().ToUpperInvariant();

        private static string Encode(string value) => WebUtility.HtmlEncode(value);
    }
}
