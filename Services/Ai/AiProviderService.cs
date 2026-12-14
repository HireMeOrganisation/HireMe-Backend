using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Services.Configurator;

namespace HireMe.Services.Ai;

/// <summary>
/// Unified AI provider layer supporting OpenAI-Compatible endpoints, OpenCode Go,
/// and Antigravity's headless <c>agy</c> CLI agent for both Heavy and Workhorse slots.
/// API keys are resolved exclusively from application configuration (<c>appsettings*.json</c> / env vars).
/// </summary>
[Service]
[Autowire]
public partial class AiProviderService
{
    public const string DefaultOpenCodeGoBaseUrl = "https://opencode.ai/inference/go/v1";
    public const string DefaultOpenAiBaseUrl = "https://api.openai.com/v1";
    private const string ClientUserAgent = "HireMe-CVAgent/1.0";

    private readonly IConfiguratorService _configuratorService;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<AiProviderService> _logger;

    public AiProviderService(
        IConfiguratorService configuratorService,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<AiProviderService> logger)
    {
        _configuratorService = configuratorService;
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>
    /// Resolves the API key for a given slot from <c>appsettings</c> (<c>Ai:HeavyApiKey</c> or <c>Ai:WorkhorseApiKey</c>).
    /// </summary>
    public string ResolveApiKey(AiSlot slot)
    {
        var keyName = slot == AiSlot.Heavy ? "Ai:HeavyApiKey" : "Ai:WorkhorseApiKey";
        return _configuration[keyName]?.Trim() ?? string.Empty;
    }

    public async Task<AiSlotConfig> GetSlotConfigAsync(AiSlot slot)
    {
        var keys = GetSlotSettingKeys(slot);

        var providerStr = await _configuratorService.GetOrDefault(keys.Provider, "OpenAiCompatible");
        var provider = Enum.TryParse<AiProviderType>(providerStr, ignoreCase: true, out var parsedProvider)
            ? parsedProvider
            : AiProviderType.OpenAiCompatible;

        var wireStr = await _configuratorService.GetOrDefault(keys.WireFormat, "OpenAi");
        var wireFormat = Enum.TryParse<AiWireFormat>(wireStr, ignoreCase: true, out var parsedWire)
            ? parsedWire
            : AiWireFormat.OpenAi;

        var defaultBaseUrl = provider == AiProviderType.OpenCodeGo
            ? DefaultOpenCodeGoBaseUrl
            : DefaultOpenAiBaseUrl;

        var baseUrl = await _configuratorService.GetOrDefault(keys.BaseUrl, defaultBaseUrl);
        var apiKey = ResolveApiKey(slot);
        var model = await _configuratorService.GetOrDefault(keys.Model, string.Empty);
        var executablePath = await _configuratorService.GetOrDefault(keys.ExecutablePath, "agy");
        var effort = await _configuratorService.GetOrDefault(keys.Effort, string.Empty);
        var agent = await _configuratorService.GetOrDefault(keys.Agent, string.Empty);
        var timeoutSeconds = await _configuratorService.GetInt(keys.TimeoutSeconds, slot == AiSlot.Heavy ? 180 : 120);
        var temperature = await _configuratorService.GetDouble(keys.Temperature, slot == AiSlot.Heavy ? 0.4 : 0.5);
        var maxTokens = await _configuratorService.GetInt(keys.MaxTokens, slot == AiSlot.Heavy ? 4096 : 8192);

        return new AiSlotConfig(
            Slot: slot,
            Provider: provider,
            BaseUrl: baseUrl,
            ApiKey: apiKey,
            HasApiKey: !string.IsNullOrWhiteSpace(apiKey),
            Model: model,
            WireFormat: wireFormat,
            ExecutablePath: executablePath,
            Effort: effort,
            Agent: agent,
            TimeoutSeconds: Math.Max(timeoutSeconds, 0),
            Temperature: Math.Clamp(temperature, 0.0, 2.0),
            MaxTokens: Math.Clamp(maxTokens, 64, 65536));
    }

    public async Task SaveSlotConfigAsync(
        AiSlot slot,
        AiProviderType provider,
        string baseUrl,
        string model,
        AiWireFormat wireFormat,
        string executablePath,
        string effort,
        string agent,
        int timeoutSeconds,
        double temperature,
        int maxTokens)
    {
        var keys = GetSlotSettingKeys(slot);

        await _configuratorService.Set(keys.Provider, provider.ToString());
        await _configuratorService.Set(keys.BaseUrl, baseUrl.Trim());
        await _configuratorService.Set(keys.Model, model.Trim());
        await _configuratorService.Set(keys.WireFormat, wireFormat.ToString());
        await _configuratorService.Set(keys.ExecutablePath,
            string.IsNullOrWhiteSpace(executablePath) ? "agy" : executablePath.Trim());
        await _configuratorService.Set(keys.Effort, effort.Trim());
        await _configuratorService.Set(keys.Agent, agent.Trim());
        await _configuratorService.Set(keys.TimeoutSeconds, Math.Max(timeoutSeconds, 0).ToString(CultureInfo.InvariantCulture));
        await _configuratorService.Set(keys.Temperature, Math.Clamp(temperature, 0.0, 2.0).ToString(CultureInfo.InvariantCulture));
        await _configuratorService.Set(keys.MaxTokens, Math.Clamp(maxTokens, 64, 65536).ToString(CultureInfo.InvariantCulture));
    }

    public async Task<AiCompletionResponse> CompleteAsync(
        AiSlot slot,
        AiCompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        var config = await GetSlotConfigAsync(slot);
        return await CompleteWithConfigAsync(config, request, cancellationToken);
    }

    public async Task<AiModelDiscoveryResult> ListModelsAsync(
        AiSlotConfig config,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return config.Provider switch
            {
                AiProviderType.AntigravityAgy => await ListAgyModelsAsync(config, cancellationToken),
                AiProviderType.OpenCodeGo => await ListHttpModelsAsync(
                    string.IsNullOrWhiteSpace(config.BaseUrl) ? DefaultOpenCodeGoBaseUrl : config.BaseUrl,
                    config.ApiKey,
                    isOpenCodeGo: true,
                    cancellationToken),
                _ => await ListHttpModelsAsync(
                    string.IsNullOrWhiteSpace(config.BaseUrl) ? DefaultOpenAiBaseUrl : config.BaseUrl,
                    config.ApiKey,
                    isOpenCodeGo: false,
                    cancellationToken)
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Model discovery failed for provider {Provider}", config.Provider);
            return new AiModelDiscoveryResult(false, [], ex.Message);
        }
    }

    public async Task<AiConnectionTestResult> TestConnectionAsync(
        AiSlotConfig config,
        CancellationToken cancellationToken = default)
    {
        var response = await CompleteWithConfigAsync(
            config with { MaxTokens = Math.Min(config.MaxTokens, 2048) },
            new AiCompletionRequest(
                SystemPrompt: "You are a connectivity probe. Reply briefly.",
                UserPrompt: "Reply with the single word OK.",
                SessionId: $"hireme-probe-{config.Slot.ToString().ToLowerInvariant()}"),
            cancellationToken);

        return response.Success
            ? new AiConnectionTestResult(true, "Connection successful.", response.LatencyMs, response.Content.Trim())
            : new AiConnectionTestResult(false, response.ErrorMessage ?? "Connection test failed.", response.LatencyMs);
    }

    public async Task<AiCompletionResponse> CompleteWithConfigAsync(
        AiSlotConfig config,
        AiCompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var toolCallsUsed = new List<string>();
        try
        {
            var content = config.Provider switch
            {
                AiProviderType.AntigravityAgy => await CompleteViaAgyAsync(config, request, cancellationToken),
                AiProviderType.OpenCodeGo when config.WireFormat == AiWireFormat.Anthropic =>
                    await CompleteViaAnthropicHttpAsync(
                        string.IsNullOrWhiteSpace(config.BaseUrl) ? DefaultOpenCodeGoBaseUrl : config.BaseUrl,
                        config,
                        request,
                        isOpenCodeGo: true,
                        toolCallsUsed,
                        cancellationToken),
                AiProviderType.OpenCodeGo => await CompleteViaOpenAiHttpAsync(
                    string.IsNullOrWhiteSpace(config.BaseUrl) ? DefaultOpenCodeGoBaseUrl : config.BaseUrl,
                    config,
                    request,
                    isOpenCodeGo: true,
                    toolCallsUsed,
                    cancellationToken),
                _ => await CompleteViaOpenAiHttpAsync(
                    string.IsNullOrWhiteSpace(config.BaseUrl) ? DefaultOpenAiBaseUrl : config.BaseUrl,
                    config,
                    request,
                    isOpenCodeGo: false,
                    toolCallsUsed,
                    cancellationToken)
            };

            sw.Stop();
            return new AiCompletionResponse(true, content, null, sw.ElapsedMilliseconds, toolCallsUsed);
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.LogWarning(ex, "AI completion failed for slot {Slot} ({Provider})", config.Slot, config.Provider);
            return new AiCompletionResponse(false, string.Empty, ex.Message, sw.ElapsedMilliseconds, toolCallsUsed);
        }
    }

    private async Task<AiModelDiscoveryResult> ListHttpModelsAsync(
        string baseUrl,
        string apiKey,
        bool isOpenCodeGo,
        CancellationToken cancellationToken)
    {
        var url = $"{baseUrl.TrimEnd('/')}/models";
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, url);
        ApplyClientHeaders(httpRequest, isOpenCodeGo, sessionId: null);
        if (!string.IsNullOrWhiteSpace(apiKey))
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var response = await client.SendAsync(httpRequest, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
            return new AiModelDiscoveryResult(false, [], $"HTTP {(int)response.StatusCode}: {Truncate(body, 240)}");

        var models = new List<AiModelOption>();
        using var doc = JsonDocument.Parse(body);

        if (doc.RootElement.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in dataElement.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(id))
                    continue;

                var name = item.TryGetProperty("name", out var nameProp) && !string.IsNullOrWhiteSpace(nameProp.GetString())
                    ? nameProp.GetString()!
                    : id;

                models.Add(new AiModelOption(id, name));
            }
        }
        else if (doc.RootElement.TryGetProperty("models", out var modelsElement) &&
                 modelsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in modelsElement.EnumerateArray())
            {
                var id = item.ValueKind == JsonValueKind.String
                    ? item.GetString()
                    : (item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null);

                if (!string.IsNullOrWhiteSpace(id))
                    models.Add(new AiModelOption(id, id));
            }
        }

        models = models
            .DistinctBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AiModelDiscoveryResult(true, models);
    }

    private async Task<string> CompleteViaOpenAiHttpAsync(
        string baseUrl,
        AiSlotConfig config,
        AiCompletionRequest request,
        bool isOpenCodeGo,
        List<string> toolCallsUsed,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(config.Model))
            throw new InvalidOperationException("No model ID is configured for this AI slot.");

        var url = $"{baseUrl.TrimEnd('/')}/chat/completions";
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = config.TimeoutSeconds > 0
            ? TimeSpan.FromSeconds(config.TimeoutSeconds)
            : Timeout.InfiniteTimeSpan;

        var enableTools = isOpenCodeGo && request.ToolExecutor is { Tools.Count: > 0 };
        var sessionId = string.IsNullOrWhiteSpace(request.SessionId)
            ? $"hireme-{Guid.NewGuid():N}"
            : request.SessionId.Trim();

        var systemPrompt = request.SystemPrompt;
        if (enableTools && !string.IsNullOrWhiteSpace(systemPrompt))
        {
            systemPrompt =
                $"{systemPrompt}\n\n[AGENTIC TOOLS ENABLED]\nYou have access to virtual tools to read/search attached documents, fetch job URLs, inspect the current Space's profile/applications/emails, and validate JSON/HTML. Use tools whenever helpful across multiple turns before producing your final response.";
        }

        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            messages.Add(new { role = "system", content = systemPrompt });

        if (request.Images is { Count: > 0 })
        {
            var contentParts = new List<object>
            {
                new { type = "text", text = request.UserPrompt }
            };
            foreach (var img in request.Images)
            {
                var mime = string.IsNullOrWhiteSpace(img.ContentType) ? "image/png" : img.ContentType;
                contentParts.Add(new
                {
                    type = "image_url",
                    image_url = new { url = $"data:{mime};base64,{Convert.ToBase64String(img.Data)}" }
                });
            }
            messages.Add(new { role = "user", content = contentParts });
        }
        else
        {
            messages.Add(new { role = "user", content = request.UserPrompt });
        }

        var openAiTools = enableTools
            ? request.ToolExecutor!.Tools.Select(t => new
            {
                type = "function",
                function = new
                {
                    name = t.Name,
                    description = t.Description,
                    parameters = t.ParametersSchema
                }
            }).ToList()
            : null;

        var maxTurns = enableTools ? Math.Clamp(request.MaxToolTurns, 1, 15) : 1;
        var toolsAllowedThisSession = enableTools;

        for (var turn = 0; turn <= maxTurns; turn++)
        {
            var isFinalWrapUp = toolsAllowedThisSession && turn == maxTurns;
            var sendToolsThisTurn = toolsAllowedThisSession && !isFinalWrapUp;

            var payload = new Dictionary<string, object>
            {
                ["model"] = config.Model,
                ["messages"] = messages,
                ["temperature"] = config.Temperature,
                ["max_tokens"] = config.MaxTokens
            };

            if (!string.IsNullOrWhiteSpace(config.Effort))
                payload["reasoning_effort"] = config.Effort.Trim();

            if (!string.IsNullOrWhiteSpace(request.JsonSchema) && !sendToolsThisTurn)
                payload["response_format"] = new { type = "json_object" };

            if (sendToolsThisTurn && openAiTools is not null)
            {
                payload["tools"] = openAiTools;
                payload["tool_choice"] = "auto";
            }

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };

            ApplyClientHeaders(httpRequest, isOpenCodeGo, sessionId);
            if (!string.IsNullOrWhiteSpace(config.ApiKey))
                httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);

            using var response = await client.SendAsync(httpRequest, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            // Graceful fallback if the configured model does not support tool calling on turn 0.
            if (!response.IsSuccessStatusCode &&
                turn == 0 &&
                sendToolsThisTurn &&
                (int)response.StatusCode == 400 &&
                (body.Contains("tool", StringComparison.OrdinalIgnoreCase) ||
                 body.Contains("function", StringComparison.OrdinalIgnoreCase)))
            {
                _logger.LogWarning(
                    "Model {Model} rejected tool definitions on OpenCode Go ({Body}); retrying single-turn without tools.",
                    config.Model,
                    Truncate(body, 200));
                toolsAllowedThisSession = false;
                maxTurns = 1;
                turn = -1;
                continue;
            }

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"HTTP {(int)response.StatusCode}: {Truncate(body, 300)}");

            using var doc = JsonDocument.Parse(body);
            var choices = doc.RootElement.GetProperty("choices");
            if (choices.GetArrayLength() == 0)
                throw new InvalidOperationException("Provider returned no choices.");

            var choice = choices[0];
            var finishReason = choice.TryGetProperty("finish_reason", out var finishProp) &&
                               finishProp.ValueKind == JsonValueKind.String
                ? finishProp.GetString()
                : null;

            var message = choice.GetProperty("message");

            // Handle multi-turn tool calls when enabled
            if (sendToolsThisTurn &&
                message.TryGetProperty("tool_calls", out var toolCallsProp) &&
                toolCallsProp.ValueKind == JsonValueKind.Array &&
                toolCallsProp.GetArrayLength() > 0)
            {
                var assistantTurn = new Dictionary<string, object?>
                {
                    ["role"] = "assistant",
                    ["content"] = message.TryGetProperty("content", out var assistantContent) &&
                                  assistantContent.ValueKind != JsonValueKind.Null
                        ? assistantContent.Clone()
                        : null,
                    ["tool_calls"] = toolCallsProp.Clone()
                };

                if (message.TryGetProperty("reasoning_content", out var rcKeep) &&
                    rcKeep.ValueKind == JsonValueKind.String)
                {
                    assistantTurn["reasoning_content"] = rcKeep.GetString();
                }

                messages.Add(assistantTurn);

                foreach (var toolCall in toolCallsProp.EnumerateArray())
                {
                    var callId = toolCall.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String
                        ? idProp.GetString() ?? $"call_{Guid.NewGuid():N}"
                        : $"call_{Guid.NewGuid():N}";

                    var fnName = string.Empty;
                    var rawArgs = "{}";
                    if (toolCall.TryGetProperty("function", out var fnProp) && fnProp.ValueKind == JsonValueKind.Object)
                    {
                        if (fnProp.TryGetProperty("name", out var nProp) && nProp.ValueKind == JsonValueKind.String)
                            fnName = nProp.GetString() ?? string.Empty;
                        if (fnProp.TryGetProperty("arguments", out var aProp))
                            rawArgs = aProp.ValueKind == JsonValueKind.String ? aProp.GetString() ?? "{}" : aProp.GetRawText();
                    }

                    _logger.LogInformation(
                        "[OpenCodeGo {Slot} Turn {Turn}/{MaxTurns}] Executing virtual tool '{ToolName}'",
                        config.Slot,
                        turn + 1,
                        maxTurns,
                        fnName);

                    toolCallsUsed.Add(fnName);
                    var toolOutput = await ExecuteVirtualToolSafelyAsync(
                        request.ToolExecutor!,
                        fnName,
                        rawArgs,
                        cancellationToken);

                    messages.Add(new
                    {
                        role = "tool",
                        tool_call_id = callId,
                        content = toolOutput
                    });
                }

                if (turn == maxTurns - 1)
                {
                    messages.Add(new
                    {
                        role = "user",
                        content = "You have reached the maximum tool-call turns. Now produce your final answer directly based on everything gathered."
                    });
                }

                continue;
            }

            string? messageContent = null;
            if (message.TryGetProperty("content", out var contentProp))
            {
                if (contentProp.ValueKind == JsonValueKind.String)
                {
                    messageContent = contentProp.GetString();
                }
                else if (contentProp.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (var part in contentProp.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var textProp) && textProp.ValueKind == JsonValueKind.String)
                            sb.Append(textProp.GetString());
                    }
                    messageContent = sb.ToString();
                }
            }

            if (!string.IsNullOrWhiteSpace(messageContent))
                return messageContent;

            // Reasoning models leave `content` empty when max_tokens is exhausted during chain-of-thought.
            var hasReasoning =
                (message.TryGetProperty("reasoning_content", out var rcProp) && rcProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(rcProp.GetString())) ||
                (message.TryGetProperty("reasoning", out var rProp) && rProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(rProp.GetString()));

            if (hasReasoning)
            {
                if (string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"The {config.Slot} model exhausted its max_tokens limit ({config.MaxTokens}) while reasoning before producing a final response. Increase Max Tokens or lower Reasoning Effort in App Configuration.");
                }

                throw new InvalidOperationException(
                    $"The {config.Slot} model returned only reasoning text and no final content. Try lowering Reasoning Effort or increasing Max Tokens in App Configuration.");
            }

            if (string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"The {config.Slot} model hit its max_tokens limit ({config.MaxTokens}) with an empty response.");
            }

            return string.Empty;
        }

        return string.Empty;
    }

    private async Task<string> CompleteViaAnthropicHttpAsync(
        string baseUrl,
        AiSlotConfig config,
        AiCompletionRequest request,
        bool isOpenCodeGo,
        List<string> toolCallsUsed,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(config.Model))
            throw new InvalidOperationException("No model ID is configured for this AI slot.");

        var url = $"{baseUrl.TrimEnd('/')}/messages";
        using var client = _httpClientFactory.CreateClient();
        client.Timeout = config.TimeoutSeconds > 0
            ? TimeSpan.FromSeconds(config.TimeoutSeconds)
            : Timeout.InfiniteTimeSpan;

        var enableTools = isOpenCodeGo && request.ToolExecutor is { Tools.Count: > 0 };
        var sessionId = string.IsNullOrWhiteSpace(request.SessionId)
            ? $"hireme-{Guid.NewGuid():N}"
            : request.SessionId.Trim();

        var effort = config.Effort.Trim().ToLowerInvariant();
        var thinkingBudget = effort switch
        {
            "minimal" or "low" => 1024,
            "medium" => 4096,
            "high" => 8192,
            "xhigh" or "max" => 16384,
            _ => 0
        };

        var effectiveMaxTokens = thinkingBudget > 0
            ? Math.Max(config.MaxTokens, thinkingBudget + 1024)
            : config.MaxTokens;

        object userContent;
        if (request.Images is { Count: > 0 })
        {
            var blocks = new List<object>();
            foreach (var img in request.Images)
            {
                var mime = string.IsNullOrWhiteSpace(img.ContentType) ? "image/png" : img.ContentType;
                blocks.Add(new
                {
                    type = "image",
                    source = new
                    {
                        type = "base64",
                        media_type = mime,
                        data = Convert.ToBase64String(img.Data)
                    }
                });
            }
            blocks.Add(new { type = "text", text = request.UserPrompt });
            userContent = blocks;
        }
        else
        {
            userContent = request.UserPrompt;
        }

        var systemPrompt = request.SystemPrompt;
        if (enableTools && !string.IsNullOrWhiteSpace(systemPrompt))
        {
            systemPrompt =
                $"{systemPrompt}\n\n[AGENTIC TOOLS ENABLED]\nYou have access to virtual tools to read/search attached documents, fetch job URLs, inspect the current Space's profile/applications/emails, and validate JSON/HTML. Use tools whenever helpful across multiple turns before producing your final response.";
        }

        var messages = new List<object>
        {
            new { role = "user", content = userContent }
        };

        var anthropicTools = enableTools
            ? request.ToolExecutor!.Tools.Select(t => new
            {
                name = t.Name,
                description = t.Description,
                input_schema = t.ParametersSchema
            }).ToList()
            : null;

        var maxTurns = enableTools ? Math.Clamp(request.MaxToolTurns, 1, 15) : 1;
        var toolsAllowedThisSession = enableTools;

        for (var turn = 0; turn <= maxTurns; turn++)
        {
            var isFinalWrapUp = toolsAllowedThisSession && turn == maxTurns;
            var sendToolsThisTurn = toolsAllowedThisSession && !isFinalWrapUp;

            var payload = new Dictionary<string, object>
            {
                ["model"] = config.Model,
                ["max_tokens"] = effectiveMaxTokens,
                ["messages"] = messages
            };

            if (thinkingBudget > 0)
            {
                payload["thinking"] = new { type = "enabled", budget_tokens = thinkingBudget };
            }
            else
            {
                payload["temperature"] = config.Temperature;
                if (effort == "none")
                    payload["thinking"] = new { type = "disabled" };
            }

            if (!string.IsNullOrWhiteSpace(systemPrompt))
                payload["system"] = systemPrompt;

            if (sendToolsThisTurn && anthropicTools is not null)
                payload["tools"] = anthropicTools;

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };

            ApplyClientHeaders(httpRequest, isOpenCodeGo, sessionId);
            httpRequest.Headers.Add("anthropic-version", "2023-06-01");
            if (!string.IsNullOrWhiteSpace(config.ApiKey))
            {
                httpRequest.Headers.Add("x-api-key", config.ApiKey);
                httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
            }

            using var response = await client.SendAsync(httpRequest, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode &&
                turn == 0 &&
                sendToolsThisTurn &&
                (int)response.StatusCode == 400 &&
                body.Contains("tool", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(
                    "Anthropic-wire model {Model} rejected tool definitions on OpenCode Go ({Body}); retrying single-turn without tools.",
                    config.Model,
                    Truncate(body, 200));
                toolsAllowedThisSession = false;
                maxTurns = 1;
                turn = -1;
                continue;
            }

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"HTTP {(int)response.StatusCode}: {Truncate(body, 300)}");

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("content", out var contentArr) || contentArr.ValueKind != JsonValueKind.Array)
                return body;

            var sb = new StringBuilder();
            var sawThinking = false;
            var toolUses = new List<(string Id, string Name, JsonElement Input)>();

            foreach (var block in contentArr.EnumerateArray())
            {
                var blockType = block.TryGetProperty("type", out var typeProp) ? typeProp.GetString() : "text";
                if (string.Equals(blockType, "thinking", StringComparison.OrdinalIgnoreCase))
                {
                    sawThinking = true;
                }
                else if (string.Equals(blockType, "text", StringComparison.OrdinalIgnoreCase) &&
                         block.TryGetProperty("text", out var textProp))
                {
                    sb.Append(textProp.GetString());
                }
                else if (string.Equals(blockType, "tool_use", StringComparison.OrdinalIgnoreCase))
                {
                    var id = block.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? $"toolu_{Guid.NewGuid():N}" : $"toolu_{Guid.NewGuid():N}";
                    var name = block.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? string.Empty : string.Empty;
                    var input = block.TryGetProperty("input", out var inputProp) ? inputProp.Clone() : JsonDocument.Parse("{}").RootElement.Clone();
                    toolUses.Add((id, name, input));
                }
            }

            if (sendToolsThisTurn && toolUses.Count > 0)
            {
                messages.Add(new { role = "assistant", content = contentArr.Clone() });

                var resultBlocks = new List<object>();
                foreach (var (id, name, input) in toolUses)
                {
                    _logger.LogInformation(
                        "[OpenCodeGo Anthropic {Slot} Turn {Turn}/{MaxTurns}] Executing virtual tool '{ToolName}'",
                        config.Slot,
                        turn + 1,
                        maxTurns,
                        name);

                    toolCallsUsed.Add(name);
                    var toolOutput = await ExecuteVirtualToolSafelyAsync(
                        request.ToolExecutor!,
                        name,
                        input,
                        cancellationToken);

                    resultBlocks.Add(new
                    {
                        type = "tool_result",
                        tool_use_id = id,
                        content = toolOutput
                    });
                }

                if (turn == maxTurns - 1)
                {
                    resultBlocks.Add(new
                    {
                        type = "text",
                        text = "You have reached the maximum tool-call turns. Now produce your final answer directly based on everything gathered."
                    });
                }

                messages.Add(new { role = "user", content = resultBlocks });
                continue;
            }

            if (sb.Length == 0 && sawThinking)
            {
                throw new InvalidOperationException(
                    $"The {config.Slot} model spent its token budget ({effectiveMaxTokens} max_tokens) on thinking without producing a final response. Increase Max Tokens or lower Reasoning Effort in App Configuration.");
            }

            return sb.ToString();
        }

        return string.Empty;
    }

    private async Task<string> ExecuteVirtualToolSafelyAsync(
        IAiToolExecutor executor,
        string toolName,
        string rawJsonArguments,
        CancellationToken cancellationToken)
    {
        try
        {
            using var argsDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawJsonArguments) ? "{}" : rawJsonArguments);
            return await ExecuteVirtualToolSafelyAsync(executor, toolName, argsDoc.RootElement, cancellationToken);
        }
        catch (JsonException ex)
        {
            return JsonSerializer.Serialize(new { error = $"Invalid JSON arguments for tool '{toolName}': {ex.Message}" });
        }
    }

    private async Task<string> ExecuteVirtualToolSafelyAsync(
        IAiToolExecutor executor,
        string toolName,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        const int maxToolOutputChars = 24_000;
        try
        {
            var output = await executor.ExecuteAsync(toolName, arguments, cancellationToken);
            if (output.Length > maxToolOutputChars)
                return output[..maxToolOutputChars] + "\n... [truncated]";
            return output;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Virtual tool '{ToolName}' threw an exception.", toolName);
            return JsonSerializer.Serialize(new { error = $"Tool '{toolName}' failed: {ex.Message}" });
        }
    }

    private static void ApplyClientHeaders(HttpRequestMessage httpRequest, bool isOpenCodeGo, string? sessionId)
    {
        httpRequest.Headers.TryAddWithoutValidation("User-Agent", ClientUserAgent);

        if (isOpenCodeGo)
        {
            var effectiveSessionId = string.IsNullOrWhiteSpace(sessionId)
                ? $"hireme-{Guid.NewGuid():N}"
                : sessionId.Trim();
            httpRequest.Headers.TryAddWithoutValidation("x-opencode-session", effectiveSessionId);
        }
    }

    private async Task<AiModelDiscoveryResult> ListAgyModelsAsync(
        AiSlotConfig config,
        CancellationToken cancellationToken)
    {
        var executable = ResolveAgyExecutable(config.ExecutablePath);

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        process.StartInfo.ArgumentList.Add("models");

        process.Start();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));

        var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

        await process.WaitForExitAsync(timeoutCts.Token);

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            return new AiModelDiscoveryResult(false, [], $"agy models exited with code {process.ExitCode}: {Truncate(err, 240)}");
        }

        var models = new List<AiModelOption>();
        var cleaned = AnsiEscapeRegex().Replace(stdout, string.Empty);

        foreach (var rawLine in cleaned.Split('\n'))
        {
            var lastSegment = rawLine.Split('\r').Last().Trim();
            if (string.IsNullOrWhiteSpace(lastSegment) ||
                lastSegment.StartsWith("Fetching", StringComparison.OrdinalIgnoreCase))
                continue;

            var columns = MultiWhitespaceRegex().Split(lastSegment, 2);
            if (columns.Length == 0 || string.IsNullOrWhiteSpace(columns[0]))
                continue;

            var id = columns[0].Trim();
            var displayName = columns.Length > 1 && !string.IsNullOrWhiteSpace(columns[1])
                ? columns[1].Trim()
                : id;

            models.Add(new AiModelOption(id, displayName));
        }

        return new AiModelDiscoveryResult(true, models);
    }

    private async Task<string> CompleteViaAgyAsync(
        AiSlotConfig config,
        AiCompletionRequest request,
        CancellationToken cancellationToken)
    {
        var executable = ResolveAgyExecutable(config.ExecutablePath);
        var tempDir = Path.Combine(Path.GetTempPath(), $"hireme-agy-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string? schemaFilePath = null;
            if (!string.IsNullOrWhiteSpace(request.JsonSchema))
            {
                schemaFilePath = Path.Combine(tempDir, "schema.json");
                await File.WriteAllTextAsync(schemaFilePath, request.JsonSchema, cancellationToken);
            }

            var savedImagePaths = new List<string>();
            if (request.Images is { Count: > 0 })
            {
                for (var idx = 0; idx < request.Images.Count; idx++)
                {
                    var img = request.Images[idx];
                    var ext = Path.GetExtension(img.FileName);
                    if (string.IsNullOrWhiteSpace(ext) || ext.Length > 6)
                    {
                        ext = img.ContentType.ToLowerInvariant() switch
                        {
                            "image/jpeg" => ".jpg",
                            "image/webp" => ".webp",
                            "image/gif" => ".gif",
                            _ => ".png"
                        };
                    }
                    var imgPath = Path.Combine(tempDir, $"attachment_{idx + 1}{ext}");
                    await File.WriteAllBytesAsync(imgPath, img.Data, cancellationToken);
                    savedImagePaths.Add(imgPath);
                }
            }

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = executable,
                    WorkingDirectory = tempDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.StartInfo.ArgumentList.Add("--output-format");
            process.StartInfo.ArgumentList.Add("json");
            process.StartInfo.ArgumentList.Add("--disable-slash-commands");
            process.StartInfo.ArgumentList.Add("--print-timeout");
            process.StartInfo.ArgumentList.Add($"{config.TimeoutSeconds}s");

            if (savedImagePaths.Count > 0)
            {
                process.StartInfo.ArgumentList.Add("--add-dir");
                process.StartInfo.ArgumentList.Add(tempDir);
                process.StartInfo.ArgumentList.Add("--mode");
                process.StartInfo.ArgumentList.Add("auto");
            }

            if (!string.IsNullOrWhiteSpace(config.Model))
            {
                process.StartInfo.ArgumentList.Add("--model");
                process.StartInfo.ArgumentList.Add(config.Model);
            }

            if (!string.IsNullOrWhiteSpace(config.Agent))
            {
                process.StartInfo.ArgumentList.Add("--agent");
                process.StartInfo.ArgumentList.Add(config.Agent);
            }

            if (schemaFilePath is not null)
            {
                process.StartInfo.ArgumentList.Add("--json-schema");
                process.StartInfo.ArgumentList.Add(schemaFilePath);
            }

            var userPromptWithImages = request.UserPrompt;
            if (savedImagePaths.Count > 0)
            {
                var imgList = string.Join("\n", savedImagePaths.Select(p => $"- {p}"));
                userPromptWithImages =
                    $"{request.UserPrompt}\n\n[ATTACHED IMAGE FILES]\nInspect every attached image file below using your file reading tool before answering:\n{imgList}";
            }

            var combinedPrompt = string.IsNullOrWhiteSpace(request.SystemPrompt)
                ? userPromptWithImages
                : $"[SYSTEM INSTRUCTIONS]\n{request.SystemPrompt}\n\n[USER REQUEST]\n{userPromptWithImages}";

            process.StartInfo.ArgumentList.Add("--print");
            process.StartInfo.ArgumentList.Add(combinedPrompt);

            process.Start();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (config.TimeoutSeconds > 0)
                timeoutCts.CancelAfter(TimeSpan.FromSeconds((double)config.TimeoutSeconds + 15));

            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            await process.WaitForExitAsync(timeoutCts.Token);

            var stdout = await stdoutTask;
            var stderr = await stderrTask;

            if (process.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                throw new InvalidOperationException($"agy exited with code {process.ExitCode}: {Truncate(err, 300)}");
            }

            return ExtractAgyText(stdout);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to clean up agy temp directory {TempDir}", tempDir);
            }
        }
    }

    private static string ExtractAgyText(string stdout)
    {
        var trimmed = stdout.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return string.Empty;

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("status", out var statusProp) &&
                    string.Equals(statusProp.GetString(), "ERROR", StringComparison.OrdinalIgnoreCase))
                {
                    var errMsg = doc.RootElement.TryGetProperty("error", out var errProp)
                        ? errProp.GetString()
                        : "agy returned status ERROR.";
                    throw new InvalidOperationException(errMsg ?? "agy returned status ERROR.");
                }

                foreach (var propName in new[] { "response", "result", "text", "content", "output" })
                {
                    if (doc.RootElement.TryGetProperty(propName, out var prop))
                    {
                        return prop.ValueKind == JsonValueKind.String
                            ? prop.GetString() ?? string.Empty
                            : prop.GetRawText();
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Fall back to raw text output when stdout is plain text.
        }

        return trimmed;
    }

    private static string ResolveAgyExecutable(string configuredPath)
    {
        var path = string.IsNullOrWhiteSpace(configuredPath) ? "agy" : configuredPath.Trim();
        if (path != "agy")
            return path;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localBinCandidate = Path.Combine(home, ".local", "bin", "agy");
        return File.Exists(localBinCandidate) ? localBinCandidate : "agy";
    }

    private static string Truncate(string input, int maxLength) =>
        input.Length <= maxLength ? input : input[..maxLength] + "...";

    private static (
        DefinedSettings Provider,
        DefinedSettings BaseUrl,
        DefinedSettings Model,
        DefinedSettings WireFormat,
        DefinedSettings ExecutablePath,
        DefinedSettings Effort,
        DefinedSettings Agent,
        DefinedSettings TimeoutSeconds,
        DefinedSettings Temperature,
        DefinedSettings MaxTokens) GetSlotSettingKeys(AiSlot slot) =>
        slot == AiSlot.Heavy
            ? (
                DefinedSettings.HeavyAiProvider,
                DefinedSettings.HeavyAiBaseUrl,
                DefinedSettings.HeavyAiModel,
                DefinedSettings.HeavyAiWireFormat,
                DefinedSettings.HeavyAiExecutablePath,
                DefinedSettings.HeavyAiEffort,
                DefinedSettings.HeavyAiAgent,
                DefinedSettings.HeavyAiTimeoutSeconds,
                DefinedSettings.HeavyAiTemperature,
                DefinedSettings.HeavyAiMaxTokens
            )
            : (
                DefinedSettings.WorkhorseAiProvider,
                DefinedSettings.WorkhorseAiBaseUrl,
                DefinedSettings.WorkhorseAiModel,
                DefinedSettings.WorkhorseAiWireFormat,
                DefinedSettings.WorkhorseAiExecutablePath,
                DefinedSettings.WorkhorseAiEffort,
                DefinedSettings.WorkhorseAiAgent,
                DefinedSettings.WorkhorseAiTimeoutSeconds,
                DefinedSettings.WorkhorseAiTemperature,
                DefinedSettings.WorkhorseAiMaxTokens
            );

    [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.Compiled)]
    private static partial Regex AnsiEscapeRegex();

    [GeneratedRegex(@"(?:\t+|\s{2,})", RegexOptions.Compiled)]
    private static partial Regex MultiWhitespaceRegex();
}
