using System.Collections.Concurrent;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using DIAutowire.Attributes.Method;
using DIAutowire.Helpers;
using HireMe.Data.Entities;
using HireMe.Data.Repositories;

namespace HireMe.Services.Configurator;

[Component]
[Autowire(ServiceLifetime.Singleton)]
public partial class ConfiguratorStorageComponent
{
    private readonly ILogger<ConfiguratorStorageComponent> _logger;
    private readonly ServiceResolver<IRepository<Setting>> _settingRepositoryResolver;
    private readonly IConfiguration _configuration;

    public ConfiguratorStorageComponent(ServiceResolver<IRepository<Setting>> settingRepositoryResolver,
        ILogger<ConfiguratorStorageComponent> logger, IConfiguration configuration)
    {
        _settingRepositoryResolver = settingRepositoryResolver;
        _logger = logger;
        _configuration = configuration;
    }

    public ConcurrentDictionary<string, string> SettingsCache { get; } = new();

    [Autorun]
    public async Task InitializeSettingsCache()
    {
        using var settingRepositoryScope = _settingRepositoryResolver.ResolveScoped();
        var settingRepository = settingRepositoryScope.Component;

        // Bootstrap-only defaults for security-sensitive settings: these are seeded into the database
        // only when the corresponding row does not exist yet. Existing rows always win, so once the
        // database has a value (e.g. changed in the App Configuration UI) config changes have no effect.
        var bootstrapEnableTurnstile = _configuration.GetValue<bool?>("Bootstrap:EnableTurnstile") ?? true;
        var bootstrapEnableInviteOnly = _configuration.GetValue<bool?>("Bootstrap:EnableInviteOnly") ?? true;
        var bootstrapInviteOnlyCode = _configuration["Bootstrap:InviteOnlyCode"];
        bootstrapInviteOnlyCode = string.IsNullOrWhiteSpace(bootstrapInviteOnlyCode)
            ? Guid.NewGuid().ToString()
            : bootstrapInviteOnlyCode.Trim();

        var defaultValues = new Dictionary<DefinedSettings, string>
        {
            { DefinedSettings.EnableUserRegistration, "true" },
            { DefinedSettings.EnableUserLogin, "true" },
            { DefinedSettings.EnableTurnstile, bootstrapEnableTurnstile ? "true" : "false" },
            { DefinedSettings.EnablePasswordReset, "true" },
            { DefinedSettings.EnableDirectAiProfileChat, "true" },
            { DefinedSettings.EnableInviteOnly, bootstrapEnableInviteOnly ? "true" : "false" },
            { DefinedSettings.InviteOnlyCode, bootstrapInviteOnlyCode },
            { DefinedSettings.MaxProfileImportFileSizeMb, "25" },

            // Heavy AI defaults
            { DefinedSettings.HeavyAiProvider, "OpenAiCompatible" },
            { DefinedSettings.HeavyAiBaseUrl, "https://api.openai.com/v1" },
            { DefinedSettings.HeavyAiModel, string.Empty },
            { DefinedSettings.HeavyAiWireFormat, "OpenAi" },
            { DefinedSettings.HeavyAiExecutablePath, "agy" },
            { DefinedSettings.HeavyAiEffort, "high" },
            { DefinedSettings.HeavyAiAgent, string.Empty },
            { DefinedSettings.HeavyAiTimeoutSeconds, "180" },
            { DefinedSettings.HeavyAiTemperature, "0.4" },
            { DefinedSettings.HeavyAiMaxTokens, "16384" },

            // Workhorse AI defaults
            { DefinedSettings.WorkhorseAiProvider, "OpenCodeGo" },
            { DefinedSettings.WorkhorseAiBaseUrl, "https://opencode.ai/inference/go/v1" },
            { DefinedSettings.WorkhorseAiModel, string.Empty },
            { DefinedSettings.WorkhorseAiWireFormat, "OpenAi" },
            { DefinedSettings.WorkhorseAiExecutablePath, "agy" },
            { DefinedSettings.WorkhorseAiEffort, "medium" },
            { DefinedSettings.WorkhorseAiAgent, string.Empty },
            { DefinedSettings.WorkhorseAiTimeoutSeconds, "120" },
            { DefinedSettings.WorkhorseAiTemperature, "0.5" },
            { DefinedSettings.WorkhorseAiMaxTokens, "32768" },
        };

        var existingSettings = await settingRepository.All();
        var settingsToAdd = new List<Setting>();

        foreach (var (key, value) in defaultValues)
        {
            SettingsCache[key.ToString()] = value;

            var existingSetting = existingSettings.FirstOrDefault(s => s.Key == key.ToString());

            if (existingSetting is not null)
            {
                SettingsCache[key.ToString()] = existingSetting.Value;
                continue;
            }

            var newSetting = new Setting
            {
                Key = key.ToString(),
                Value = value
            };

            settingsToAdd.Add(newSetting);
            SettingsCache[key.ToString()] = newSetting.Value;
        }

        if (settingsToAdd.Any())
            await settingRepository.AddRange(settingsToAdd);

        _logger.LogInformation("Settings cache initialization complete ({Count} settings loaded).", SettingsCache.Count);
    }
}
