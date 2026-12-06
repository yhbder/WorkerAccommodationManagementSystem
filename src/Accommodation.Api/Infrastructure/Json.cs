using System.Text.Json;
using System.Text.Json.Serialization;

namespace Accommodation.Api.Infrastructure;

/// <summary>Mirror of the clients' ApiJson.Options: camelCase, enums as strings.</summary>
public static class ApiJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
}
