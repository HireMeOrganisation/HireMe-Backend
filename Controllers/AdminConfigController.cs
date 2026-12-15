using System.Globalization;
using HireMe.Attributes;
using HireMe.Services.Ai;
using HireMe.Services.Configurator;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Controllers;

[ApiController]
[OpRequired]
[Route("[controller]/[action]")]
public class AdminConfigController : ControllerBase
{
    private readonly IConfiguratorService _configuratorService;
    private readonly IAiProviderService _aiProviderService;

    public AdminConfigController(
        IConfiguratorService configuratorService,
        IAiProviderService aiProviderService)
    {
        _configuratorService = configuratorService;
        _aiProviderService = aiProviderService;
    }

    public record AuthConfigDto(
        bool EnableUserRegistration,
        bool EnableUserLogin,
        bool EnableTurnstile,
        bool EnablePasswordReset,
        bool EnableDirectAiProfileChat,
        bool EnableInviteOnly,
        string InviteOnlyCode,
        int MaxProfileImportFileSizeMb);

    public record AiSlotConfigDto(
        AiSlot Slot,
        AiProviderType Provider,
        string BaseUrl,
        bool HasApiKey,
        string Model,
        AiWireFormat WireFormat,
        string ExecutablePath,
        string Effort,
        string Agent,
        int TimeoutSeconds,
        double Temperature,
        int MaxTokens);

    public record AppConfigurationDto(
        AuthConfigDto Auth,
        AiSlotConfigDto HeavyAi,
        AiSlotConfigDto WorkhorseAi);

