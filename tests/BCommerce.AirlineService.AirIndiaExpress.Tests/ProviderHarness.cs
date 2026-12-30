using System.Net;
using BCommerce.AirlineService.AirIndiaExpress.Providers;
using BCommerce.Shared;
using BCommerce.Shared.DTOs;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    /// <summary>A provider over a fake dotREZ and a recording archive, set up as the Airline API fills it for one agent.</summary>
    internal sealed class ProviderHarness
    {
        internal const string BaseUrl = "https://dotrezapi.test.i5.navitaire.com";
        internal const string Password = "s3cret-pw";
        internal const string Token = "eyJzZWFyY2gtc2Vzc2lvbiJ9";
        internal const string LoginOk = "{\"data\":{\"token\":\"" + Token + "\",\"idleTimeoutInMinutes\":15}}";

        internal static readonly DateTime OutboundDeparture = Outbound.AddHours(5.75);
        internal static readonly DateTime InboundDeparture = Inbound.AddHours(9);

        internal FakeHttpHandler Handler { get; } = new();

        internal List<(string Bucket, string Path, string Content)> Archive { get; } = new();

        /// <summary>A provider; pass <paramref name="cache"/> to share one process cache between providers, as the API's singleton does.</summary>
        internal AirIndiaExpressProvider Provider(Dictionary<string, string>? config = null, string? currency = "INR", IMemoryCache? cache = null) =>
            new(new FixedFactory(Handler), cache ?? new MemoryCache(new MemoryCacheOptions()), NullLogger<AirIndiaExpressProvider>.Instance, RecordingDocumentService.Create(Archive))
            {
                providerSessionData = new ProviderSessionData
                {
                    SessionId = "session-1",
                    AppUserId = "42",
                    AgentCurrency = "AED",
                    SupplierCurrency = currency!,
                    SuppEndPoints = new Dictionary<string, string> { ["BaseUrl"] = BaseUrl },
                    SuppConfigList = config ?? new Dictionary<string, string> { ["DomainCode"] = "TOP", ["UserName"] = "APIUSER", ["Password"] = Password }
                }
            };

        /// <summary>
        /// A one-way search giving the EP fare 4995 on J314 / F-EP (requests 0 and 1). Search keeps its token with the fare
        /// (<see cref="SearchResult.JSessionId"/>, design doc §4); <paramref name="keepToken"/> false drops it, as in a flight
        /// session cached before that change, so the next step logs in (the path most step tests use).
        /// </summary>
        internal async Task<(AirIndiaExpressProvider Provider, SearchResult Cached)> SearchedOneWay(int infants = 0, bool keepToken = false)
        {
            var provider = Provider();
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, DirectOneWay());
            if (infants > 0)
            {
                Handler.Enqueue(HttpStatusCode.OK, InfantQuote(infants));
            }

            var cached = Assert.Single(await provider.GetSearchResults(OneWay(infants: infants)));
            return (provider, KeepOrDrop(cached, keepToken));
        }

        /// <summary>A round-trip search: J314 / F-EP out (4995) and J317 / F-RT back (4000). <paramref name="keepToken"/>: as one-way.</summary>
        internal async Task<(AirIndiaExpressProvider Provider, SearchResult Cached)> SearchedRoundTrip(bool keepToken = false)
        {
            var provider = Provider();
            var availability = Availability(
                new[]
                {
                    new[] { Journey("J314", new[] { Segment("314", "DEL", "BOM", OutboundDeparture, 130) }, ("F-EP", 30)) },
                    new[] { Journey("J317", new[] { Segment("317", "BOM", "DEL", InboundDeparture, 130) }, ("F-RT", 30)) }
                },
                new Dictionary<string, object>
                {
                    ["F-EP"] = FareAvailability(false, Fare("EP", "Z", PaxFare("ADT", 1, 4426, 343, 226))),
                    ["F-RT"] = FareAvailability(false, Fare("EP", "Z", PaxFare("ADT", 1, 3500, 300, 200)))
                });
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, availability);
            var cached = Assert.Single(await provider.GetSearchResults(Return()));
            return (provider, KeepOrDrop(cached, keepToken));
        }

        private static SearchResult KeepOrDrop(SearchResult cached, bool keepToken)
        {
            Assert.Equal(Token, cached.JSessionId);
            if (!keepToken)
            {
                cached.JSessionId = null!;
            }

            return cached;
        }
    }
}
