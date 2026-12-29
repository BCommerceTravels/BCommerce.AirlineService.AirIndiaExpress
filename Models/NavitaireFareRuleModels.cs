namespace BCommerce.AirlineService.AirIndiaExpress.Models
{
    /// <summary>
    /// Body of POST api/nsk/v1/resources/settings, the call every AIX sample uses for fare rules (design doc §7):
    /// <c>{"path":"Web/DotREZ/Settings/FareRules/{ProductClass}"}</c>.
    /// </summary>
    internal sealed class NavitaireResourceSettingRequest
    {
        public string Path { get; init; } = string.Empty;
    }

    /// <summary>
    /// The answer's data: one resource item. For fare rules <c>Name</c> is the product class and <c>Data</c> the rule text
    /// (plain text with CRLF line breaks); the other fields (resourceCategoryItemId, contentType …) are not read.
    /// </summary>
    internal sealed class NavitaireResourceSetting
    {
        public string? Name { get; init; }
        public string? Data { get; init; }
    }
}
