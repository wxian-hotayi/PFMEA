using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pfmea.Services.Revisions;

/// <summary>Serializer options for revision/audit files — identical conventions to the repositories
/// (camelCase, indented, enums as camelCase strings) so files read consistently across the app.</summary>
internal static class RevisionJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
