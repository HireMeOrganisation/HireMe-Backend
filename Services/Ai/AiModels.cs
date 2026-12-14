namespace HireMe.Services.Ai;

public record AiSlotConfig(
    AiSlot Slot,
    AiProviderType Provider,
    string BaseUrl,
    string ApiKey,
    bool HasApiKey,
    string Model,
    AiWireFormat WireFormat,
    string ExecutablePath,
    string Effort,
    string Agent,
    int TimeoutSeconds,
    double Temperature,
    int MaxTokens);

public record AiModelOption(
    string Id,
    string DisplayName);

public record AiImageAttachment(
    string FileName,
    string ContentType,
    byte[] Data);

public record AiCompletionRequest(
    string SystemPrompt,
    string UserPrompt,
    string? JsonSchema = null,
    string? SessionId = null,
    List<AiImageAttachment>? Images = null,
    IAiToolExecutor? ToolExecutor = null,
    int MaxToolTurns = 8);

public record AiCompletionResponse(
    bool Success,
    string Content,
    string? ErrorMessage = null,
    long LatencyMs = 0,
    List<string>? ToolCallsUsed = null);

public record AiConnectionTestResult(
    bool Success,
    string Message,
    long LatencyMs,
    string? SampleOutput = null);

public record AiModelDiscoveryResult(
    bool Success,
    List<AiModelOption> Models,
    string? ErrorMessage = null);
