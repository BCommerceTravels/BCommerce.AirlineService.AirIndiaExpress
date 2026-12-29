using BCommerce.AirlineService.AirIndiaExpress.Http;
using BCommerce.AirlineService.AirIndiaExpress.Mapping;
using BCommerce.Shared.Models;
using Xunit;
using static BCommerce.AirlineService.AirIndiaExpress.Tests.BookingTestData;

namespace BCommerce.AirlineService.AirIndiaExpress.Tests
{
    public class BookingRequestsTests
    {
        [Fact]
        public void The_primary_contact_is_the_lead_with_phone_digits_and_email_notice()
        {
            var body = NavitaireTransport.Serialize(AirIndiaExpressBookingRequests.PrimaryContact(Adult()));

            Assert.Contains("\"contactTypeCode\":\"P\"", body);
            Assert.Contains("\"phoneNumbers\":[{\"type\":\"Home\",\"number\":\"919840012345\"}]", body);
            Assert.Contains("\"emailAddress\":\"asha.verma@example.test\"", body);
            Assert.Contains("\"distributionOption\":\"Email\"", body);
            Assert.Contains("\"name\":{\"first\":\"Asha\"", body);
            Assert.Contains("\"title\":\"MRS\"", body);
            Assert.Contains("\"lineOne\":\"12 Park Street\"", body);
            Assert.Contains("\"city\":\"Delhi\"", body);
        }

        [Fact]
        public void A_lead_without_an_address_sends_none()
        {
            var lead = Adult();
            lead.AddressLine1 = null!;
            lead.City = null!;
            Assert.Null(AirIndiaExpressBookingRequests.PrimaryContact(lead).Address);
        }

        [Fact]
        public void The_gst_contact_carries_the_gstin_in_capitals()
        {
            var itinerary = OneWay();
            Assert.Null(AirIndiaExpressBookingRequests.GstContact(itinerary));

            itinerary.GstNumber = " 27aapfu0939f1zv ";
            itinerary.GstCompanyName = "Verma Traders";
            itinerary.GstCompanyEmail = "gst@verma.test";
            itinerary.GstCompanyContactNumber = "022-4000 1000";
            var gst = AirIndiaExpressBookingRequests.GstContact(itinerary)!;

            Assert.Equal(("G", "27AAPFU0939F1ZV", "Verma Traders", "gst@verma.test"), (gst.ContactTypeCode, gst.CustomerNumber, gst.CompanyName, gst.EmailAddress));
            Assert.Equal("02240001000", Assert.Single(gst.PhoneNumbers!).Number);
            Assert.Null(gst.Address);
        }

        [Fact]
        public void A_passenger_update_sends_name_gender_birth_date_and_two_letter_countries()
        {
            var body = NavitaireTransport.Serialize(AirIndiaExpressBookingRequests.Passenger(Adult()));

            Assert.Contains("\"nationality\":\"IN\"", body);
            Assert.Contains("\"residentCountry\":\"IN\"", body);
            Assert.Contains("\"gender\":\"Female\"", body);
            Assert.Contains("\"dateOfBirth\":\"1990-02-03\"", body);
            Assert.Contains("\"last\":\"Verma\"", body);
        }

        [Fact]
        public void A_country_that_is_not_a_two_letter_code_is_left_out()
        {
            var adult = Adult();
            adult.Nationality = new Country { CountryCode = "IND" };
            adult.DateOfBirth = default;
            var info = AirIndiaExpressBookingRequests.Passenger(adult).Info!;
            Assert.Equal((null, null, null), (info.Nationality, info.ResidentCountry, info.DateOfBirth));
        }

        [Fact]
        public void An_infant_is_sent_with_its_birth_date()
        {
            var infant = AirIndiaExpressBookingRequests.Infant(Infant());
            Assert.Equal(("2025-11-20", "Female", "MISS", "Mira"), (infant.DateOfBirth, infant.Gender, infant.Name!.Title, infant.Name.First));
        }

        [Fact]
        public void The_payment_is_the_agency_deposit_of_the_balance()
        {
            var body = NavitaireTransport.Serialize(AirIndiaExpressBookingRequests.Payment(5395.5m, " aixagent01 ", "INR"));

            Assert.Contains("\"paymentMethodCode\":\"AG\"", body);
            Assert.Contains("\"amount\":5395.5", body);
            Assert.Contains("\"ACCTNO\":\"AIXAGENT01\"", body);
            Assert.Contains("\"AMT\":\"5395.5\"", body);
            Assert.Contains("\"currencyCode\":\"INR\"", body);
            Assert.Contains("\"installments\":1", body);
        }

        [Fact]
        public void A_passport_is_sent_as_document_type_p_with_capitals_and_no_title()
        {
            var body = NavitaireTransport.Serialize(AirIndiaExpressBookingRequests.Passport(WithPassport(Adult())));

            Assert.Contains("\"documentTypeCode\":\"P\"", body);
            Assert.Contains("\"number\":\"Z1234567\"", body);
            Assert.Contains("\"expirationDate\":\"2031-01-01\"", body);
            Assert.Contains("\"issuedByCode\":\"IN\"", body);
            Assert.Contains("\"nationality\":\"IN\"", body);
            Assert.Contains("\"gender\":\"Female\"", body);
            Assert.Contains("\"dateOfBirth\":\"1990-02-03\"", body);
            Assert.Contains("\"name\":{\"first\":\"Asha\",\"last\":\"Verma\"}", body);
        }

        [Fact]
        public void An_adult_passport_without_a_birth_date_sends_none()
        {
            var adult = WithPassport(Adult());
            adult.DateOfBirth = default;
            Assert.Null(AirIndiaExpressBookingRequests.Passport(adult).DateOfBirth);
        }
    }
}
