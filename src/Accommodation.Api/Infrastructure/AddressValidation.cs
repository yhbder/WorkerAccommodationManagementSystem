using Accommodation.Api.Auth;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Common;

namespace Accommodation.Api.Infrastructure;

/// <summary>Validates an <see cref="AddressDto"/> from a request and copies it onto an owned <see cref="Address"/>.</summary>
public static class AddressValidation
{
    /// <summary>
    /// A null <paramref name="source"/> leaves the stored address alone (older clients); otherwise every field is replaced,
    /// so an empty DTO clears the address. <paramref name="field"/> prefixes the validation error keys ("Address.ShortAddress").
    /// The one-line <see cref="Address.Line"/> is what the client sent (Google's formatted address) or, when blank, the
    /// National Address parts composed in order.
    /// </summary>
    public static void Apply(Address target, AddressDto? source, string field = "Address")
    {
        if (source is null) return;
        var line = Text(source.Line, AddressRules.LineMaxLength, $"{field}.Line", "The address");
        var shortAddress = AddressRules.NormalizeShortAddress(source.ShortAddress);
        if (!AddressRules.IsValidShortAddress(shortAddress)) throw ApiProblemException.Validation($"{field}.ShortAddress", "The Short Address is 4 letters followed by 4 digits, e.g. RRRD2929.");
        if (!AddressRules.IsValidLatitude(source.Latitude)) throw ApiProblemException.Validation($"{field}.Latitude", "Latitude must be between -90 and 90.");
        if (!AddressRules.IsValidLongitude(source.Longitude)) throw ApiProblemException.Validation($"{field}.Longitude", "Longitude must be between -180 and 180.");
        if (source.Latitude is null != source.Longitude is null) throw ApiProblemException.Validation($"{field}.Latitude", "Latitude and longitude go together.");
        var placeId = Text(source.PlaceId, AddressRules.PlaceIdMaxLength, $"{field}.PlaceId", "The place id");

        var buildingNumber = Text(source.BuildingNumber, AddressRules.NumberMaxLength, $"{field}.BuildingNumber", "The building number");
        if (!AddressRules.IsValidBuildingNumber(buildingNumber)) throw ApiProblemException.Validation($"{field}.BuildingNumber", "The building number is 4 digits.");
        var street = Text(source.Street, AddressRules.StreetMaxLength, $"{field}.Street", "The street");
        var district = Text(source.District, AddressRules.DistrictMaxLength, $"{field}.District", "The district");
        var city = Text(source.City, AddressRules.CityMaxLength, $"{field}.City", "The city");
        var region = Text(source.Region, AddressRules.RegionMaxLength, $"{field}.Region", "The region");
        var country = Text(source.Country, AddressRules.CountryMaxLength, $"{field}.Country", "The country");
        var postalCode = Text(source.PostalCode, AddressRules.NumberMaxLength, $"{field}.PostalCode", "The postal code");
        if (!AddressRules.IsValidPostalCode(postalCode)) throw ApiProblemException.Validation($"{field}.PostalCode", "The postal code is 5 digits.");
        var additionalNumber = Text(source.AdditionalNumber, AddressRules.NumberMaxLength, $"{field}.AdditionalNumber", "The additional number");
        if (!AddressRules.IsValidAdditionalNumber(additionalNumber)) throw ApiProblemException.Validation($"{field}.AdditionalNumber", "The additional number is 4 digits.");

        target.Line = line ?? AddressRules.Compose(buildingNumber, street, district, city, region, country, postalCode, additionalNumber);
        target.ShortAddress = shortAddress;
        target.Latitude = source.Latitude;
        target.Longitude = source.Longitude;
        target.PlaceId = placeId;
        target.BuildingNumber = buildingNumber;
        target.Street = street;
        target.District = district;
        target.City = city;
        target.Region = region;
        target.Country = country;
        target.PostalCode = postalCode;
        target.AdditionalNumber = additionalNumber;
    }

    private static string? Text(string? value, int max, string field, string what)
    {
        var t = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (t is not null && t.Length > max) throw ApiProblemException.Validation(field, $"{what} must be at most {max} characters.");
        return t;
    }

    public static AddressDto ToDto(this Address a) => new(a.Line, a.ShortAddress, a.Latitude, a.Longitude, a.PlaceId,
        a.BuildingNumber, a.Street, a.District, a.City, a.Region, a.Country, a.PostalCode, a.AdditionalNumber);
}
