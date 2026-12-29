using System.Net;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Providers;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BundleTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ExtrasTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ProviderHarness;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class ProviderFareOffersTests
    {
        private const int SearchRequests = 2;
        private const decimal XtraPackPrice = 900m;

        private readonly ProviderHarness _harness = new();

        private FakeHttpHandler Handler => _harness.Handler;

        private void EnqueueSold() => Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT")));

        private static List<SearchResult> Tiers(ApiResponseHandler response) => (List<SearchResult>)Assert.IsType<ApiOkResponse>(response).Result;

        private List<string> PathsAfterSearch() => Handler.Requests.Skip(SearchRequests).Select(r => $"{r.Method} {new Uri(r.Uri).AbsolutePath}").ToList();

        [Fact]
        public async Task Fare_offers_sell_the_journey_first_then_read_its_bundles()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, BundleAvailability(NoBundle("J314"), XtraPack("J314"), XpressBiz("J314")));

            var tiers = Tiers(await provider.GetFareOptions(cached));

            Assert.Equal(new[] { "POST /api/nsk/v1/token", "POST /api/nsk/v4/trip/sell", "POST /api/nsk/v1/booking/bundle/availability" }, PathsAfterSearch());
            var bundles = Handler.Requests[^1];
            Assert.Equal(Token, bundles.Authorization);
            Assert.Contains("\"bundleCode\":\"\"", bundles.Body);
            Assert.Contains("\"journeyKey\":\"J314\"", bundles.Body);
            Assert.Contains($"\"passengerKeys\":[\"{Adult1}\"]", bundles.Body);
            Assert.Contains("\"residentCountry\":\"IN\"", bundles.Body);
            Assert.Contains("\"currencyCode\":\"INR\"", bundles.Body);
            Assert.Contains("\"filterBundles\":true", bundles.Body);
            Assert.DoesNotContain("sourceOrganization", bundles.Body);
            Assert.Equal(new[] { "VLPL", "VLPR" }, tiers.Select(t => t.FareType));
            var xtra = tiers[0];
            Assert.NotEqual(cached.FlightGuId, xtra.FlightGuId);
            Assert.Equal((cached.Price.SupplierPrice + XtraPackPrice, cached.TotalFare + (double)XtraPackPrice), (xtra.Price.SupplierPrice, xtra.TotalFare));
            Assert.Equal("VLPL includes:\n\n• Priority Baggage\n• Sandwich + Coffee\n", xtra.Flights[0][0].UapiSegmentRefKey);
            Assert.True(AirIndiaExpressSellKey.TryParse(xtra.JourneySellKey, out var key));
            Assert.Equal(("VLPL", XtraPackPrice), (key.Journeys[0].BundleCode, key.Journeys[0].BundlePrices!["ADT"]));
        }

        [Fact]
        public async Task A_round_trip_reads_the_bundles_of_each_journey_on_the_one_session()
        {
            var (provider, cached) = await _harness.SearchedRoundTrip();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, BundleAvailability(XtraPack("J314")))
                .Enqueue(HttpStatusCode.OK, BundleAvailability(XtraPack("J317", 700m)));

            var tiers = Tiers(await provider.GetFareOptions(cached));

            Assert.Equal(new[] { "POST /api/nsk/v1/token", "POST /api/nsk/v4/trip/sell", "POST /api/nsk/v1/booking/bundle/availability", "POST /api/nsk/v1/booking/bundle/availability" },
                PathsAfterSearch());
            Assert.Contains("\"journeyKey\":\"J314\"", Handler.Requests[^2].Body);
            Assert.Contains("\"journeyKey\":\"J317\"", Handler.Requests[^1].Body);
            Assert.Equal(new[] { "Economy Sale Fare-VLPL", "VLPL-Economy Sale Fare", "VLPL-VLPL" }, tiers.Select(t => t.FareType));
            Assert.Equal(cached.Price.SupplierPrice + 1600m, tiers[2].Price.SupplierPrice);
        }

        [Fact]
        public async Task No_bundle_on_sale_is_an_empty_list()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, BundleAvailability(NoBundle("J314")));

            Assert.Empty(Tiers(await provider.GetFareOptions(cached)));
        }

        [Fact]
        public async Task A_failed_bundle_call_is_reported_and_gives_no_tiers()
        {
            var (provider, cached) = await _harness.SearchedRoundTrip();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, BundleAvailability(XtraPack("J314"))).Enqueue(HttpStatusCode.InternalServerError, "oops");

            var error = Assert.IsType<ApiErrorResponse>(await provider.GetFareOptions(cached));

            Assert.Equal(AirIndiaExpressProvider.BundlesNotLoadedMessage, error.Error);
        }

        [Fact]
        public async Task A_refused_sale_reads_no_bundles()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.BadRequest, BookingTestData.Refusal("nsk:Journey:SoldOut"));

            Assert.Equal(AirIndiaExpressProvider.BundlesNotLoadedMessage, Assert.IsType<ApiErrorResponse>(await provider.GetFareOptions(cached)).Error);
            Assert.DoesNotContain(Handler.Requests, r => r.Uri.Contains("/bundle/"));
        }

        [Fact]
        public async Task A_tier_never_opens_further_tiers_and_sends_nothing()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, BundleAvailability(XtraPack("J314")));
            var tier = Assert.Single(Tiers(await provider.GetFareOptions(cached)));
            int sent = Handler.Requests.Count;

            Assert.Equal(AirIndiaExpressProvider.BundlesSearchAgainMessage, Assert.IsType<ApiErrorResponse>(await provider.GetFareOptions(tier)).Error);
            Assert.Equal(sent, Handler.Requests.Count);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not-a-key")]
        public async Task A_result_without_aix_keys_sends_nothing(string? sellKey)
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            cached.JourneySellKey = sellKey!;

            Assert.Equal(AirIndiaExpressProvider.BundlesSearchAgainMessage, Assert.IsType<ApiErrorResponse>(await provider.GetFareOptions(cached)).Error);
            Assert.Equal(SearchRequests, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_bundle_is_labelled_by_its_code_even_with_an_old_bundle_names_setting()
        {
            // "BundleNames" was a supplier setting until 2026-12-29; a row left behind must not change the label.
            var provider = _harness.Provider(new Dictionary<string, string>
            {
                ["DomainCode"] = "TOP",
                ["UserName"] = "APIUSER",
                ["Password"] = Password,
                ["BundleNames"] = "VLPL:Value Plus"
            });
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, DirectOneWay());
            var cached = Assert.Single(await provider.GetSearchResults(OneWay()));
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, BundleAvailability(XtraPack("J314")));

            Assert.Equal("VLPL", Assert.Single(Tiers(await provider.GetFareOptions(cached))).FareType);
        }

        [Fact]
        public async Task Repricing_a_tier_adds_its_bundle_to_the_quoted_fare_and_keeps_its_labels()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            EnqueueSold();
            Handler.Enqueue(HttpStatusCode.OK, BundleAvailability(XtraPack("J314")));
            var tier = Assert.Single(Tiers(await provider.GetFareOptions(cached)));
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote());

            var repriced = (SearchResult)Assert.IsType<ApiOkResponse>(await provider.RePrice(tier)).Result;

            // The quote prices the fare; reprice then sells the journey for its baggage allowance (no answer queued: kept).
            Assert.Single(Handler.Requests, r => r.Uri.EndsWith("/api/nsk/v2/bookings/quote", StringComparison.Ordinal));
            Assert.Equal((4995m + XtraPackPrice, 4995d + (double)XtraPackPrice), (repriced.Price.SupplierPrice, repriced.TotalFare));
            Assert.Equal((tier.FlightGuId, tier.JourneySellKey, "VLPL"), (repriced.FlightGuId, repriced.JourneySellKey, repriced.FareType));
            Assert.Equal(tier.Flights[0][0].UapiSegmentRefKey, repriced.Flights[0][0].UapiSegmentRefKey);
            Assert.True(AirIndiaExpressSellKey.TryParse(repriced.TransactionIdentifier, out var confirmed));
            Assert.Equal((4995m + XtraPackPrice, "VLPL"), (confirmed.Total, confirmed.Journeys[0].BundleCode));
        }

        [Fact]
        public async Task A_tier_whose_bundle_price_is_missing_is_not_repriced()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            cached.JourneySellKey = new AirIndiaExpressSellKey
            {
                Journeys = new List<AirIndiaExpressJourneySellKey> { new() { JourneyKey = "J314", FareAvailabilityKey = "F-EP", BundleCode = "VLPL", BundlePrices = new() } }
            }.Format();
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote());

            Assert.Equal(AirIndiaExpressProvider.RepriceSearchAgainMessage, Assert.IsType<ApiErrorResponse>(await provider.RePrice(cached)).Error);
        }

        private static string OutboundQuote() => Quote("J314",
            new[] { QuoteSegment("314", "DEL", "BOM", OutboundDeparture, 130, Fare("EP", "Z", PaxFare("ADT", 1, 4426, 343, 226))) }, 4995);
    }
}
