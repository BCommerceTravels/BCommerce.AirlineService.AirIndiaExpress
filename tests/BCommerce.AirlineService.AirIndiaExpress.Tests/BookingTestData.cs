using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared;
using BCommerce.Shared.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    /// <summary>Itineraries, passengers and dotREZ booking answers for the booking tests (shapes of AIX samples 1.5.11–1.5.14).</summary>
    internal static class BookingTestData
    {
        internal const string AccountNumber = "aixagent01";
        internal const string Pnr = "Q7X2LM";
        internal const decimal ConfirmedFare = 4995m;

        internal static readonly DateTime Departure = new(2026, 4, 14, 5, 45, 0);

        internal static FlightInfo Segment(string flight, string origin, string destination, int group = 0, int segmentId = 1) => new()
        {
            Group = group,
            SegmentId = segmentId,
            FareInfoKey = segmentId.ToString(),
            Airline = "I5",
            FlightNumber = flight,
            Origin = new Airport { AirportCode = origin },
            Destination = new Airport { AirportCode = destination },
            DepartureTime = Departure.AddDays(group)
        };

        internal static FlightPassenger Adult(string first = "Asha", bool lead = true) => new()
        {
            Type = PassengerType.Adult,
            IsLeadPax = lead,
            Title = "Mrs.",
            FirstName = first,
            LastName = "Verma",
            Gender = Gender.Female,
            DateOfBirth = new DateTime(1990, 2, 3),
            Email = "asha.verma@example.test",
            CellPhone = "+91 98400-12345",
            Nationality = new Country { CountryCode = "in" },
            AddressLine1 = "12 Park Street",
            City = "Delhi"
        };

        internal static FlightPassenger Child(string first = "Rohan") => new()
        {
            Type = PassengerType.Child,
            Title = "Mstr",
            FirstName = first,
            LastName = "Verma",
            Gender = Gender.Male,
            DateOfBirth = new DateTime(2018, 6, 1),
            Nationality = new Country { CountryCode = "IN" }
        };

        internal static FlightPassenger Infant(string first = "Mira") => new()
        {
            Type = PassengerType.Infant,
            Title = "Miss",
            FirstName = first,
            LastName = "Verma",
            Gender = Gender.Female,
            DateOfBirth = new DateTime(2025, 11, 20),
            Nationality = new Country { CountryCode = "IN" }
        };

        internal static readonly DateTime PassportExpiry = new(2031, 1, 1);

        /// <summary>The passenger with a passport (issuing country from the nationality, as the UI sends most often).</summary>
        internal static FlightPassenger WithPassport(FlightPassenger passenger, string number = "z1234567")
        {
            passenger.PassportNo = number;
            passenger.PassportExpiry = PassportExpiry;
            return passenger;
        }

        internal static FlightItinerary Itinerary(FlightInfo[] segments, params FlightPassenger[] passengers) => new()
        {
            Segments = segments,
            Passenger = passengers,
            ValidatingAirlineCode = "I5"
        };

        internal static FlightItinerary OneWay(params FlightPassenger[] passengers) =>
            Itinerary(new[] { Segment("314", "DEL", "BOM") }, passengers.Length == 0 ? new[] { Adult() } : passengers);

        internal static string Key(decimal? total = ConfirmedFare, params (string Journey, string FareKey)[] journeys) => new AirIndiaExpressSellKey
        {
            Journeys = (journeys.Length == 0 ? new (string Journey, string FareKey)[] { ("J314", "F-EP") } : journeys)
                .Select(j => new AirIndiaExpressJourneySellKey { JourneyKey = j.Journey, FareAvailabilityKey = j.FareKey }).ToList(),
            Total = total,
            Currency = total == null ? null : "INR"
        }.Format();

        internal static string Booking(decimal balanceDue, int status = 1, string? recordLocator = null) => JsonSerializer.Serialize(new
        {
            data = new
            {
                recordLocator,
                currencyCode = "INR",
                info = new { status, paidStatus = balanceDue == 0 ? 1 : 0 },
                breakdown = new { balanceDue, totalAmount = ConfirmedFare }
            }
        });

        internal const string Done = "{\"data\":null}";

        internal static string Refusal(string code) => JsonSerializer.Serialize(new { errors = new[] { new { code } }, data = (object?)null });
    }
}
