using System.Text.Json.Serialization.Metadata;

namespace ServiceLib.Services.SaeidPgImport;

/// <summary>
/// Source-generated JSON metadata for the SaeidPG backup DTOs (the app is AOT-published, so
/// System.Text.Json reflection is unavailable; JsonUtils.cs does the same with AppJsonContext).
/// CamelCase on write (Gson's field names on Android), case-insensitive / lenient on read.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(SaeidPgSubscriptionJson))]
[JsonSerializable(typeof(SaeidPgCfDialModeSnapshotJson))]
[JsonSerializable(typeof(SaeidPgProfileJson))]
[JsonSerializable(typeof(SaeidPgRulesetJson))]
[JsonSerializable(typeof(List<SaeidPgRulesetJson>))]
[JsonSerializable(typeof(SaeidPgServerAffiliationJson))]
[JsonSerializable(typeof(List<string>))]
internal partial class SaeidPgJsonContext : JsonSerializerContext
{
}

/// <summary>Lenient, AOT-safe (de)serialization for the SaeidPG backup DTOs.</summary>
public static class SaeidPgJson
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(SaeidPgJsonContext.Default.Options)
        {
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
        };
        return options;
    }

    /// <summary>Deserializes <typeparamref name="T" /> with the generated metadata; default when T is not registered.</summary>
    public static T? Deserialize<T>(string? json)
    {
        if (string.IsNullOrEmpty(json) || Options.GetTypeInfo(typeof(T)) is not JsonTypeInfo<T> info)
        {
            return default;
        }
        return JsonSerializer.Deserialize(json, info);
    }

    /// <summary>Serializes <paramref name="value" /> (camelCase, nulls omitted) with the generated metadata.</summary>
    public static string Serialize<T>(T value)
        => Options.GetTypeInfo(typeof(T)) is JsonTypeInfo<T> info
            ? JsonSerializer.Serialize(value, info)
            : JsonSerializer.Serialize(value.ToString());
}
