using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;

namespace Accommodation.Web.Helpers;

/// <summary>
/// Mutable form state behind <c>Components/Shared/AddressCard.razor</c>. The card binds to it; the owning form reads
/// <see cref="IsValid"/> before saving and sends <see cref="ToDto"/>. The Short Address is never derived from the map.
/// </summary>
public sealed class AddressModel
{
    public string? Line { get; set; }
    public string? ShortAddress { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? PlaceId { get; set; }

    public bool IsEmpty => string.IsNullOrWhiteSpace(Line) && string.IsNullOrWhiteSpace(ShortAddress) && Latitude is null && Longitude is null;
    public bool HasCoordinates => Latitude is not null && Longitude is not null;

    public bool IsShortAddressValid => AddressRules.IsValidShortAddress(ShortAddress);
    public bool AreCoordinatesValid => AddressRules.IsValidLatitude(Latitude) && AddressRules.IsValidLongitude(Longitude) && (Latitude is null) == (Longitude is null);
    public bool IsLineValid => Line is null || Line.Trim().Length <= AddressRules.LineMaxLength;
    public bool IsValid => IsShortAddressValid && AreCoordinatesValid && IsLineValid;

    public string? MapsUrl => HasCoordinates ? AddressRules.MapsUrl(Latitude!.Value, Longitude!.Value) : null;

    public static AddressModel From(AddressDto? a) => a is null ? new AddressModel()
        : new AddressModel { Line = a.Line, ShortAddress = a.ShortAddress, Latitude = a.Latitude, Longitude = a.Longitude, PlaceId = a.PlaceId };

    public AddressDto ToDto() => new(
        string.IsNullOrWhiteSpace(Line) ? null : Line.Trim(),
        AddressRules.NormalizeShortAddress(ShortAddress),
        Latitude, Longitude,
        string.IsNullOrWhiteSpace(PlaceId) ? null : PlaceId.Trim());

    public void Clear() { Line = null; ShortAddress = null; Latitude = null; Longitude = null; PlaceId = null; }

    public static string Format(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}

/// <summary>Form state behind <c>Components/Shared/ContactCard.razor</c>: one employer contact being added or edited.</summary>
public sealed class ContactModel
{
    public Guid? Id { get; set; }

    [Required(ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.Required))]
    [MaxLength(200, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    public string FullName { get; set; } = "";

    [MaxLength(100, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    public string? JobTitle { get; set; }

    [MaxLength(AddressRules.MobileMaxLength, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    [SaudiMobile]
    public string? Mobile { get; set; }

    [MaxLength(200, ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.MaxLength))]
    [EmailAddress(ErrorMessageResourceType = typeof(ValidationText), ErrorMessageResourceName = nameof(ValidationText.Email))]
    public string? Email { get; set; }

    public AddressModel Address { get; set; } = new();
    public bool IsPrimary { get; set; }

    public static ContactModel From(EmployerContactDto c) => new()
    {
        Id = c.Id, FullName = c.FullName, JobTitle = c.JobTitle, Mobile = c.Mobile, Email = c.Email, Address = AddressModel.From(c.Address), IsPrimary = c.IsPrimary
    };

    public ContactModel Clone() => new()
    {
        Id = Id, FullName = FullName, JobTitle = JobTitle, Mobile = Mobile, Email = Email, IsPrimary = IsPrimary,
        Address = new AddressModel { Line = Address.Line, ShortAddress = Address.ShortAddress, Latitude = Address.Latitude, Longitude = Address.Longitude, PlaceId = Address.PlaceId }
    };

    public SaveEmployerContactRequest ToRequest() => new(Id, FullName.Trim(),
        string.IsNullOrWhiteSpace(JobTitle) ? null : JobTitle.Trim(),
        string.IsNullOrWhiteSpace(Mobile) ? null : Mobile.Trim(),
        string.IsNullOrWhiteSpace(Email) ? null : Email.Trim(),
        Address.ToDto(), IsPrimary);
}

/// <summary>A Saudi mobile number as typed (05x…, +966 5x…, 00966…) or an international number in + form; empty is fine.</summary>
public sealed class SaudiMobileAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => AddressRules.IsValidMobile(value as string);

    public override string FormatErrorMessage(string name) => AddressMessages.MobileInvalid;
}

/// <summary>Validation messages for the address and contact cards (static, like <see cref="ValidationText"/>).</summary>
public static class AddressMessages
{
    private static bool Ar => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    public static string ShortAddressInvalid => Ar ? "العنوان المختصر هو 4 أحرف ثم 4 أرقام، مثل RRRD2929" : "The Short Address is 4 letters followed by 4 digits, e.g. RRRD2929";
    public static string CoordinatesInvalid => Ar ? "أدخل خط العرض (−90 إلى 90) وخط الطول (−180 إلى 180) معًا" : "Enter latitude (−90 to 90) and longitude (−180 to 180) together";
    public static string MobileInvalid => Ar ? "أدخل رقم جوال سعودي (05x xxx xxxx أو +966 5x xxx xxxx) أو رقمًا دوليًا يبدأ بـ +" : "Enter a Saudi mobile number (05x xxx xxxx or +966 5x xxx xxxx) or an international number starting with +";
}
