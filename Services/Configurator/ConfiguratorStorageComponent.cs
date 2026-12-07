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

    public ConfiguratorStorageComponent(ServiceResolver<IRepository<Setting>> settingRepositoryResolver, ILogger<ConfiguratorStorageComponent> logger)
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
            { DefinedSettings.EnablePasswordReset, "true" }
        };

        var existingSettings = await settingRepository.All();
        var settingsToAdd = new List<Setting>();

        foreach (var (key, value) in defaultValues)
        {
            _logger.LogInformation("Initializing setting '{SettingKey}' with default value '{DefaultValue}'", key, value);

            // Populate the cache with default values initially.
            SettingsCache[key.ToString()] = value;

            // If a setting exists in storage, prefer its persisted value.
            var existingSetting = existingSettings.FirstOrDefault(s => s.Key == key.ToString());

            if (existingSetting is not null)
            {
                _logger.LogInformation("Found existing setting '{SettingKey}' with value '{ExistingValue}'", key, existingSetting.Value);
                SettingsCache[key.ToString()] = existingSetting.Value;
                continue;
            }

            var newSetting = new Setting
            {
                Key = key.ToString(),
                Value = value
            };

            settingsToAdd.Add(newSetting);
            _logger.LogInformation("Added new setting '{SettingKey}' with value '{NewValue}'", key, newSetting.Value);
            SettingsCache[key.ToString()] = newSetting.Value;
        }

        if (settingsToAdd.Any())
            await settingRepository.AddRange(settingsToAdd);

        _logger.LogInformation("Settings cache initialization complete.");
    }
}