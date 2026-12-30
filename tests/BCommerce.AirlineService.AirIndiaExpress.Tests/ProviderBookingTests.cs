using System.Net;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Providers;
using BCommerce.Shared;
using BCommerce.Shared.Infra.Handler;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BookingTestData;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.ExtrasTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class ProviderBookingTests
    {
        private const decimal BagPrice = 2000m;
        private const decimal MealPrice = 350m;
        private const decimal SeatPrice = 401m;

        private readonly ProviderHarness _harness = new();

        private FakeHttpHandler Handler => _harness.Handler;

        private AirIndiaExpressProvider Provider(string currency = "INR") => _harness.Provider(new Dictionary<string, string>
        {
            ["DomainCode"] = "TOP",
            ["UserName"] = "APIUSER",
            ["Password"] = ProviderHarness.Password,
            [AirIndiaExpressConstants.AccountNumberConfigKey] = AccountNumber
        }, currency);

        /// <summary>
        /// What the Airline API does: BookSSR on the session result (passenger page Continue), then Pay Now with the result it
        /// stored (token handed over by <see cref="AirIndiaExpressProvider.UseFlightSession"/>).
        /// </summary>
        private static async Task<ApiResponseHandler> Book(AirIndiaExpressProvider provider, FlightItinerary itinerary, string? key = null)
        {
            var result = new SearchResult { TransactionIdentifier = key ?? Key() };
            var prepared = await provider.BookSSR(itinerary, result);
            if (prepared is not ApiOkResponse)
            {
                return prepared;
            }

            provider.UseFlightSession(result);
            return await provider.Booking(itinerary, result.TransactionIdentifier, null!);
        }

        private static string OneWaySsrs(int? mealsLeft = 1500) => SsrAvailability(
            new[] { JourneySsrs("J314", Offer("PBAB", 3, "+ 5 kg Check-in Baggage", null, (Adult1, BagPrice))) },
            new[] { LegSsrs("314", "DEL", "BOM", Offer("SICB", 2, "Sandwich + Coffee", mealsLeft, (Adult1, MealPrice))) });

        private static string OneWaySeatMap(params string[] passengers) => SeatMap(SeatMapEntry("DEL", "BOM",
            new[] { Unit("1A", 21, properties: new[] { "WINDOW" }), Unit("12A", 26, properties: new[] { "EXITROW" }), Unit("2B", 21, availability: 1) },
            SameFees(passengers.Length == 0 ? new[] { Adult1 } : passengers, new Dictionary<int, object[]> { [21] = SeatFee(381, 10), [26] = SeatFee(190, 5) })));

        private static FlightPassenger AdultWithExtras()
        {
            var adult = Adult();
            adult.BaggageCode = "PBAB";
            adult.MealType = "SICB";
            adult.SeatInfo = "1A(DEL-BOM)";
            return adult;
        }

        /// <summary>Login and a sale holding one adult (requests 0 and 1).</summary>
        private FakeHttpHandler Sold(params (string Key, string Type)[] passengers) =>
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, TripSell(passengers.Length == 0 ? new[] { (Adult1, "ADT") } : passengers));

        /// <summary>BookSSR's balance check, Pay Now's check of the same booking in progress, then the payment.</summary>
        private FakeHttpHandler Paid(decimal balance) =>
            Handler.Enqueue(HttpStatusCode.OK, Booking(balance)).Enqueue(HttpStatusCode.OK, Booking(balance)).Enqueue(HttpStatusCode.OK, Done);

        private FakeHttpHandler Confirmed(decimal balance) =>
            Paid(balance).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Booking(0, status: 2, recordLocator: Pnr));

        private List<string> Paths() => Handler.Requests.Select(r => $"{r.Method} {new Uri(r.Uri).AbsolutePath}").ToList();

        [Fact]
        public async Task A_booking_with_extras_sells_adds_pays_the_checked_balance_and_commits()
        {
            var itinerary = OneWay(AdultWithExtras());
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, OneWaySsrs()).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, OneWaySeatMap()).Enqueue(HttpStatusCode.OK, Done);
            Confirmed(ConfirmedFare + BagPrice + MealPrice + SeatPrice);

            var response = (BookingResponse)Assert.IsType<ApiOkResponse>(await Book(Provider(), itinerary)).Result;

            Assert.Equal(new[]
            {
                "POST /api/nsk/v1/token",
                "POST /api/nsk/v4/trip/sell",
                "POST /api/nsk/v1/booking/contacts",
                $"PUT /api/nsk/v3/booking/passengers/{Adult1}",
                "POST /api/nsk/v2/booking/ssrs/availability",
                "POST /api/nsk/v3/booking/ssrs",
                "GET /api/nsk/v3/booking/seatmaps/journey/J314",
                $"POST /api/nsk/v2/booking/passengers/{Adult1}/seats/U-1A",
                "GET /api/nsk/v1/booking",
                "GET /api/nsk/v1/booking",
                "POST /api/nsk/v4/booking/payments",
                "POST /api/nsk/v3/booking",
                "GET /api/nsk/v1/booking"
            }, Paths());
            Assert.All(Handler.Requests.Skip(1), r => Assert.Equal(ProviderHarness.Token, r.Authorization));
            Assert.Contains("\"inventoryControl\":\"HoldSpace\"", Handler.Requests[1].Body);
            Assert.Contains($"\"keys\":[{{\"ssrKey\":\"K-PBAB-{Adult1}\",\"count\":1}},{{\"ssrKey\":\"K-SICB-{Adult1}\",\"count\":1}}]", Handler.Requests[5].Body);
            Assert.Contains("\"currencyCode\":\"INR\"", Handler.Requests[5].Body);
            Assert.Contains("\"journeyKey\":\"J314\"", Handler.Requests[7].Body);
            var payment = Handler.Requests[10].Body;
            Assert.Contains("\"amount\":7746", payment);
            Assert.Contains("\"ACCTNO\":\"AIXAGENT01\"", payment);
            Assert.Contains("\"notifyContacts\":true", Handler.Requests[11].Body);
            Assert.Contains("\"contactTypesToNotify\":[\"P\"]", Handler.Requests[11].Body);
            Assert.Equal((BookingResponseStatus.Successful, Pnr, Pnr), (response.Status, response.PNR, itinerary.PNR));
            Assert.Same(itinerary, response.FlightItinerary);
            var row = Assert.Single(response.PtcDetail);
            Assert.Equal(("ADT", 1, "DEL", "BOM"), (row.PaxType, row.SegmentId, row.NVA, row.NVB));
        }

        [Fact]
        public async Task The_archive_of_a_booking_holds_no_token_password_or_personal_data()
        {
            var itinerary = OneWay(AdultWithExtras());
            itinerary.GstNumber = "27AAPFU0939F1ZV";
            itinerary.GstCompanyName = "Verma Traders";
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, OneWaySsrs()).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, OneWaySeatMap()).Enqueue(HttpStatusCode.OK, Done);
            Confirmed(ConfirmedFare + BagPrice + MealPrice + SeatPrice);

            Assert.IsType<ApiOkResponse>(await Book(Provider(), itinerary));

            Assert.Contains("\"customerNumber\":\"27AAPFU0939F1ZV\"", Handler.Requests[3].Body);
            Assert.Contains(_harness.Archive, a => a.Content.Contains("\"contactTypeCode\":\"P\""));
            Assert.Contains(_harness.Archive, a => a.Content.Contains(Pnr));
            foreach (var secret in new[] { ProviderHarness.Token, ProviderHarness.Password, "Asha", "Verma", "asha.verma@example.test", "919840012345", "1990-02-03", "12 Park Street", "27AAPFU0939F1ZV" })
            {
                Assert.All(_harness.Archive, a => Assert.DoesNotContain(secret, a.Content));
            }
        }

        [Fact]
        public async Task A_plain_booking_skips_the_extras_calls()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Confirmed(ConfirmedFare);

            Assert.IsType<ApiOkResponse>(await Book(Provider(), OneWay()));

            Assert.Equal(9, Handler.Requests.Count);
            Assert.Equal("PUT", Handler.Requests[3].Method);
            Assert.Contains("\"amount\":4995", Handler.Requests[6].Body);
        }

        [Fact]
        public async Task A_child_and_an_infant_are_sold_added_and_the_infant_goes_on_the_adult()
        {
            Sold((Child1, "CHD"), (Adult1, "ADT")).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Confirmed(ConfirmedFare);

            var response = (BookingResponse)Assert.IsType<ApiOkResponse>(await Book(Provider(), OneWay(Infant(), Child(), Adult()))).Result;

            var sale = Handler.Requests[1].Body;
            Assert.Contains("\"type\":\"ADT\",\"count\":1", sale);
            Assert.Contains("\"type\":\"CHD\",\"count\":1", sale);
            // The infant is attached after the sale (as every AIX infant sample), never sold as an INF passenger type.
            Assert.DoesNotContain("infant", sale, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(new[]
            {
                $"PUT /api/nsk/v3/booking/passengers/{Adult1}",
                $"PUT /api/nsk/v3/booking/passengers/{Child1}",
                $"POST /api/nsk/v3/booking/passengers/{Adult1}/infant"
            }, Paths().Skip(3).Take(3));
            Assert.Contains("\"dateOfBirth\":\"2018-06-01\"", Handler.Requests[4].Body);
            Assert.Contains("\"dateOfBirth\":\"2025-11-20\"", Handler.Requests[5].Body);
            Assert.Equal(new[] { "INF", "CHD", "ADT" }, response.PtcDetail.Select(r => r.PaxType));
        }

        [Fact]
        public async Task A_child_in_an_exit_row_is_refused_before_payment()
        {
            var child = Child();
            child.SeatInfo = "12A";
            Sold((Adult1, "ADT"), (Child1, "CHD")).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, OneWaySeatMap(Adult1, Child1));

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(Adult(), child)));

            Assert.Equal(AirIndiaExpressBookingExtras.ExitRowRefused, error.Error);
            Assert.EndsWith("/seatmaps/journey/J314?IncludePropertyLookup=true", Handler.Requests[^1].Uri);
        }

        [Fact]
        public async Task A_seat_no_longer_on_sale_is_refused_before_payment()
        {
            var adult = Adult();
            adult.SeatInfo = "2B";
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, OneWaySeatMap());

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(adult)));

            Assert.Equal(AirIndiaExpressBookingExtras.SeatNotOnSale, error.Error);
            Assert.Equal(5, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_sold_out_meal_is_refused_before_anything_is_sold()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, OneWaySsrs(mealsLeft: 0));

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(AdultWithExtras())));

            Assert.Equal(AirIndiaExpressBookingExtras.ExtraNotOnSale, error.Error);
            Assert.EndsWith("/ssrs/availability", Handler.Requests[^1].Uri);
        }

        [Fact]
        public async Task A_refused_extra_sale_stops_the_booking()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, OneWaySsrs())
                .Enqueue(HttpStatusCode.BadRequest, Refusal("nsk:Ssr:NotAvailable"));

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(AdultWithExtras())));

            Assert.Equal(AirIndiaExpressBookingExtras.ExtraNotOnSale, error.Error);
            Assert.Equal(6, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_balance_that_is_not_the_confirmed_total_is_a_price_change_and_nothing_is_paid()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Booking(ConfirmedFare + 200));

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay()));

            Assert.Equal(AirIndiaExpressProvider.PriceChangedMessage, error.Error);
            Assert.DoesNotContain(Handler.Requests, r => r.Uri.Contains("/payments"));
        }

        [Fact]
        public async Task An_unreadable_balance_is_not_paid()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.InternalServerError, "oops");

            Assert.Equal(AirIndiaExpressProvider.PriceChangedMessage, Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay())).Error);
            Assert.Equal(5, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_refused_payment_is_not_committed()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Booking(ConfirmedFare))
                .Enqueue(HttpStatusCode.OK, Booking(ConfirmedFare)).Enqueue(HttpStatusCode.BadRequest, Refusal("nsk:Payment:AgencyAccountNotFound"));

            Assert.Equal(AirIndiaExpressProvider.PaymentRefusedMessage, Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay())).Error);
            Assert.Equal(7, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_refused_commit_is_a_plain_refusal()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Paid(ConfirmedFare).Enqueue(HttpStatusCode.BadRequest, Refusal("nsk:Booking:CommitFailed"));

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay()));

            Assert.Equal(AirIndiaExpressProvider.CommitRefusedMessage, error.Error);
            Assert.Equal(8, Handler.Requests.Count);
            foreach (var transport in new[] { "timeout", "an error occurred", "exception", "connection", "internal server error" })
            {
                Assert.DoesNotContain(transport, error.Error, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Theory]
        [InlineData(HttpStatusCode.InternalServerError)]
        [InlineData(HttpStatusCode.RequestTimeout)]
        [InlineData(HttpStatusCode.Conflict)]
        public async Task A_commit_answered_without_proof_is_an_unknown_outcome(HttpStatusCode status)
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Paid(ConfirmedFare).Enqueue(status, Refusal("x"));

            var unknown = await Assert.ThrowsAsync<AirIndiaExpressBookingOutcomeUnknownException>(() => Book(Provider(), OneWay()));

            Assert.Null(unknown.RecordLocator);
            Assert.Equal(8, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_commit_with_no_answer_is_an_unknown_outcome()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Paid(ConfirmedFare).EnqueueFailure(new TaskCanceledException("deadline"));

            await Assert.ThrowsAsync<AirIndiaExpressBookingOutcomeUnknownException>(() => Book(Provider(), OneWay()));
        }

        [Fact]
        public async Task A_committed_booking_that_cannot_be_read_is_an_unknown_outcome()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Paid(ConfirmedFare).Enqueue(HttpStatusCode.OK, Done);

            var unknown = await Assert.ThrowsAsync<AirIndiaExpressBookingOutcomeUnknownException>(() => Book(Provider(), OneWay()));

            Assert.Null(unknown.RecordLocator);
            Assert.Equal(9, Handler.Requests.Count);
        }

        [Theory]
        [InlineData(1, 0)]
        [InlineData(2, 4995)]
        public async Task A_committed_booking_not_confirmed_and_paid_is_an_unknown_outcome_with_its_pnr(int status, decimal balance)
        {
            var itinerary = OneWay();
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Paid(ConfirmedFare).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Booking(balance, status, Pnr));

            var unknown = await Assert.ThrowsAsync<AirIndiaExpressBookingOutcomeUnknownException>(() => Book(Provider(), itinerary));

            Assert.Equal(Pnr, unknown.RecordLocator);
            Assert.Null(itinerary.PNR);
        }

        [Fact]
        public async Task A_hold_is_refused_and_nothing_is_sent()
        {
            var itinerary = OneWay();
            itinerary.IsHold = true;

            Assert.Equal(AirIndiaExpressProvider.HoldNotAvailableMessage, Assert.IsType<ApiErrorResponse>(await Book(Provider(), itinerary)).Error);
            Assert.Empty(Handler.Requests);
        }

        [Fact]
        public async Task A_search_key_without_a_confirmed_total_sends_nothing()
        {
            Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(), Key(total: null)));
            Assert.Empty(Handler.Requests);
        }

        [Fact]
        public async Task An_agency_without_an_account_number_sends_nothing()
        {
            var error = Assert.IsType<ApiErrorResponse>(await _harness.Provider().Booking(OneWay(), Key(), null!));

            Assert.Contains("no account number", error.Error);
            Assert.Empty(Handler.Requests);
        }

        [Fact]
        public async Task A_refused_login_books_nothing()
        {
            Handler.Enqueue(HttpStatusCode.Unauthorized, Refusal("nsk:Credentials:Failed"));

            Assert.Equal(AirIndiaExpressProvider.BookingNotSentMessage, Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay())).Error);
            Assert.Single(Handler.Requests);
        }

        [Fact]
        public async Task A_supplier_currency_other_than_the_priced_one_is_a_price_change()
        {
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk);

            Assert.Equal(AirIndiaExpressProvider.PriceChangedMessage, Assert.IsType<ApiErrorResponse>(await Book(Provider("AED"), OneWay())).Error);
            Assert.Single(Handler.Requests);
        }

        /// <summary>A repriced FareOffers tier: J314 with bundle VLPL (Xtra Pack, 900 per adult), confirmed at fare + bundle.</summary>
        private static string BundleKey(decimal bundlePrice = 900m) => new AirIndiaExpressSellKey
        {
            Journeys = new List<AirIndiaExpressJourneySellKey>
            {
                new() { JourneyKey = "J314", FareAvailabilityKey = "F-EP", BundleCode = "VLPL", BundlePrices = new Dictionary<string, decimal> { ["ADT"] = bundlePrice } }
            },
            Total = ConfirmedFare + bundlePrice,
            Currency = "INR"
        }.Format();

        [Fact]
        public async Task A_tier_sells_its_bundle_right_after_the_sale_and_pays_fare_plus_bundle()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Confirmed(ConfirmedFare + 900m);

            var response = (BookingResponse)Assert.IsType<ApiOkResponse>(await Book(Provider(), OneWay(), BundleKey())).Result;

            Assert.Equal(new[]
            {
                "POST /api/nsk/v1/token",
                "POST /api/nsk/v4/trip/sell",
                "POST /api/nsk/v1/booking/journeys/J314/bundles",
                "POST /api/nsk/v1/booking/contacts",
                $"PUT /api/nsk/v3/booking/passengers/{Adult1}",
                "GET /api/nsk/v1/booking",
                "GET /api/nsk/v1/booking",
                "POST /api/nsk/v4/booking/payments",
                "POST /api/nsk/v3/booking",
                "GET /api/nsk/v1/booking"
            }, Paths());
            var bundle = Handler.Requests[2].Body;
            Assert.Contains("\"bundleCode\":\"VLPL\"", bundle);
            Assert.Contains($"\"passengerKeys\":[\"{Adult1}\"]", bundle);
            Assert.Contains("\"forceWaveOnSell\":false", bundle);
            Assert.Contains("\"currencyCode\":\"INR\"", bundle);
            Assert.Equal(ProviderHarness.Token, Handler.Requests[2].Authorization);
            Assert.Contains("\"amount\":5895", Handler.Requests[7].Body);
            Assert.Equal((BookingResponseStatus.Successful, Pnr), (response.Status, response.PNR));
        }

        [Fact]
        public async Task A_refused_bundle_sale_stops_the_booking_before_anything_is_paid()
        {
            Sold().Enqueue(HttpStatusCode.BadRequest, Refusal("nsk:Bundle:NotAvailable"));

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(), BundleKey()));

            Assert.Equal(AirIndiaExpressProvider.BundleNotAvailableMessage, error.Error);
            Assert.Equal(3, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_bundle_priced_differently_at_aix_is_a_price_change_and_nothing_is_paid()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Booking(ConfirmedFare + 1100m));

            Assert.Equal(AirIndiaExpressProvider.PriceChangedMessage, Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(), BundleKey())).Error);
            Assert.DoesNotContain(Handler.Requests, r => r.Uri.Contains("/payments"));
        }

        [Fact]
        public async Task A_sale_that_does_not_hold_the_passengers_is_refused()
        {
            Sold((Adult1, "ADT"), (Adult2, "ADT"));

            Assert.Equal(AirIndiaExpressProvider.FareNotHeldMessage, Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay())).Error);
            Assert.Equal(2, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_refused_contact_stops_before_the_passengers()
        {
            Sold().Enqueue(HttpStatusCode.BadRequest, Refusal("nsk:Contact:InvalidEmail"));

            Assert.Contains("contact details", Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay())).Error);
            Assert.Equal(3, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_refused_passenger_names_its_position()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.BadRequest, Refusal("nsk:Passenger:InvalidName"));

            Assert.Equal("Air India Express did not accept the details of passenger 1. Please check them.",
                Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay())).Error);
            Assert.Equal(4, Handler.Requests.Count);
        }

        [Fact]
        public async Task Reprice_hands_booking_the_confirmed_total_it_pays_against()
        {
            var (provider, cached) = await _harness.SearchedOneWay();
            provider.providerSessionData.SuppConfigList[AirIndiaExpressConstants.AccountNumberConfigKey] = AccountNumber;
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, SearchTestData.Quote("J314",
                new[] { SearchTestData.QuoteSegment("314", "DEL", "BOM", ProviderHarness.OutboundDeparture, 130, SearchTestData.Fare("EP", "Z", SearchTestData.PaxFare("ADT", 1, 4426, 343, 226))) },
                ConfirmedFare));
            var repriced = (SearchResult)Assert.IsType<ApiOkResponse>(await provider.RePrice(cached)).Result;

            Assert.True(AirIndiaExpressSellKey.TryParse(repriced.TransactionIdentifier, out var key));
            Assert.Equal((ConfirmedFare, "INR", "J314", "F-EP"), (key.Total, key.Currency, key.Journeys[0].JourneyKey, key.Journeys[0].FareAvailabilityKey));

            int before = Handler.Requests.Count;
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Confirmed(ConfirmedFare);
            var itinerary = Itinerary(repriced.Flights.SelectMany(f => f).ToArray(), Adult());

            Assert.IsType<ApiOkResponse>(await Book(provider, itinerary, repriced.TransactionIdentifier));
            Assert.Contains("\"fareAvailabilityKey\":\"F-EP\"", Handler.Requests[before + 1].Body);
        }

        [Fact]
        public async Task Ticketing_numbers_every_passenger_with_the_pnr_and_sends_nothing()
        {
            var itinerary = OneWay(Adult(), Infant());
            itinerary.PNR = Pnr;

            var response = (TicketingResponse)Assert.IsType<ApiOkResponse>(await Provider().Ticket(itinerary, new Dictionary<string, string>(), null!)).Result;

            Assert.Equal((TicketingResponseStatus.Successful, Pnr), (response.Status, response.PNR));
            Assert.Equal(2, response.Tickets.Length);
            Assert.All(response.Tickets, t => Assert.Equal((Pnr, "Ticketed", "I5", true), (t.TicketNumber, t.Status, t.ValidatingAriline, t.ETicket)));
            Assert.Equal(new[] { "ADT", "INF" }, response.Tickets.Select(t => Assert.Single(t.PtcDetail).PaxType));
            Assert.Empty(Handler.Requests);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(" ")]
        public async Task Ticketing_without_a_pnr_is_an_error(string? pnr)
        {
            var itinerary = OneWay();
            itinerary.PNR = pnr!;

            Assert.Equal(AirIndiaExpressProvider.NoPnrToTicketMessage,
                Assert.IsType<ApiErrorResponse>(await Provider().Ticket(itinerary, new Dictionary<string, string>(), null!)).Error);
        }

        /// <summary>Login and an international sale (requests 0 and 1).</summary>
        private FakeHttpHandler SoldAbroad(params (string Key, string Type)[] passengers) =>
            Handler.Enqueue(HttpStatusCode.OK, ProviderHarness.LoginOk).Enqueue(HttpStatusCode.OK, InternationalTripSell(passengers));

        [Fact]
        public async Task An_international_booking_sends_every_passport_after_the_infant_and_before_the_price_check()
        {
            SoldAbroad((Adult1, "ADT"), (Child1, "CHD"));
            for (int i = 0; i < 7; i++)
            {
                Handler.Enqueue(HttpStatusCode.OK, Done);
            }

            Confirmed(ConfirmedFare);
            var itinerary = OneWay(WithPassport(Infant(), "inf123"), WithPassport(Child(), "chd123"), WithPassport(Adult()));

            Assert.IsType<ApiOkResponse>(await Book(Provider(), itinerary));

            Assert.Equal(new[]
            {
                $"PUT /api/nsk/v3/booking/passengers/{Adult1}",
                $"PUT /api/nsk/v3/booking/passengers/{Child1}",
                $"POST /api/nsk/v3/booking/passengers/{Adult1}/infant",
                $"POST /api/nsk/v2/booking/passengers/{Adult1}/documents",
                $"POST /api/nsk/v2/booking/passengers/{Child1}/documents",
                $"POST /api/nsk/v2/booking/passengers/{Adult1}/infant/documents",
                "GET /api/nsk/v1/booking"
            }, Paths().Skip(3).Take(7));
            Assert.Contains("\"number\":\"Z1234567\"", Handler.Requests[6].Body);
            Assert.Contains("\"number\":\"CHD123\"", Handler.Requests[7].Body);
            Assert.Contains("\"number\":\"INF123\"", Handler.Requests[8].Body);
            Assert.Contains("\"documentTypeCode\":\"P\"", Handler.Requests[8].Body);
        }

        [Fact]
        public async Task An_international_trip_without_every_passport_stops_after_the_sale()
        {
            SoldAbroad((Adult1, "ADT"));

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(WithPassport(Adult()), Infant())));

            Assert.Equal("Passenger 2: passport number, expiry date and issuing country are required for an international flight.", error.Error);
            Assert.Equal(2, Handler.Requests.Count);
        }

        [Fact]
        public async Task A_domestic_trip_sends_no_passport_even_when_one_is_given()
        {
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Confirmed(ConfirmedFare);

            Assert.IsType<ApiOkResponse>(await Book(Provider(), OneWay(WithPassport(Adult()))));

            Assert.DoesNotContain(Paths(), p => p.EndsWith("/documents", StringComparison.Ordinal));
        }

        [Fact]
        public async Task A_refused_passport_stops_the_booking_before_payment()
        {
            SoldAbroad((Adult1, "ADT")).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.BadRequest, Refusal("nsk:Validation"));

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(WithPassport(Adult()))));

            Assert.Equal("Air India Express did not accept the passport of passenger 1. Please check it.", error.Error);
            Assert.DoesNotContain(Paths(), p => p.Contains("/payments", StringComparison.Ordinal));
        }

        [Fact]
        public async Task A_refused_infant_passport_stops_the_booking_before_payment()
        {
            SoldAbroad((Adult1, "ADT")).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.BadRequest, Refusal("nsk:Validation"));

            var error = Assert.IsType<ApiErrorResponse>(await Book(Provider(), OneWay(WithPassport(Adult()), WithPassport(Infant()))));

            Assert.Equal("Air India Express did not accept the passport of infant 1. Please check it.", error.Error);
            Assert.DoesNotContain(Paths(), p => p.Contains("/payments", StringComparison.Ordinal));
        }

        [Fact]
        public async Task The_archive_of_an_international_booking_masks_the_passport()
        {
            SoldAbroad((Adult1, "ADT")).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done);
            Confirmed(ConfirmedFare);

            Assert.IsType<ApiOkResponse>(await Book(Provider(), OneWay(WithPassport(Adult()))));

            Assert.Contains(_harness.Archive, a => a.Content.Contains("\"documentTypeCode\":\"P\""));
            foreach (var secret in new[] { "Z1234567", "2031-01-01" })
            {
                Assert.All(_harness.Archive, a => Assert.DoesNotContain(secret, a.Content));
            }
        }

        private const string NewToken = "eyJuZXctYm9va3NzciJ9";
        private const string NewLoginOk = "{\"data\":{\"token\":\"" + NewToken + "\",\"idleTimeoutInMinutes\":15}}";

        /// <summary>DEL-BOM-COK on one journey (J314): flights 314 and 315.</summary>
        private static FlightItinerary Connecting(params FlightPassenger[] passengers) =>
            Itinerary(new[] { Segment("314", "DEL", "BOM"), Segment("315", "BOM", "COK", segmentId: 2) }, passengers);

        /// <summary>A special request as the passenger page's dropdown sends it; no segment = every segment.</summary>
        private static SSRInfo Special(string code, params string[] segments) => new()
        {
            Code = code,
            SSRType = AirIndiaExpressBookingPlanner.SpecialRequestSsrType,
            SuppInfo = new List<SSRResp> { new() { Keys = segments } }
        };

        /// <summary>A type-0 offer on one segment whose dotREZ key names the segment and the passenger, priced 0.</summary>
        private static object SegmentOffer(string code, string segment, params string[] passengers) => new
        {
            ssrCode = code,
            passengersAvailability = passengers.ToDictionary(p => p, p => (object)new { ssrKey = $"K-{code}-{segment}-{p}", passengerKey = p, price = 0m }),
            ssrType = 0,
            name = code,
            available = (int?)null
        };

        private static string ConnectingSsrs() => SsrAvailability(
            new[] { JourneySsrs("J314", Offer("PBAB", 3, "+ 5 kg Check-in Baggage", null, (Adult1, BagPrice), (Child1, BagPrice))) },
            new[] { LegSsrs("314", "DEL", "BOM", Offer("SICB", 2, "Sandwich + Coffee", 1500, (Adult1, MealPrice))) },
            new[]
            {
                SegmentSsrs("314", "DEL", "BOM", SegmentOffer("WCHR", "S1", Adult1, Child1)),
                SegmentSsrs("315", "BOM", "COK", SegmentOffer("WCHR", "S2", Adult1, Child1), SegmentOffer("MAAS", "S2", Adult1, Child1))
            });

        private static string WithExtras(decimal extras)
        {
            Assert.True(AirIndiaExpressSellKey.TryParse(Key(), out var key));
            return key.WithExtras(extras).Format();
        }

        [Fact]
        public async Task BookSSR_sells_every_passengers_ssrs_on_every_segment_in_one_call_and_keeps_the_booking_for_pay_now()
        {
            var adult = Adult();
            adult.BaggageCode = "PBAB";
            adult.MealType = "SICB,";
            adult.SSRInfos = new List<SSRInfo> { Special("wchr"), new() { Code = "VGML", SSRType = "Meals" } };
            var child = Child();
            child.SSRInfos = new List<SSRInfo> { Special("MAAS", "BOM-COK") };
            var infant = Infant();
            infant.SSRInfos = new List<SSRInfo> { Special("WCHR") };
            var itinerary = Connecting(adult, child, infant);
            var result = new SearchResult { TransactionIdentifier = Key() };
            Sold((Adult1, "ADT"), (Child1, "CHD")).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, ConnectingSsrs()).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, Booking(ConfirmedFare + BagPrice + MealPrice));

            var response = (BookingResponse)Assert.IsType<ApiOkResponse>(await Provider().BookSSR(itinerary, result)).Result;

            var sale = Assert.Single(Handler.Requests, r => r.Method == "POST" && new Uri(r.Uri).AbsolutePath == "/api/nsk/v3/booking/ssrs");
            Assert.Contains("\"keys\":[" + string.Join(",", new[]
            {
                $"K-PBAB-{Adult1}", $"K-SICB-{Adult1}", $"K-WCHR-S1-{Adult1}", $"K-WCHR-S2-{Adult1}", $"K-MAAS-S2-{Child1}"
            }.Select(k => $"{{\"ssrKey\":\"{k}\",\"count\":1}}")) + "]", sale.Body);
            Assert.Contains("\"currencyCode\":\"INR\"", sale.Body);
            Assert.DoesNotContain("VGML", sale.Body);
            Assert.DoesNotContain(Handler.Requests, r => r.Uri.Contains("/payments") || r.Method == "POST" && r.Uri.EndsWith("/api/nsk/v3/booking", StringComparison.Ordinal));
            Assert.Equal((BookingResponseStatus.Successful, ProductType.Flight), (response.Status, response.ProdType));
            Assert.Same(itinerary, response.FlightItinerary);
            Assert.Equal(ProviderHarness.Token, result.JSessionId);
            Assert.True(AirIndiaExpressSellKey.TryParse(result.TransactionIdentifier, out var key));
            Assert.Equal((ConfirmedFare, BagPrice + MealPrice), (key.Total, key.Extras));
        }

        [Fact]
        public async Task A_special_request_for_a_segment_not_in_the_trip_sends_nothing()
        {
            var adult = Adult();
            adult.SSRInfos = new List<SSRInfo> { Special("WCHR", "DXB-COK") };

            var error = Assert.IsType<ApiErrorResponse>(await Provider().BookSSR(Connecting(adult), new SearchResult { TransactionIdentifier = Key() }));

            Assert.Equal("The chosen special requests cannot be read. Please choose them again.", error.Error);
            Assert.Empty(Handler.Requests);
        }

        [Fact]
        public async Task A_special_request_aix_does_not_offer_the_passenger_is_refused_before_the_sale()
        {
            var adult = Adult();
            adult.SSRInfos = new List<SSRInfo> { Special("MAAS", "DEL-BOM") };
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, ConnectingSsrs());

            var error = Assert.IsType<ApiErrorResponse>(await Provider().BookSSR(Connecting(adult), new SearchResult { TransactionIdentifier = Key() }));

            Assert.Equal(AirIndiaExpressBookingExtras.ExtraNotOnSale, error.Error);
            Assert.EndsWith("/ssrs/availability", Handler.Requests[^1].Uri);
        }

        [Fact]
        public async Task BookSSR_logs_in_on_its_own_even_when_the_fare_keeps_a_search_token_and_keeps_its_new_token()
        {
            var result = new SearchResult { TransactionIdentifier = Key(), JSessionId = ProviderHarness.Token };
            Handler.Enqueue(HttpStatusCode.OK, NewLoginOk).Enqueue(HttpStatusCode.OK, TripSell((Adult1, "ADT"))).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Booking(ConfirmedFare));

            Assert.IsType<ApiOkResponse>(await Provider().BookSSR(OneWay(), result));

            Assert.Equal(new[] { "POST /api/nsk/v1/token", "POST /api/nsk/v4/trip/sell" }, Paths().Take(2));
            Assert.DoesNotContain("DELETE /api/nsk/v1/booking/journeys", Paths());
            Assert.All(Handler.Requests.Skip(1), r => Assert.Equal(NewToken, r.Authorization));
            Assert.Equal(NewToken, result.JSessionId);
        }

        [Fact]
        public async Task A_return_trip_sells_a_bag_per_journey_and_a_special_request_on_the_named_segment_in_one_call()
        {
            var adult = Adult();
            adult.BaggageCode = "PBAB,PBAC";
            adult.SSRInfos = new List<SSRInfo> { Special("WCHR", "BOM-DEL") };
            var itinerary = Itinerary(new[] { Segment("314", "DEL", "BOM"), Segment("315", "BOM", "DEL", group: 1, segmentId: 2) }, adult);
            var result = new SearchResult { TransactionIdentifier = Key(ConfirmedFare, ("J314", "F-EP"), ("J315", "F-EP")) };
            var ssrs = SsrAvailability(
                new[]
                {
                    JourneySsrs("J314", Offer("PBAB", 3, "+ 5 kg", null, (Adult1, BagPrice))),
                    JourneySsrs("J315", Offer("PBAC", 3, "+ 10 kg", null, (Adult1, 3000m)))
                },
                Array.Empty<object>(),
                new[] { SegmentSsrs("314", "DEL", "BOM", SegmentOffer("WCHR", "S1", Adult1)), SegmentSsrs("315", "BOM", "DEL", SegmentOffer("WCHR", "S2", Adult1)) });
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, ssrs).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, Booking(ConfirmedFare + BagPrice + 3000m));

            Assert.IsType<ApiOkResponse>(await Provider().BookSSR(itinerary, result));

            var sale = Assert.Single(Handler.Requests, r => r.Method == "POST" && new Uri(r.Uri).AbsolutePath == "/api/nsk/v3/booking/ssrs");
            Assert.Contains($"\"keys\":[{{\"ssrKey\":\"K-PBAB-{Adult1}\",\"count\":1}},{{\"ssrKey\":\"K-PBAC-{Adult1}\",\"count\":1}},{{\"ssrKey\":\"K-WCHR-S2-{Adult1}\",\"count\":1}}]", sale.Body);
            Assert.True(AirIndiaExpressSellKey.TryParse(result.TransactionIdentifier, out var key));
            Assert.Equal(BagPrice + 3000m, key.Extras);
        }

        [Fact]
        public async Task A_paid_special_request_is_refused_before_anything_is_sold()
        {
            var adult = Adult();
            adult.SSRInfos = new List<SSRInfo> { Special("SBHC", "DEL-BOM") };
            var ssrs = SsrAvailability(Array.Empty<object>(), Array.Empty<object>(),
                new[] { SegmentSsrs("314", "DEL", "BOM", Offer("SBHC", 0, "Special equipment Handling Fee 3 Pc", null, (Adult1, 6000m))) });
            Sold().Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, ssrs);

            var error = Assert.IsType<ApiErrorResponse>(await Provider().BookSSR(OneWay(adult), new SearchResult { TransactionIdentifier = Key() }));

            Assert.Equal(AirIndiaExpressBookingExtras.PaidSpecialRequestRefused, error.Error);
            Assert.EndsWith("/ssrs/availability", Handler.Requests[^1].Uri);
        }

        [Fact]
        public async Task A_refused_BookSSR_keeps_nothing_for_pay_now()
        {
            var result = new SearchResult { TransactionIdentifier = Key() };
            Sold().Enqueue(HttpStatusCode.BadRequest, Refusal("nsk:Contact:InvalidEmail"));

            Assert.IsType<ApiErrorResponse>(await Provider().BookSSR(OneWay(), result));

            Assert.Null(result.JSessionId);
            Assert.Equal(Key(), result.TransactionIdentifier);
        }

        [Fact]
        public async Task Pay_now_without_a_bookssr_booking_sends_nothing()
        {
            var withoutToken = Provider();
            var withoutExtras = Provider();
            withoutExtras.UseFlightSession(new SearchResult { JSessionId = ProviderHarness.Token });

            Assert.Equal(AirIndiaExpressProvider.BookingSessionExpiredMessage,
                Assert.IsType<ApiErrorResponse>(await withoutToken.Booking(OneWay(), WithExtras(0), null!)).Error);
            Assert.Equal(AirIndiaExpressProvider.BookingSessionExpiredMessage,
                Assert.IsType<ApiErrorResponse>(await withoutExtras.Booking(OneWay(), Key(), null!)).Error);
            Assert.Empty(Handler.Requests);
        }

        [Theory]
        [InlineData(HttpStatusCode.Unauthorized, null, null)]
        [InlineData(HttpStatusCode.OK, 5195.0, null)]
        [InlineData(HttpStatusCode.OK, 4995.0, Pnr)]
        public async Task Pay_now_whose_booking_in_progress_is_gone_or_different_pays_nothing(HttpStatusCode status, double? balance, string? recordLocator)
        {
            var provider = Provider();
            provider.UseFlightSession(new SearchResult { JSessionId = ProviderHarness.Token });
            Handler.Enqueue(status, balance == null ? Refusal("nsk-server:SessionTokenExpired") : Booking((decimal)balance.Value, recordLocator: recordLocator));

            var error = Assert.IsType<ApiErrorResponse>(await provider.Booking(OneWay(), WithExtras(0), null!));

            Assert.Equal(AirIndiaExpressProvider.BookingSessionExpiredMessage, error.Error);
            Assert.Equal(new[] { "GET /api/nsk/v1/booking" }, Paths());
            Assert.Equal(ProviderHarness.Token, Handler.Requests[0].Authorization);
        }

        [Fact]
        public async Task Pay_now_pays_the_bookssr_total_on_the_same_token_without_a_login()
        {
            var provider = Provider();
            provider.UseFlightSession(new SearchResult { JSessionId = ProviderHarness.Token });
            Handler.Enqueue(HttpStatusCode.OK, Booking(ConfirmedFare + BagPrice)).Enqueue(HttpStatusCode.OK, Done)
                .Enqueue(HttpStatusCode.OK, Done).Enqueue(HttpStatusCode.OK, Booking(0, status: 2, recordLocator: Pnr));

            var response = (BookingResponse)Assert.IsType<ApiOkResponse>(await provider.Booking(OneWay(), WithExtras(BagPrice), null!)).Result;

            Assert.Equal(new[] { "GET /api/nsk/v1/booking", "POST /api/nsk/v4/booking/payments", "POST /api/nsk/v3/booking", "GET /api/nsk/v1/booking" }, Paths());
            Assert.All(Handler.Requests, r => Assert.Equal(ProviderHarness.Token, r.Authorization));
            Assert.Contains("\"amount\":6995", Handler.Requests[1].Body);
            Assert.Equal((BookingResponseStatus.Successful, Pnr), (response.Status, response.PNR));
        }
    }
}
