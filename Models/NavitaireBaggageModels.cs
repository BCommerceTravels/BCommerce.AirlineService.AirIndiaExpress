namespace BCommerce.AirlineService.AirIndiaExpress.Models
{
    /// <summary>
    /// One row of GET api/nsk/v1/booking/baggageAllowances (the answer's data is these rows per passenger key): the free
    /// allowance of one journey for one sold passenger. AIX samples 6 (Business Class, International): CBAG = cabin,
    /// STND = check-in, by total weight (weightType 2 = kilograms), maximumPieces null.
    /// </summary>
    internal sealed class NavitaireBaggageAllowance
    {
        public string? JourneyKey { get; init; }
        public string? PassengerKey { get; init; }
        public List<string?>? TypeCodes { get; init; }
        public decimal? TotalWeight { get; init; }
        public int? MaximumPieces { get; init; }
        public int? WeightType { get; init; }
    }
}
