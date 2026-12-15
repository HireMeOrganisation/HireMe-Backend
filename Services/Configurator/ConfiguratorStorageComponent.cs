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

    public ConfiguratorStorageComponent(ServiceResolver<IRepository<Setting>> settingRepositoryResolver,
        ILogger<ConfiguratorStorageComponent> logger)
    {
        _settingRepositoryResolver = settingRepositoryResolver;
        _logger = logger;
    }

    public ConcurrentDictionary<string, string> SettingsCache { get; } = new();

    [Autorun]
    public async Task InitializeSettingsCache()
    {
        using var settingRepositoryScope = _settingRepositoryResolver.ResolveScoped();
        var settingRepository = settingRepositoryScope.Component;

        var defaultValues = new Dictionary<DefinedSettings, string>
        {
            { DefinedSettings.EnableUserRegistration, "true" },
            { DefinedSettings.EnableUserLogin, "true" },
            { DefinedSettings.EnableTurnstile, "true" },
            { DefinedSettings.EnablePasswordReset, "true" },
            { DefinedSettings.EnableDirectAiProfileChat, "true" },
            { DefinedSettings.EnableInviteOnly, "true" },
            { DefinedSettings.InviteOnlyCode, Guid.NewGuid().ToString() },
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
