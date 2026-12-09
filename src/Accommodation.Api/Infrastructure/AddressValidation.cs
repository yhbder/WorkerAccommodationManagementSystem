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
    /// </summary>
    public static void Apply(Address target, AddressDto? source, string field = "Address")
    {
        if (source is null) return;
        var line = string.IsNullOrWhiteSpace(source.Line) ? null : source.Line.Trim();
        if (line is { Length: > AddressRules.LineMaxLength }) throw ApiProblemException.Validation($"{field}.Line", $"The address must be at most {AddressRules.LineMaxLength} characters.");
        var shortAddress = AddressRules.NormalizeShortAddress(source.ShortAddress);
        if (!AddressRules.IsValidShortAddress(shortAddress)) throw ApiProblemException.Validation($"{field}.ShortAddress", "The Short Address is 4 letters followed by 4 digits, e.g. RRRD2929.");
        if (!AddressRules.IsValidLatitude(source.Latitude)) throw ApiProblemException.Validation($"{field}.Latitude", "Latitude must be between -90 and 90.");
        if (!AddressRules.IsValidLongitude(source.Longitude)) throw ApiProblemException.Validation($"{field}.Longitude", "Longitude must be between -180 and 180.");
        if (source.Latitude is null != source.Longitude is null) throw ApiProblemException.Validation($"{field}.Latitude", "Latitude and longitude go together.");
        var placeId = string.IsNullOrWhiteSpace(source.PlaceId) ? null : source.PlaceId.Trim();
        if (placeId is { Length: > AddressRules.PlaceIdMaxLength }) throw ApiProblemException.Validation($"{field}.PlaceId", $"The place id must be at most {AddressRules.PlaceIdMaxLength} characters.");

        target.Line = line;
        target.ShortAddress = shortAddress;
        target.Latitude = source.Latitude;
        target.Longitude = source.Longitude;
        target.PlaceId = placeId;
    }

    public static AddressDto ToDto(this Address a) => new(a.Line, a.ShortAddress, a.Latitude, a.Longitude, a.PlaceId);
}
