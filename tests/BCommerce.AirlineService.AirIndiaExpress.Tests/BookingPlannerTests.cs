using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BookingTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class BookingPlannerTests
    {
        private static readonly FlightInfo[] RoundTripTwoLegsOut =
        {
            Segment("314", "DEL", "HYD", 0, 1), Segment("511", "HYD", "BOM", 0, 2), Segment("317", "BOM", "DEL", 1, 3)
        };

        private static readonly string RoundTripKey = Key(ConfirmedFare, ("J1", "F1"), ("J2", "F2"));

        private static BookingPlan? Plan(FlightItinerary itinerary, string? key = null, string? account = AccountNumber) =>
            AirIndiaExpressBookingPlanner.Plan(itinerary, key ?? Key(), account, out _);

        private static string Problem(FlightItinerary? itinerary, string? key = null, string? account = AccountNumber)
        {
            Assert.Null(AirIndiaExpressBookingPlanner.Plan(itinerary, key ?? Key(), account, out var problem));
            return problem;
        }

        [Fact]
        public void A_family_is_planned_adults_first_with_infants_kept_apart()
        {
            var child = Child();
            var infant = Infant();
            var lead = Adult();
            var plan = Plan(OneWay(child, infant, Adult("Vikram", lead: false), lead))!;

            Assert.Equal((2, 1, 1), (plan.Adults, plan.Children, plan.Infants.Count));
            Assert.Equal(new[] { "ADT", "ADT", "CHD" }, plan.Seated.Select(s => s.TypeCode));
            Assert.Same(child, plan.Seated[2].Passenger);
            Assert.Same(infant, plan.Infants[0]);
            Assert.Same(lead, plan.Lead);
            Assert.Equal("AIXAGENT01", plan.AccountNumber);
            Assert.Equal(ConfirmedFare, plan.Key.Total);
            Assert.Single(plan.Journeys);
        }

        [Fact]
        public void Without_a_lead_flag_the_first_adult_leads()
        {
            var first = Adult("Asha", lead: false);
            Assert.Same(first, Plan(OneWay(Child(), first, Adult("Vikram", lead: false)))!.Lead);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not-a-key")]
        public void A_missing_or_foreign_key_asks_to_price_again(string? key) =>
            Assert.Contains("price the flight again", Problem(OneWay(), key ?? string.Empty));

        [Fact]
        public void A_search_key_without_the_confirmed_total_is_refused() =>
            Assert.Contains("price the flight again", Problem(OneWay(), Key(total: null)));

        [Fact]
        public void An_itinerary_with_other_journeys_than_the_key_is_refused()
        {
            Assert.Contains("does not match", Problem(OneWay(), RoundTripKey));
            Assert.Contains("does not match", Problem(Itinerary(Array.Empty<FlightInfo>(), Adult())));
            Assert.Contains("does not match", Problem(null));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("  ")]
        public void No_account_number_is_refused(string? account) => Assert.Contains("no account number", Problem(OneWay(), account: account));

        [Fact]
        public void Passenger_counts_are_checked()
        {
            Assert.Contains("at least one adult", Problem(OneWay(Child())));
            Assert.Contains("at least one adult", Problem(OneWay(Adult(), new FlightPassenger { Type = PassengerType.Senior, FirstName = "S", LastName = "T", Title = "Mr", Gender = Gender.Male })));
            Assert.Contains("Each infant must travel with an adult", Problem(OneWay(Adult(), Infant(), Infant("Nia"))));
            var ten = Enumerable.Range(0, 10).Select(i => Adult($"A{i}", lead: i == 0)).ToArray();
            Assert.Contains("at most 9", Problem(OneWay(ten)));
            Assert.NotNull(Plan(OneWay(ten[..9])));
        }

        [Fact]
        public void Each_passenger_needs_name_title_gender_and_a_child_its_birth_date()
        {
            var noName = Adult();
            noName.LastName = " ";
            Assert.Equal("Passenger 1: first and last name are required.", Problem(OneWay(noName)));
            var noTitle = Child();
            noTitle.Title = "";
            Assert.Equal("Passenger 2: title is required.", Problem(OneWay(Adult(), noTitle)));
            var noGender = Adult();
            noGender.Gender = Gender.Null;
            Assert.Equal("Passenger 1: gender is required.", Problem(OneWay(noGender)));
            var noBirth = Infant();
            noBirth.DateOfBirth = default;
            Assert.Equal("Passenger 2: date of birth is required.", Problem(OneWay(Adult(), noBirth)));
            var adultNoBirth = Adult();
            adultNoBirth.DateOfBirth = default;
            Assert.NotNull(Plan(OneWay(adultNoBirth)));
        }

        [Theory]
        [InlineData(null, "+91 98400 12345")]
        [InlineData("a@b.test", "--")]
        public void The_lead_needs_an_email_and_a_phone(string? email, string phone)
        {
            var lead = Adult();
            lead.Email = email!;
            lead.CellPhone = phone;
            Assert.Contains("e-mail and mobile number", Problem(OneWay(lead)));
        }

        [Fact]
        public void A_bag_per_segment_becomes_a_bag_per_journey()
        {
            var adult = Adult();
            adult.BaggageCode = "pbab,PBAB,PBAC";
            var extras = Plan(Itinerary(RoundTripTwoLegsOut, adult), RoundTripKey)!.Seated[0].Extras;
            Assert.Equal(new[] { "PBAB", "PBAC" }, extras.BagPerJourney);
        }

        [Fact]
        public void A_bag_per_journey_and_the_baggage_type_fallback_are_read()
        {
            var adult = Adult();
            adult.BaggageType = ",PBAC";
            var extras = Plan(Itinerary(RoundTripTwoLegsOut, adult), RoundTripKey)!.Seated[0].Extras;
            Assert.Equal(new string?[] { null, "PBAC" }, extras.BagPerJourney);
        }

        [Theory]
        [InlineData("PBAB,PBAC,PBAC")]
        [InlineData("PBAB")]
        public void Bags_that_cannot_be_read_are_refused(string bags)
        {
            var adult = Adult();
            adult.BaggageCode = bags;
            Assert.Contains("baggage cannot be read", Problem(Itinerary(RoundTripTwoLegsOut, adult), RoundTripKey));
        }

        [Fact]
        public void Meals_are_one_per_segment()
        {
            var adult = Adult();
            adult.MealType = "VGML,,SICB";
            Assert.Equal(new string?[] { "VGML", null, "SICB" }, Plan(Itinerary(RoundTripTwoLegsOut, adult), RoundTripKey)!.Seated[0].Extras.MealPerSegment);
            adult.MealType = "VGML,SICB";
            Assert.Contains("meals cannot be read", Problem(Itinerary(RoundTripTwoLegsOut, adult), RoundTripKey));
        }

        [Fact]
        public void Seats_are_read_from_the_seat_list_by_segment()
        {
            var adult = Adult();
            adult.SeatInfo = "9Z(DEL-HYD)";
            adult.liPaxSeatInfo = new List<PaxSeatInfo>
            {
                new() { SeatNo = "12c", Segment = "BOM-DEL" },
                new() { SeatNo = "NoSeat", Segment = "HYD-BOM" },
                new() { SeatNo = "1A", Segment = "del-hyd" }
            };
            Assert.Equal(new string?[] { "1A", null, "12C" }, Plan(Itinerary(RoundTripTwoLegsOut, adult), RoundTripKey)!.Seated[0].Extras.SeatPerSegment);
        }

        [Fact]
        public void Seats_fall_back_to_the_seat_text()
        {
            var adult = Adult();
            adult.SeatInfo = "1a(DEL-HYD)|NoSeat(HYD-BOM)|2B(BOM-DEL)";
            Assert.Equal(new string?[] { "1A", null, "2B" }, Plan(Itinerary(RoundTripTwoLegsOut, adult), RoundTripKey)!.Seated[0].Extras.SeatPerSegment);
            var single = Adult();
            single.SeatInfo = "3C";
            Assert.Equal(new string?[] { "3C" }, Plan(OneWay(single))!.Seated[0].Extras.SeatPerSegment);
        }

        [Theory]
        [InlineData("3C")]
        [InlineData("1A(DEL-HYD)|1B(DEL-HYD)")]
        [InlineData("1A(DEL-GOI)")]
        public void Seats_that_cannot_be_placed_are_refused(string seats)
        {
            var adult = Adult();
            adult.SeatInfo = seats;
            Assert.Contains("seats cannot be read", Problem(Itinerary(RoundTripTwoLegsOut, adult), RoundTripKey));
        }

        [Fact]
        public void An_infant_cannot_have_extras()
        {
            var infant = Infant();
            infant.MealType = "BBML";
            Assert.Equal("Extras cannot be added for an infant.", Problem(OneWay(Adult(), infant)));
            infant.MealType = "BBML,X";
            Assert.Equal("Extras cannot be added for an infant.", Problem(OneWay(Adult(), infant)));
        }

        [Fact]
        public void Seated_keys_are_adults_then_children_each_in_key_order()
        {
            var plan = Plan(OneWay(Adult(), Child(), Adult("Vikram", lead: false)))!;
            var booking = TripSellData(("K-C", "CHD"), ("K-B", "ADT"), ("K-A", "adt"));

            Assert.Equal(new[] { "K-A", "K-B", "K-C" }, AirIndiaExpressTripSell.SeatedKeys(booking, plan));
            Assert.Null(AirIndiaExpressTripSell.SeatedKeys(TripSellData(("K-B", "ADT"), ("K-A", "ADT")), plan));
            Assert.Null(AirIndiaExpressTripSell.SeatedKeys(TripSellData(("K-C", "ADT"), ("K-B", "ADT"), ("K-A", "ADT")), plan));
            Assert.Null(AirIndiaExpressTripSell.SeatedKeys(null, plan));
        }

        private static NavitaireBookingData TripSellData(params (string Key, string Type)[] passengers) =>
            Http.NavitaireTransport.ReadEnvelope<NavitaireBookingData>(ExtrasTestData.TripSell(passengers))!.Data!;

        [Fact]
        public void Booking_answers_read_the_locator_status_and_balance()
        {
            var data = Http.NavitaireTransport.ReadEnvelope<NavitaireBookingData>(Booking(0, status: 2, recordLocator: Pnr))!.Data!;
            Assert.Equal(("Q7X2LM", 2, 0m, 4995m), (data.RecordLocator, data.Info!.Status, data.Breakdown!.BalanceDue, data.Breakdown.TotalAmount));
        }

        private static FlightPassenger InfantBorn(DateTime born)
        {
            var infant = Infant();
            infant.DateOfBirth = born;
            return infant;
        }

        /// <summary>Out on <see cref="Departure"/> (14 Apr 2026), back a day later (15 Apr 2026).</summary>
        private static FlightItinerary RoundTrip(params FlightPassenger[] passengers) =>
            Itinerary(new[] { Segment("314", "DEL", "BOM", 0, 1), Segment("317", "BOM", "DEL", 1, 2) }, passengers);

        private static string Problem(FlightItinerary itinerary, int journeys) =>
            Problem(itinerary, Key(ConfirmedFare, Enumerable.Range(1, journeys).Select(j => ($"J{j}", $"F{j}")).ToArray()));

        [Fact]
        public void At_most_four_infants_are_booked()
        {
            var adults = Enumerable.Range(0, 5).Select(i => Adult($"A{i}", lead: i == 0)).ToArray();
            var infants = Enumerable.Range(0, 5).Select(i => Infant($"I{i}")).ToArray();

            Assert.Equal("Air India Express books at most 4 infants in one booking.", Problem(OneWay(adults.Concat(infants).ToArray())));
            Assert.Equal(4, Plan(OneWay(adults.Concat(infants[..4]).ToArray()))!.Infants.Count);
        }

        [Fact]
        public void An_infant_younger_than_nine_days_on_departure_is_refused()
        {
            const string refused = "Passenger 2: an infant must be at least 9 days old and under 2 years old on the travel dates.";
            Assert.Equal(refused, Problem(OneWay(Adult(), InfantBorn(Departure.Date.AddDays(-8)))));
            Assert.Equal(refused, Problem(OneWay(Adult(), InfantBorn(Departure.Date.AddDays(1)))));
            Assert.NotNull(Plan(OneWay(Adult(), InfantBorn(Departure.Date.AddDays(-9)))));
        }

        [Fact]
        public void An_infant_who_turns_two_by_the_return_flight_is_refused()
        {
            var returnDate = Departure.Date.AddDays(1);

            Assert.Contains("under 2 years old", Problem(RoundTrip(Adult(), InfantBorn(returnDate.AddYears(-2))), journeys: 2));
            Assert.Contains("under 2 years old", Problem(OneWay(Adult(), InfantBorn(Departure.Date.AddYears(-2)))));
            Assert.NotNull(Plan(RoundTrip(Adult(), InfantBorn(returnDate.AddYears(-2).AddDays(1))), Key(ConfirmedFare, ("J1", "F1"), ("J2", "F2"))));
        }

        [Fact]
        public void Infant_age_is_not_checked_when_the_itinerary_carries_no_dates()
        {
            var undated = Segment("314", "DEL", "BOM");
            undated.DepartureTime = default;

            Assert.NotNull(Plan(Itinerary(new[] { undated }, Adult(), InfantBorn(new DateTime(2020, 1, 1)))));
        }

        [Fact]
        public void A_children_age_is_never_checked_as_an_infant()
        {
            var child = Child();
            child.DateOfBirth = Departure.Date.AddDays(-3);
            Assert.NotNull(Plan(OneWay(Adult(), child)));
        }

        [Fact]
        public void Every_passport_present_leaves_no_passport_problem()
        {
            var plan = Plan(OneWay(WithPassport(Adult()), WithPassport(Child()), WithPassport(Infant())))!;
            Assert.Equal(string.Empty, plan.PassportProblem);
        }

        [Fact]
        public void A_missing_passport_is_noted_with_the_passenger_position_but_does_not_stop_the_plan()
        {
            var plan = Plan(OneWay(WithPassport(Adult()), Infant()))!;
            Assert.Equal("Passenger 2: passport number, expiry date and issuing country are required for an international flight.", plan.PassportProblem);
        }

        [Fact]
        public void A_passport_without_number_expiry_or_issuing_country_is_noted()
        {
            var noNumber = WithPassport(Adult(), number: " ");
            var noExpiry = WithPassport(Adult());
            noExpiry.PassportExpiry = default;
            var noCountry = WithPassport(Adult());
            noCountry.Nationality = null!;
            noCountry.Country = new Country { CountryCode = "IND" };

            foreach (var adult in new[] { noNumber, noExpiry, noCountry })
            {
                Assert.StartsWith("Passenger 1: passport number, expiry date and issuing country are required", Plan(OneWay(adult))!.PassportProblem);
            }
        }

        [Fact]
        public void A_passport_that_expires_by_the_last_flight_is_noted()
        {
            var adult = WithPassport(Adult());
            adult.PassportExpiry = Departure.Date.AddDays(1);
            var key = Key(ConfirmedFare, ("J1", "F1"), ("J2", "F2"));
            Assert.Equal("Passenger 1: the passport expires before the last flight.", Plan(RoundTrip(adult), key)!.PassportProblem);

            adult.PassportExpiry = Departure.Date.AddDays(2);
            Assert.Equal(string.Empty, Plan(RoundTrip(adult), key)!.PassportProblem);
        }

        [Fact]
        public void The_passport_issuer_is_the_passenger_country_else_the_nationality()
        {
            var adult = WithPassport(Adult());
            Assert.Equal("IN", AirIndiaExpressBookingPlanner.PassportIssuer(adult));

            adult.Country = new Country { CountryCode = "ae" };
            Assert.Equal("AE", AirIndiaExpressBookingPlanner.PassportIssuer(adult));
        }
    }
}
