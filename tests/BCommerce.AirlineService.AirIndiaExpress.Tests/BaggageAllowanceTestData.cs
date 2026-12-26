using System.Text.Json;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    /// <summary>GET booking/baggageAllowances answers, shaped as AIX samples 6 (Business Class, International).</summary>
    internal static class BaggageAllowanceTestData
    {
        internal static object Row(string journeyKey, string passengerKey, string typeCode, decimal weight, int weightType = 2) => new
        {
            baggageAllowanceKey = "MSExITA-",
            journeyKey,
            segmentKeys = (object?)null,
            passengerKey,
            behavior = 1,
            typeCodes = new[] { typeCode },
            maximumPieces = (int?)null,
            totalWeight = weight,
            weightType
        };

        internal static string Allowances(params (string PassengerKey, object[] Rows)[] passengers) =>
            JsonSerializer.Serialize(new { data = passengers.ToDictionary(p => p.PassengerKey, p => p.Rows) });
    }
}