    [HttpGet]
    [ProducesResponseType(typeof(AppConfigurationDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get()
    {
        var heavy = await _aiProviderService.GetSlotConfigAsync(AiSlot.Heavy);
        var workhorse = await _aiProviderService.GetSlotConfigAsync(AiSlot.Workhorse);

        var dto = new AppConfigurationDto(
            Auth: new AuthConfigDto(
                EnableUserRegistration: await _configuratorService.IsTruthy(DefinedSettings.EnableUserRegistration),
                EnableUserLogin: await _configuratorService.IsTruthy(DefinedSettings.EnableUserLogin),
                EnableTurnstile: await _configuratorService.IsTruthy(DefinedSettings.EnableTurnstile),
                EnablePasswordReset: await _configuratorService.IsTruthy(DefinedSettings.EnablePasswordReset),
                EnableDirectAiProfileChat: await _configuratorService.IsTruthy(DefinedSettings.EnableDirectAiProfileChat),
                EnableInviteOnly: await _configuratorService.IsTruthy(DefinedSettings.EnableInviteOnly),
                InviteOnlyCode: await _configuratorService.GetOrDefault(DefinedSettings.InviteOnlyCode),
                MaxProfileImportFileSizeMb: Math.Max(
                    await _configuratorService.GetInt(DefinedSettings.MaxProfileImportFileSizeMb, 25), 0)),
            HeavyAi: ToDto(heavy),
            WorkhorseAi: ToDto(workhorse));

        return Ok(dto);
    }

    [HttpPost]
    [ProducesResponseType(typeof(AuthConfigDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAuth([FromBody] AuthConfigDto request)
    {
        var normalizedMb = Math.Max(request.MaxProfileImportFileSizeMb, 0);
        await _configuratorService.Set(DefinedSettings.EnableUserRegistration, request.EnableUserRegistration ? "true" : "false");
        await _configuratorService.Set(DefinedSettings.EnableUserLogin, request.EnableUserLogin ? "true" : "false");
        await _configuratorService.Set(DefinedSettings.EnableTurnstile, request.EnableTurnstile ? "true" : "false");
        await _configuratorService.Set(DefinedSettings.EnablePasswordReset, request.EnablePasswordReset ? "true" : "false");
        await _configuratorService.Set(DefinedSettings.EnableDirectAiProfileChat, request.EnableDirectAiProfileChat ? "true" : "false");
        await _configuratorService.Set(DefinedSettings.EnableInviteOnly, request.EnableInviteOnly ? "true" : "false");
        await _configuratorService.Set(DefinedSettings.InviteOnlyCode, request.InviteOnlyCode);
        await _configuratorService.Set(DefinedSettings.MaxProfileImportFileSizeMb, normalizedMb.ToString(CultureInfo.InvariantCulture));

        return Ok(request with { MaxProfileImportFileSizeMb = normalizedMb });
    }

    public record UpdateAiSlotRequest(
        AiSlot Slot,
        AiProviderType Provider,
        string BaseUrl,
        string Model,
        AiWireFormat WireFormat,
        string ExecutablePath,
        string Effort,
        string Agent,
        int TimeoutSeconds,
        double Temperature,
        int MaxTokens);

    [HttpPost]
    [ProducesResponseType(typeof(AiSlotConfigDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAiSlot([FromBody] UpdateAiSlotRequest request)
    {
        await _aiProviderService.SaveSlotConfigAsync(
            slot: request.Slot,
            provider: request.Provider,
            baseUrl: request.BaseUrl,
            model: request.Model,
            wireFormat: request.WireFormat,
            executablePath: request.ExecutablePath,
            effort: request.Effort,
            agent: request.Agent,
            timeoutSeconds: request.TimeoutSeconds,
            temperature: request.Temperature,
            maxTokens: request.MaxTokens);

        var updated = await _aiProviderService.GetSlotConfigAsync(request.Slot);
        return Ok(ToDto(updated));
    }

    public record AiSlotProbeRequest(
        AiSlot Slot,
        AiProviderType Provider,
        string BaseUrl,
        string Model,
        AiWireFormat WireFormat,
        string ExecutablePath,
        string Effort,
        string Agent,
        int TimeoutSeconds,
        double Temperature,
        int MaxTokens);

    [HttpPost]
    [ProducesResponseType(typeof(AiModelDiscoveryResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> FetchAiModels([FromBody] AiSlotProbeRequest request, CancellationToken cancellationToken)
    {
        var effectiveConfig = BuildEffectiveProbeConfig(request);
        var result = await _aiProviderService.ListModelsAsync(effectiveConfig, cancellationToken);
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(AiConnectionTestResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> TestAiSlot([FromBody] AiSlotProbeRequest request, CancellationToken cancellationToken)
    {
        var effectiveConfig = BuildEffectiveProbeConfig(request);
        var result = await _aiProviderService.TestConnectionAsync(effectiveConfig, cancellationToken);
        return Ok(result);
    }

    private AiSlotConfig BuildEffectiveProbeConfig(AiSlotProbeRequest request)
    {
        var effectiveApiKey = _aiProviderService.ResolveApiKey(request.Slot);

        return new AiSlotConfig(
            Slot: request.Slot,
            Provider: request.Provider,
            BaseUrl: request.BaseUrl.Trim(),
            ApiKey: effectiveApiKey,
            HasApiKey: !string.IsNullOrWhiteSpace(effectiveApiKey),
            Model: request.Model.Trim(),
            WireFormat: request.WireFormat,
            ExecutablePath: string.IsNullOrWhiteSpace(request.ExecutablePath) ? "agy" : request.ExecutablePath.Trim(),
            Effort: request.Effort.Trim(),
            Agent: request.Agent.Trim(),
            TimeoutSeconds: Math.Max(request.TimeoutSeconds, 0),
            Temperature: Math.Clamp(request.Temperature, 0.0, 2.0),
            MaxTokens: Math.Clamp(request.MaxTokens, 64, 65536));
    }

    private static AiSlotConfigDto ToDto(AiSlotConfig config) => new(
        Slot: config.Slot,
        Provider: config.Provider,
        BaseUrl: config.BaseUrl,
        HasApiKey: config.HasApiKey,
        Model: config.Model,
        WireFormat: config.WireFormat,
        ExecutablePath: config.ExecutablePath,
        Effort: config.Effort,
        Agent: config.Agent,
        TimeoutSeconds: config.TimeoutSeconds,
        Temperature: config.Temperature,
        MaxTokens: config.MaxTokens);
}
