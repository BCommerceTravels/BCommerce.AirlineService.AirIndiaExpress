using System.Globalization;
using BCommerce.AirlineService.AirIndiaExpress.Common;
using BCommerce.AirlineService.AirIndiaExpress.Models;
using BCommerce.Shared.Models;

namespace BCommerce.AirlineService.AirIndiaExpress.Mapping
{
    /// <summary>The bodies of the booking steps (design doc §9), from the itinerary as the plan checked it.</summary>
    internal static class AirIndiaExpressBookingRequests
    {
        internal const string PrimaryContactType = "P";
        internal const string GstContactType = "G";
        private const string HomePhone = "Home";
        private const string EmailDistribution = "Email";

        /// <summary>The primary contact: the lead passenger, notified by e-mail.</summary>
        internal static NavitaireContactRequest PrimaryContact(FlightPassenger lead) => new()
        {
            ContactTypeCode = PrimaryContactType,
            PhoneNumbers = new List<NavitairePhoneNumber> { new() { Type = HomePhone, Number = AirIndiaExpressBookingPlanner.Digits(lead.CellPhone) } },
            Address = Address(lead),
            EmailAddress = lead.Email.Trim(),
            DistributionOption = EmailDistribution,
            Name = Name(lead)
        };

        /// <summary>The GST contact (spec 3.12: only at creation), or null when the itinerary has no GST number.</summary>
        internal static NavitaireContactRequest? GstContact(FlightItinerary itinerary)
        {
            if (string.IsNullOrWhiteSpace(itinerary.GstNumber))
            {
                return null;
            }

            string phone = AirIndiaExpressBookingPlanner.Digits(itinerary.GstCompanyContactNumber);
            return new NavitaireContactRequest
            {
                ContactTypeCode = GstContactType,
                CustomerNumber = itinerary.GstNumber.Trim().ToUpperInvariant(),
                CompanyName = Trimmed(itinerary.GstCompanyName),
                EmailAddress = Trimmed(itinerary.GstCompanyEmail),
                PhoneNumbers = phone.Length > 0 ? new List<NavitairePhoneNumber> { new() { Type = HomePhone, Number = phone } } : null,
                Address = Trimmed(itinerary.GstCompanyAddress) is { } line ? new NavitaireAddress { LineOne = line } : null
            };
        }

        internal static NavitairePassengerUpdate Passenger(FlightPassenger passenger) => new()
        {
            Name = Name(passenger),
            Info = new NavitairePassengerInfo
            {
                Nationality = CountryCode(passenger.Nationality),
                ResidentCountry = CountryCode(passenger.Country) ?? CountryCode(passenger.Nationality),
                Gender = AirIndiaExpressBookingPlanner.GenderName(passenger.Gender)!,
                DateOfBirth = passenger.DateOfBirth == default ? null : Date(passenger.DateOfBirth)
            }
        };

        internal static NavitaireInfantRequest Infant(FlightPassenger infant) => new()
        {
            Name = Name(infant),
            DateOfBirth = Date(infant.DateOfBirth),
            Gender = AirIndiaExpressBookingPlanner.GenderName(infant.Gender)!,
            Nationality = CountryCode(infant.Nationality),
            ResidentCountry = CountryCode(infant.Country) ?? CountryCode(infant.Nationality)
        };

        /// <summary>A passenger's or infant's passport (international only; the plan has checked every field is there).</summary>
        internal static NavitaireTravelDocumentRequest Passport(FlightPassenger passenger) => new()
        {
            DocumentTypeCode = AirIndiaExpressConstants.PassportDocumentType,
            Number = passenger.PassportNo.Trim().ToUpperInvariant(),
            ExpirationDate = Date(passenger.PassportExpiry),
            IssuedByCode = AirIndiaExpressBookingPlanner.PassportIssuer(passenger)!,
            Nationality = CountryCode(passenger.Nationality),
            Gender = AirIndiaExpressBookingPlanner.GenderName(passenger.Gender)!,
            DateOfBirth = passenger.DateOfBirth == default ? null : Date(passenger.DateOfBirth),
            // As the passport reads: the samples send no title here.
            Name = new NavitaireName { First = passenger.FirstName.Trim(), Last = passenger.LastName.Trim() }
        };

        /// <summary>The agency deposit of exactly the balance due, from the agent's account (capital letters, spec 4.5.1).</summary>
        internal static NavitairePaymentRequest Payment(decimal balanceDue, string accountNumber, string currency)
        {
            string amount = balanceDue.ToString(CultureInfo.InvariantCulture);
            return new NavitairePaymentRequest
            {
                PaymentMethodCode = AirIndiaExpressConstants.AgencyPaymentMethod,
                Amount = balanceDue,
                PaymentFields = new Dictionary<string, string> { ["ACCTNO"] = accountNumber.Trim().ToUpperInvariant(), ["AMT"] = amount },
                CurrencyCode = currency
            };
        }

        private static NavitaireName Name(FlightPassenger passenger) => new()
        {
            First = passenger.FirstName.Trim(),
            Last = passenger.LastName.Trim(),
            Title = passenger.Title?.Trim().TrimEnd('.').ToUpperInvariant()
        };

        private static NavitaireAddress? Address(FlightPassenger passenger)
        {
            string? line = Trimmed(passenger.AddressLine1);
            string? city = Trimmed(passenger.City);
            string? country = CountryCode(passenger.Country);
            return line == null && city == null && country == null ? null : new NavitaireAddress { LineOne = line, City = city, CountryCode = country };
        }

        private static string? CountryCode(Country? country) => AirIndiaExpressBookingPlanner.CountryCode(country);

        private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static string Date(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
