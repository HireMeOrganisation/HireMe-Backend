namespace HireMe.Services.Configurator;

public enum DefinedSettings
{
    EnableUserRegistration,
    EnableUserLogin,
    EnableTurnstile,
    EnablePasswordReset,

    // Heavy AI Model slot (Architect / Strategist)
    HeavyAiProvider,
    HeavyAiBaseUrl,
    HeavyAiApiKey,
    HeavyAiModel,
    HeavyAiWireFormat,
    HeavyAiExecutablePath,
    HeavyAiEffort,
    HeavyAiAgent,
    HeavyAiTimeoutSeconds,
    HeavyAiTemperature,
    HeavyAiMaxTokens,

    // Workhorse AI Model slot (Builder / Generator)
    WorkhorseAiProvider,
    WorkhorseAiBaseUrl,
    WorkhorseAiApiKey,
    WorkhorseAiModel,
    WorkhorseAiWireFormat,
    WorkhorseAiExecutablePath,
    WorkhorseAiEffort,
    WorkhorseAiAgent,
    WorkhorseAiTimeoutSeconds,
    WorkhorseAiTemperature,
    WorkhorseAiMaxTokens,
}
