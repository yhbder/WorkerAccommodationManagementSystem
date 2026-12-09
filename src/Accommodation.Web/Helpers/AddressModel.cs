using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;

namespace Accommodation.Web.Helpers;

/// <summary>
/// Mutable form state behind <c>Components/Shared/AddressCard.razor</c>: the Saudi National Address parts, the Short
/// Address, the pin and Google's place id. The card binds to it; the owning form reads <see cref="IsValid"/> before
/// saving and sends <see cref="ToDto"/>. The Short Address is never derived from the map.
/// </summary>
public sealed class AddressModel
{
    /// <summary>Google's formatted address when the pin was picked on the map; the API composes it from the parts otherwise.</summary>
    public string? Line { get; set; }
    public string? BuildingNumber { get; set; }
    public string? Street { get; set; }
    public string? District { get; set; }
    public string? City { get; set; }
    public string? Region { get; set; }
    public string? Country { get; set; }
    public string? PostalCode { get; set; }
    public string? AdditionalNumber { get; set; }
    public string? ShortAddress { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? PlaceId { get; set; }

    public bool HasParts => AddressRules.HasParts(BuildingNumber, Street, District, City, Region, Country, PostalCode, AdditionalNumber);
    public bool IsEmpty => string.IsNullOrWhiteSpace(Line) && string.IsNullOrWhiteSpace(ShortAddress) && Latitude is null && Longitude is null && !HasParts;
    public bool HasCoordinates => Latitude is not null && Longitude is not null;

    public bool IsShortAddressValid => AddressRules.IsValidShortAddress(ShortAddress);
    public bool IsBuildingNumberValid => AddressRules.IsValidBuildingNumber(BuildingNumber);
    public bool IsPostalCodeValid => AddressRules.IsValidPostalCode(PostalCode);
    public bool IsAdditionalNumberValid => AddressRules.IsValidAdditionalNumber(AdditionalNumber);
    public bool AreCoordinatesValid => AddressRules.IsValidLatitude(Latitude) && AddressRules.IsValidLongitude(Longitude) && (Latitude is null) == (Longitude is null);
    public bool IsLineValid => Line is null || Line.Trim().Length <= AddressRules.LineMaxLength;
    public bool IsValid => IsShortAddressValid && IsBuildingNumberValid && IsPostalCodeValid && IsAdditionalNumberValid && AreCoordinatesValid && IsLineValid;

    /// <summary>The first validation message that applies, or null when the address is valid.</summary>
    public string? FirstError =>
        !IsBuildingNumberValid ? AddressMessages.BuildingNumberInvalid
        : !IsPostalCodeValid ? AddressMessages.PostalCodeInvalid
        : !IsAdditionalNumberValid ? AddressMessages.AdditionalNumberInvalid
        : !IsShortAddressValid ? AddressMessages.ShortAddressInvalid
        : !AreCoordinatesValid ? AddressMessages.CoordinatesInvalid
        : null;

    public string? MapsUrl => HasCoordinates ? AddressRules.MapsUrl(Latitude!.Value, Longitude!.Value) : null;

    /// <summary>The address on one line for display: Google's line when the pin was picked, else the parts composed.</summary>
    public string? Display => !string.IsNullOrWhiteSpace(Line) ? Line : AddressRules.Compose(BuildingNumber, Street, District, City, Region, Country, PostalCode, AdditionalNumber);

    public static AddressModel From(AddressDto? a) => a is null ? new AddressModel()
        : new AddressModel
        {
            Line = a.Line, ShortAddress = a.ShortAddress, Latitude = a.Latitude, Longitude = a.Longitude, PlaceId = a.PlaceId,
            BuildingNumber = a.BuildingNumber, Street = a.Street, District = a.District, City = a.City, Region = a.Region, Country = a.Country,
            PostalCode = a.PostalCode, AdditionalNumber = a.AdditionalNumber
        };

    public AddressModel Clone() => From(ToDto());

    public AddressDto ToDto() => new(
        T(Line), AddressRules.NormalizeShortAddress(ShortAddress), Latitude, Longitude, T(PlaceId),
        T(BuildingNumber), T(Street), T(District), T(City), T(Region), T(Country), T(PostalCode), T(AdditionalNumber));

    private static string? T(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Applies a pin picked on the map (or the device location): coordinates, Google's line and place id, and the parts Google reported (blank ones keep what was typed).</summary>
    public void ApplyPick(double lat, double lng, string? formatted, string? placeId, AddressParts? parts)
    {
        Latitude = Math.Round(lat, 6);
        Longitude = Math.Round(lng, 6);
        Line = formatted;
        PlaceId = placeId;
        if (parts is null) return;
        BuildingNumber = parts.BuildingNumber ?? BuildingNumber;
        Street = parts.Street ?? Street;
        District = parts.District ?? District;
        City = parts.City ?? City;
        Region = parts.Region ?? Region;
        Country = parts.Country ?? Country;
        PostalCode = parts.PostalCode ?? PostalCode;
    }

    public void Clear()
    {
        Line = null; ShortAddress = null; Latitude = null; Longitude = null; PlaceId = null;
        BuildingNumber = null; Street = null; District = null; City = null; Region = null; Country = null; PostalCode = null; AdditionalNumber = null;
    }

    public static string Format(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}

/// <summary>The National Address parts Google's geocoder reports for a pin (address-map.js maps the component types).</summary>
public sealed class AddressParts
{
    public string? BuildingNumber { get; set; }
    public string? Street { get; set; }
    public string? District { get; set; }
    public string? City { get; set; }
    public string? Region { get; set; }
    public string? Country { get; set; }
    public string? PostalCode { get; set; }
}

/// <summary>What address-map.js returns for a picked pin or the device location.</summary>
public sealed class PickedLocation
{
    public double Lat { get; set; }
    public double Lng { get; set; }
    public string? Formatted { get; set; }
    public string? PlaceId { get; set; }
    public AddressParts? Parts { get; set; }
}

/// <summary>Form state behind <c>Components/Shared/ContactCard.razor</c>: one employer contact being added or edited.</summary>
public sealed class ContactModel
{
    public Guid? Id { get; set; }

    [Required(ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.Required))]
    [MaxLength(200, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    public string FullName { get; set; } = "";

    [MaxLength(200, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    public string? FullNameAr { get; set; }

    [MaxLength(100, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    public string? JobTitle { get; set; }

    [MaxLength(100, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    public string? JobTitleAr { get; set; }

    [MaxLength(AddressRules.PhoneMaxLength, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    [SaudiPhone]
    public string? Phone { get; set; }

    [MaxLength(AddressRules.MobileMaxLength, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    [SaudiMobile]
    public string? Mobile { get; set; }

    [MaxLength(200, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    [EmailAddress(ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.Email))]
    public string? Email { get; set; }

    public AddressModel Address { get; set; } = new();
    public bool IsPrimary { get; set; }

    /// <summary>The name for the current UI language (Arabic under "ar" when given).</summary>
    public string DisplayName => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" && !string.IsNullOrWhiteSpace(FullNameAr) ? FullNameAr : FullName;
    public string? DisplayJobTitle => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" && !string.IsNullOrWhiteSpace(JobTitleAr) ? JobTitleAr : JobTitle;

    public static ContactModel From(EmployerContactDto c) => new()
    {
        Id = c.Id, FullName = c.FullName, FullNameAr = c.FullNameAr, JobTitle = c.JobTitle, JobTitleAr = c.JobTitleAr, Phone = c.Phone, Mobile = c.Mobile, Email = c.Email,
        Address = AddressModel.From(c.Address), IsPrimary = c.IsPrimary
    };

    public ContactModel Clone() => new()
    {
        Id = Id, FullName = FullName, FullNameAr = FullNameAr, JobTitle = JobTitle, JobTitleAr = JobTitleAr, Phone = Phone, Mobile = Mobile, Email = Email, IsPrimary = IsPrimary,
        Address = Address.Clone()
    };

    public SaveEmployerContactRequest ToRequest() => new(Id, FullName.Trim(),
        T(JobTitle), T(Mobile), T(Email), Address.ToDto(), IsPrimary, T(FullNameAr), T(JobTitleAr), T(Phone));

    private static string? T(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>A Saudi mobile number as typed (05x…, +966 5x…, 00966…) or an international number in + form; empty is fine.</summary>
public sealed class SaudiMobileAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => AddressRules.IsValidMobile(value as string);

    public override string FormatErrorMessage(string name) => AddressMessages.MobileInvalid;
}

/// <summary>A Saudi landline (01x…, +966 1x…) or mobile, or an international number in + form; empty is fine.</summary>
public sealed class SaudiPhoneAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => AddressRules.IsValidPhone(value as string);

    public override string FormatErrorMessage(string name) => AddressMessages.PhoneInvalid;
}

/// <summary>Validation messages for the address and contact cards (static, like <see cref="ValidationText"/>).</summary>
public static class AddressMessages
{
    private static bool Ar => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    public static string ShortAddressInvalid => Ar ? "العنوان المختصر هو 4 أحرف ثم 4 أرقام، مثل RRRD2929" : "The Short Address is 4 letters followed by 4 digits, e.g. RRRD2929";
    public static string BuildingNumberInvalid => Ar ? "رقم المبنى هو 4 أرقام" : "The building number is 4 digits";
    public static string PostalCodeInvalid => Ar ? "الرمز البريدي هو 5 أرقام" : "The postal code is 5 digits";
    public static string AdditionalNumberInvalid => Ar ? "الرقم الإضافي هو 4 أرقام" : "The additional number is 4 digits";
    public static string CoordinatesInvalid => Ar ? "أدخل خط العرض (−90 إلى 90) وخط الطول (−180 إلى 180) معًا" : "Enter latitude (−90 to 90) and longitude (−180 to 180) together";
    public static string MobileInvalid => Ar ? "أدخل رقم جوال سعودي (05x xxx xxxx أو +966 5x xxx xxxx) أو رقمًا دوليًا يبدأ بـ +" : "Enter a Saudi mobile number (05x xxx xxxx or +966 5x xxx xxxx) or an international number starting with +";
    public static string PhoneInvalid => Ar ? "أدخل رقم هاتف سعودي (01x xxx xxxx أو +966 1x xxx xxxx) أو رقمًا دوليًا يبدأ بـ +" : "Enter a Saudi phone number (01x xxx xxxx or +966 1x xxx xxxx) or an international number starting with +";

    /// <summary>Saudi cities offered by the City box (anything else can still be typed).</summary>
    public static readonly string[] Cities =
    [
        "Riyadh", "Jeddah", "Makkah", "Madinah", "Dammam", "Al Khobar", "Dhahran", "Jubail", "Al Ahsa", "Qatif", "Hafar Al Batin",
        "Taif", "Tabuk", "Buraidah", "Unaizah", "Hail", "Abha", "Khamis Mushait", "Najran", "Jazan", "Yanbu", "Al Baha", "Sakaka", "Arar"
    ];

    /// <summary>The 13 regions (provinces) of Saudi Arabia.</summary>
    public static readonly string[] Regions =
    [
        "Riyadh Province", "Makkah Province", "Madinah Province", "Eastern Province", "Qassim Province", "Asir Province", "Tabuk Province",
        "Hail Province", "Northern Borders Province", "Jazan Province", "Najran Province", "Al Baha Province", "Al Jawf Province"
    ];

    public static readonly string[] Countries =
    [
        AddressRules.DefaultCountry, "Bahrain", "Kuwait", "Oman", "Qatar", "United Arab Emirates", "Egypt", "Jordan", "Lebanon", "Syria", "Yemen", "Sudan",
        "India", "Pakistan", "Bangladesh", "Nepal", "Sri Lanka", "Philippines", "Indonesia", "Turkey", "United Kingdom", "United States"
    ];
}
