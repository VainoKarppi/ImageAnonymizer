using System.Text.Json.Serialization;

[JsonSerializable(typeof(ModelsConfig))]
[JsonSerializable(typeof(ConfigResponse))]
[JsonSerializable(typeof(SettingsDefaultsRequest))]
[JsonSerializable(typeof(HealthResponse))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(JobAcceptedResponse))]
[JsonSerializable(typeof(JobResponse))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal partial class AppJsonContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
internal partial class SettingsJsonContext : JsonSerializerContext
{
}

sealed record ErrorResponse(string detail);
