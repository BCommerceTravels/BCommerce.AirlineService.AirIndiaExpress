using System.Net;
using BCommerce.AirlineService.AirIndiaExpress.Providers;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BaggageAllowanceTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ExtrasTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ProviderHarness;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.SearchTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class ProviderRepriceBaggageTests
    {
        private const int SearchRequests = 2;

        private readonly ProviderHarness _harness = new();

        private FakeHttpHandler Handler => _harness.Handler;

        private static string OutboundQuote() => Quote("J314",
            new[] { QuoteSegment("314", "DEL", "BOM", OutboundDeparture, 130, Fare("EP", "Z", PaxFare("ADT", 1, 4426, 343, 226))) }, 4995);

        private static string InboundQuote() => Quote("J317",
            new[] { QuoteSegment("317", "BOM", "DEL", InboundDeparture, 130, Fare("EP", "Z", PaxFare("ADT", 1, 3500, 300, 200))) }, 4000);

        private List<string> PathsAfterSearch() => Handler.Requests.Skip(SearchRequests).Select(r => $"{r.Method} {new Uri(r.Uri).AbsolutePath}").ToList();

        private static SearchResult Repriced(ApiResponseHandler response) => (SearchResult)Assert.IsType<ApiOkResponse>(response).Result;

        [Fact]
        public async Task Reprice_sells_the_journey_and_shows_the_allowance_aix_confirms()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote())
                .Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT")))
                .Enqueue(HttpStatusCode.OK, Allowances((Adult1, new[] { Row("J314", Adult1, "CBAG", 7), Row("J314", Adult1, "STND", 15) })));

            var repriced = Repriced(await provider.RePrice(cached));

            Assert.Equal(new[] { "POST /api/nsk/v1/token", "POST /api/nsk/v2/bookings/quote", "POST /api/nsk/v4/trip/sell", "GET /api/nsk/v1/booking/baggageAllowances" },
                PathsAfterSearch());
            Assert.All(Handler.Requests.Skip(SearchRequests + 1), r => Assert.Equal(Token, r.Authorization));
            Assert.Contains("\"journeyKey\":\"J314\"", Handler.Requests[SearchRequests + 2].Body);
            Assert.Equal("15 Kg", repriced.BaggageIncludedInFare);
            var flight = repriced.Flights[0][0];
            Assert.Equal(("15 Kg", "7 Kg"), (flight.DefaultBaggage, flight.CarryOnBaggage));
            Assert.Equal(4995m, repriced.Price.SupplierPrice);
        }

        [Fact]
        public async Task A_round_trip_gets_the_allowance_of_each_journey()
        {
            var (provider, cached) = await _harness.SearchedRoundTrip();
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote()).Enqueue(HttpStatusCode.OK, InboundQuote())
                .Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT")))
                .Enqueue(HttpStatusCode.OK, Allowances((Adult1, new[] { Row("J317", Adult1, "STND", 30), Row("J314", Adult1, "STND", 20) })));

            var repriced = Repriced(await provider.RePrice(cached));

            Assert.Contains("\"journeyKey\":\"J317\"", Handler.Requests[^2].Body);
            Assert.Equal("20 Kg|30 Kg", repriced.BaggageIncludedInFare);
            Assert.Equal(("20 Kg", "30 Kg"), (repriced.Flights[0][0].DefaultBaggage, repriced.Flights[1][0].DefaultBaggage));
        }

        [Fact]
        public async Task A_failed_allowance_call_keeps_the_search_baggage_and_the_reprice_stands()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote())
                .Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT"))).Enqueue(HttpStatusCode.InternalServerError, "oops");

            var repriced = Repriced(await provider.RePrice(cached));

            Assert.Equal(cached.BaggageIncludedInFare, repriced.BaggageIncludedInFare);
            Assert.Equal(4995m, repriced.Price.SupplierPrice);
        }

        [Fact]
        public async Task A_refused_sale_reads_no_allowance_and_the_reprice_stands()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote())
                .Enqueue(HttpStatusCode.BadRequest, BookingTestData.Refusal("nsk:Journey:SoldOut"));

            var repriced = Repriced(await provider.RePrice(cached));

            Assert.DoesNotContain(Handler.Requests, r => r.Uri.Contains("baggageAllowances"));
            Assert.Equal(cached.BaggageIncludedInFare, repriced.BaggageIncludedInFare);
        }

        [Fact]
        public async Task An_answer_without_a_check_in_row_keeps_the_search_baggage()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.OK, OutboundQuote())
                .Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT")))
                .Enqueue(HttpStatusCode.OK, Allowances((Adult1, new[] { Row("J314", Adult1, "CBAG", 7) })));

            var repriced = Repriced(await provider.RePrice(cached));

            Assert.Equal(cached.BaggageIncludedInFare, repriced.BaggageIncludedInFare);
            Assert.Null(repriced.Flights[0][0].CarryOnBaggage);
        }

        [Fact]
        public async Task A_refused_quote_sells_nothing()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            Handler.Enqueue(HttpStatusCode.OK, LoginOk).Enqueue(HttpStatusCode.BadRequest, BookingTestData.Refusal("nsk:Booking:Quote"));

            Assert.Equal(AirIndiaExpressProvider.RepriceSearchAgainMessage, Assert.IsType<ApiErrorResponse>(await provider.RePrice(cached)).Error);
            Assert.DoesNotContain(Handler.Requests, r => r.Uri.Contains("trip/sell"));
        }
    }
}
