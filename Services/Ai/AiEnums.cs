using System.Text.Json.Serialization;

namespace HireMe.Services.Ai;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AiSlot
{
    Heavy,
    Workhorse
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AiProviderType
{
    OpenAiCompatible,
    OpenCodeGo,
    AntigravityAgy
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AiWireFormat
{
    OpenAi,
    Anthropic
}
