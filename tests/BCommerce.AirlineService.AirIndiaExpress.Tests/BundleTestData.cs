using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    /// <summary>dotREZ bundle availability answers, shaped as AIX's sample 9 step 4 and the 2027 IX test answers.</summary>
    internal static class BundleTestData
    {
        /// <summary>The marker SSR (same code as the bundle) names it; the other SSRs are its contents.</summary>
        internal static object Bundle(string code, string journeyKey, (string Code, string Name)[] included, params (string Type, decimal Price)[] prices) => new
        {
            bundleCode = code,
            hasPrice = true,
            pricesByJourney = new Dictionary<string, object>
            {
                [journeyKey] = new
                {
                    journeyKey,
                    prices = prices.Select(p => new
                    {
                        passengerType = p.Type,
                        totalPrice = p.Price,
                        taxTotal = 0m,
                        includedSsrs = included.Select(s => new { ssrCode = s.Code, journeySsr = new { name = s.Name } }).ToArray()
                    }).ToArray()
                }
            }
        };

        /// <summary>The "no bundle" entry AIX lists first: no price and no contents.</summary>
        internal static object NoBundle(string journeyKey) => new
        {
            bundleCode = "DEL",
            hasPrice = false,
            pricesByJourney = new Dictionary<string, object> { [journeyKey] = new { journeyKey, prices = Array.Empty<object>() } }
        };

        internal static object XtraPack(string journeyKey, decimal price = 900m, bool withChild = false) =>
            Bundle("VLPL", journeyKey, new[] { ("VLPL", "Xtra Pack"), ("PRBG", "Priority Baggage"), ("SICB", "Sandwich + Coffee") },
                withChild ? new[] { ("ADT", price), ("CHD", price) } : new[] { ("ADT", price) });

        internal static object XpressBiz(string journeyKey, decimal price = 2500m) =>
            Bundle("VLPR", journeyKey, new[] { ("VLPR", "Xpress Biz"), ("XLEG", "Extra Legroom Seat") }, ("ADT", price));

        internal static string BundleAvailability(params object[] bundles) => JsonSerializer.Serialize(new { data = bundles });

        internal static List<NavitaireBundleOffer?> ParseBundles(string json) => NavitaireTransport.ReadEnvelope<List<NavitaireBundleOffer?>>(json)!.Data!;
    }
}
