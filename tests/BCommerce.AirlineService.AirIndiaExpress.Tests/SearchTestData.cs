using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    /// <summary>Platform requests and dotREZ answers shaped like the AIX NewBooking samples.</summary>
    internal static class SearchTestData
    {
        internal static readonly DateTime Outbound = new(2026, 4, 14);
        internal static readonly DateTime Inbound = new(2026, 4, 20);
        private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);

        internal static SearchRequest OneWay(int adults = 1, int children = 0, int infants = 0, CabinClass cabin = CabinClass.Economy, string? maxStops = null) => new()
        {
            Type = SearchType.OneWay,
            AdultCount = adults,
            ChildCount = children,
            InfantCount = infants,
            MaxStops = maxStops,
            Segments = new[] { Segment("DEL", "BOM", Outbound, cabin) }
        };

        internal static SearchRequest Return(int adults = 1, int children = 0, int infants = 0) => new()
        {
            Type = SearchType.Return,
            AdultCount = adults,
            ChildCount = children,
            InfantCount = infants,
            Segments = new[] { Segment("DEL", "BOM", Outbound), Segment("BOM", "DEL", Inbound) }
        };

        internal static FlightSegment Segment(string origin, string destination, DateTime date, CabinClass cabin = CabinClass.Economy) =>
            new() { Origin = origin, Destination = destination, PreferredDepartureTime = date, flightCabinClass = cabin };

        internal static AirIndiaExpressSearchSettings Settings(string? promo = null, string baggage = "") =>
            new("INR", new[] { "R" }, new[] { "EC", "EP" }, promo, AirIndiaExpressSearchSettings.BaggageMap(baggage), null);

        // dotREZ answer building blocks (see the sample "1.5.2 SimpleAvailability with tax breakup").

        internal static object Charge(int type, decimal amount, string? code = null, string currency = "INR") => new { amount, code, type, currencyCode = currency };

        /// <summary>One passenger type's fare: base, optional promotion discount (type 7), fees (type 4) and GST (type 5).</summary>
        internal static object PaxFare(string type, int count, decimal baseFare, decimal fees, decimal gst, decimal promo = 0, decimal? fareAmount = null)
        {
            var charges = new List<object> { Charge(0, baseFare) };
            if (promo > 0)
            {
                charges.Add(Charge(7, promo, "CRPO"));
            }

            charges.Add(Charge(4, fees, "ASF"));
            charges.Add(Charge(5, gst));
            return new { passengerType = type, multiplier = count, fareAmount = fareAmount ?? baseFare - promo + fees + gst, serviceCharges = charges };
        }

        internal static object Fare(string productClass, string classOfService, params object[] passengerFares) =>
            new { productClass, classOfService, fareBasisCode = classOfService + "01H00", passengerFares };

        internal static object FareAvailability(bool sumOfSector, params object[] fares) => new { isSumOfSector = sumOfSector, fares };

        internal static object Segment(string flight, string origin, string destination, DateTime departure, int minutes) => new
        {
            designator = new { origin, destination, departure, arrival = departure.AddMinutes(minutes) },
            identifier = new { identifier = flight, carrierCode = "I5" },
            segmentKey = "SEG" + flight,
            legs = new[]
            {
                new
                {
                    legInfo = new
                    {
                        departureTimeUtc = new DateTimeOffset(departure, IndiaOffset).ToUniversalTime(),
                        arrivalTimeUtc = new DateTimeOffset(departure.AddMinutes(minutes), IndiaOffset).ToUniversalTime(),
                        departureTerminal = "3",
                        arrivalTerminal = "1",
                        equipmentType = "320"
                    }
                }
            }
        };

        internal static object Journey(string key, object[] segments, params (string FareKey, int Seats)[] fares) => new
        {
            stops = segments.Length - 1,
            journeyKey = key,
            segments,
            fares = fares.Select(f => new { fareAvailabilityKey = f.FareKey, details = new[] { new { availableCount = f.Seats, status = 1 } } }).ToArray()
        };

        internal static string Availability(object[][] trips, Dictionary<string, object> faresAvailable) => JsonSerializer.Serialize(new
        {
            data = new
            {
                // As dotREZ answers: one result per direction, each holding that direction's trip.
                results = trips.Select(t => new { trips = new[] { new { journeysAvailableByMarket = new Dictionary<string, object[]> { ["DEL|BOM"] = t } } } }).ToArray(),
                faresAvailable,
                currencyCode = "INR",
                includeTaxesAndFees = true
            }
        });

        internal static NavitaireAvailabilityData Parse(string availabilityJson) => NavitaireTransport.ReadEnvelope<NavitaireAvailabilityData>(availabilityJson)!.Data!;

        /// <summary>A direct DEL-BOM journey 314 with two fares: EC 5525 (4875 + 402 fees + 248 GST) and EP 4995.</summary>
        internal static string DirectOneWay(int seats = 30) => Availability(
            new[] { new[] { Journey("J314", new[] { Segment("314", "DEL", "BOM", Outbound.AddHours(5.75), 130) }, ("F-EC", seats), ("F-EP", seats)) } },
            new Dictionary<string, object>
            {
                ["F-EC"] = FareAvailability(false, Fare("EC", "A", PaxFare("ADT", 1, 4875, 402, 248))),
                ["F-EP"] = FareAvailability(false, Fare("EP", "Z", PaxFare("ADT", 1, 4426, 343, 226)))
            });

        /// <summary>Infant quote answer: each infant 1142 fee + 58 GST (sample 1.2.4).</summary>
        internal static string InfantQuote(int infants, decimal fee = 1142, decimal taxes = 58)
        {
            var passengers = new Dictionary<string, object>();
            for (int i = 0; i < infants; i++)
            {
                passengers[$"P{i}"] = new { passengerKey = $"P{i}", infant = new { total = fee, taxes } };
            }

            passengers["CHILD"] = new { passengerKey = "CHILD", infant = (object?)null };
            return JsonSerializer.Serialize(new { data = new { breakdown = new { passengers } } });
        }

        // Quote answers (samples "Booking_Quote_OB_INF" and 1.5.4): each segment carries its fare; amounts are per passenger.

        /// <summary>A quoted segment: the availability segment with its fare.</summary>
        internal static object QuoteSegment(string flight, string origin, string destination, DateTime departure, int minutes, object fare)
        {
            var segment = JsonSerializer.SerializeToNode(Segment(flight, origin, destination, departure, minutes))!.AsObject();
            segment["fares"] = JsonSerializer.SerializeToNode(new[] { fare });
            return segment;
        }

        /// <summary>
        /// A quote answer for one journey. <paramref name="total"/> is the breakdown total; infants (fee + taxes each) are
        /// listed per adult with an infant.
        /// </summary>
        internal static string Quote(string journeyKey, object[] segments, decimal total, int infants = 0, decimal infantFee = 1142, decimal infantTaxes = 58)
        {
            var passengers = new Dictionary<string, object>();
            for (int i = 0; i < infants; i++)
            {
                passengers[$"P{i}"] = new { passengerKey = $"P{i}", infant = new { total = infantFee, taxes = infantTaxes } };
            }

            return JsonSerializer.Serialize(new
            {
                data = new
                {
                    journeys = new[] { new { journeyKey, segments } },
                    breakdown = new { totalAmount = total, passengers }
                }
            });
        }

        internal static NavitaireQuoteData ParseQuote(string quoteJson) => NavitaireTransport.ReadEnvelope<NavitaireQuoteData>(quoteJson)!.Data!;

        internal static Airport Airport(string? code) => new() { AirportCode = code, CityCode = code, CountryCode = "IN" };
    }
}
