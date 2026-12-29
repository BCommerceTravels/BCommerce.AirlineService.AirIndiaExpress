using System.Text.Json;
using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    /// <summary>dotREZ trip/sell, SSR availability and seat map answers, shaped as AIX's samples (1.1.3, 1.1.6, 1.1.8, 1.5.7, 1.5.9).</summary>
    internal static class ExtrasTestData
    {
        internal const string Adult1 = "MCFBRFQ-";
        internal const string Adult2 = "MSFBRFQ-";
        internal const string Child1 = "MiFDSEQ-";

        internal static string TripSell(params (string Key, string Type)[] passengers) => JsonSerializer.Serialize(new
        {
            data = new
            {
                currencyCode = "INR",
                passengers = passengers.ToDictionary(p => p.Key, p => (object)new { passengerKey = p.Key, passengerTypeCode = p.Type })
            }
        });

        /// <summary>A sale answer whose journey crosses a border (sample "International/Connecting": COK-IXM false, IXM-SIN true).</summary>
        internal static string InternationalTripSell(params (string Key, string Type)[] passengers) => JsonSerializer.Serialize(new
        {
            data = new
            {
                currencyCode = "INR",
                passengers = passengers.ToDictionary(p => p.Key, p => (object)new { passengerKey = p.Key, passengerTypeCode = p.Type }),
                journeys = new[] { new { segments = new[] { new { international = false }, new { international = true } } } }
            }
        });

        internal static object Offer(string code, int ssrType, string name, int? available, params (string Passenger, decimal Price)[] prices) => new
        {
            ssrCode = code,
            passengersAvailability = prices.ToDictionary(p => p.Passenger, p => (object)new { ssrKey = $"K-{code}-{p.Passenger}", passengerKey = p.Passenger, price = p.Price }),
            ssrType,
            name,
            limitPerPassenger = 1,
            available,
            inventoryControlled = available != null,
            seatDependent = false,
            feeCode = code
        };

        internal static object JourneySsrs(string journeyKey, params object[] ssrs) => new { journeyKey, ssrs };

        internal static object LegSsrs(string flight, string origin, string destination, params object[] ssrs) => new
        {
            legKey = $"L-{flight}-{origin}{destination}",
            legDetails = new { identifier = new { identifier = flight, carrierCode = "I5" }, origin, destination, departureDate = "2026-04-14T00:00:00" },
            ssrs
        };

        internal static string SsrAvailability(object[] journeySsrs, object[] legSsrs, object[]? segmentSsrs = null) =>
            JsonSerializer.Serialize(new { data = new { journeySsrs, segmentSsrs = segmentSsrs ?? Array.Empty<object>(), legSsrs } });

        /// <summary>One segment of segmentSsrs (sample 14: segmentKey, segmentDetails with identifier and stations, ssrs).</summary>
        internal static object SegmentSsrs(string flight, string origin, string destination, params object[] ssrs) => new
        {
            segmentKey = $"S-{flight}-{origin}{destination}",
            segmentDetails = new { identifier = new { identifier = flight, carrierCode = "I5" }, origin, destination, departureDate = "2026-04-14T00:00:00" },
            ssrs
        };

        internal static NavitaireSsrAvailabilityData ParseSsrs(string json) => NavitaireTransport.ReadEnvelope<NavitaireSsrAvailabilityData>(json)!.Data!;

        internal static object Unit(string designator, int group, int availability = 5, bool assignable = true, int type = 1, params string[] properties) => new
        {
            unitKey = $"U-{designator}",
            assignable,
            availability,
            compartmentDesignator = "Y",
            designator,
            type,
            group,
            properties = properties.Select(p => new { code = p, value = "True" }).ToArray()
        };

        /// <summary>A seat fee as AIX sends it: SEAT (type 6) plus CGST and SGST (type 5).</summary>
        internal static object[] SeatFee(decimal seat, decimal gst) => new object[]
        {
            new { amount = seat, code = "SEAT", type = 6, currencyCode = "INR" },
            new { amount = gst, code = "CGST", type = 5, currencyCode = "INR" },
            new { amount = gst, code = "SGST", type = 5, currencyCode = "INR" }
        };

        internal static object SeatMapEntry(string origin, string destination, object[] units, Dictionary<string, Dictionary<int, object[]>> fees) => new
        {
            seatMap = new
            {
                name = "Airbus 320@180 (Y180)-I5",
                arrivalStation = destination,
                departureStation = origin,
                equipmentType = "320",
                availableUnits = units.Length,
                decks = new Dictionary<string, object>
                {
                    ["1"] = new { number = 1, compartments = new Dictionary<string, object> { ["Y"] = new { designator = "Y", units } } }
                }
            },
            fees = fees.ToDictionary(p => p.Key, p => (object)new
            {
                passengerKey = p.Key,
                groups = p.Value.ToDictionary(g => g.Key.ToString(), g => (object)new { group = g.Key, fees = new[] { new { code = "SEAT", serviceCharges = g.Value } } })
            })
        };

        internal static string SeatMap(params object[] entries) => JsonSerializer.Serialize(new { data = entries });

        internal static List<NavitaireSeatMapEntry?> ParseSeatMap(string json) => NavitaireTransport.ReadEnvelope<List<NavitaireSeatMapEntry?>>(json)!.Data!;

        /// <summary>Every passenger pays the same fee for each group.</summary>
        internal static Dictionary<string, Dictionary<int, object[]>> SameFees(IEnumerable<string> passengers, Dictionary<int, object[]> groups) =>
            passengers.ToDictionary(p => p, _ => groups);
    }
}
