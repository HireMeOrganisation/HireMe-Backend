namespace HireMe.Services.Configurator;

public enum DefinedSettings
{
    EnableUserRegistration,
    EnableUserLogin,
    EnableTurnstile,
    EnablePasswordReset,
    EnableDirectAiProfileChat,
    MaxProfileImportFileSizeMb,

    // Heavy AI Model slot (Architect / Strategist)
    HeavyAiProvider,
    HeavyAiBaseUrl,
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
    WorkhorseAiModel,
    WorkhorseAiWireFormat,
    WorkhorseAiExecutablePath,
    WorkhorseAiEffort,
    WorkhorseAiAgent,
    WorkhorseAiTimeoutSeconds,
    WorkhorseAiTemperature,
    WorkhorseAiMaxTokens,
}
