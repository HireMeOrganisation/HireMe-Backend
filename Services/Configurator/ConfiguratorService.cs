using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Data.Entities;
using HireMe.Data.Repositories;
using HireMe.Extensions;

namespace HireMe.Services.Configurator;

/// <summary>
/// Provides runtime access to persisted application settings, with an in-memory cache
/// for quick reads and repository-backed persistence for updates.
/// </summary>
[Service]
[Autowire]
public partial class ConfiguratorService
{
    private readonly IRepository<Setting> _settingRepository;
    private readonly ILogger<ConfiguratorService> _logger;
    private readonly IConfiguratorStorageComponent _configuratorStorageComponent;

    public ConfiguratorService(IRepository<Setting> settingRepository, ILogger<ConfiguratorService> logger,
        IConfiguratorStorageComponent configuratorStorageComponent)
    {
        _settingRepository = settingRepository;
        _logger = logger;
        _configuratorStorageComponent = configuratorStorageComponent;
    }

    /// <summary>
    /// Gets the cached value for a defined setting.
    /// </summary>
    /// <param name="setting">The setting identifier to retrieve.</param>
    /// <returns>
    /// The cached setting value, or <see langword="null"/> when the key is not present in cache.
    /// </returns>
    public Task<string?> Get(DefinedSettings setting)
    {
        _configuratorStorageComponent.SettingsCache.TryGetValue(setting.ToString(), out var value);
        return Task.FromResult(value);
    }

    /// <summary>
    /// Determines whether a setting should be interpreted as truthy.
    /// </summary>
    /// <param name="setting">The setting identifier to evaluate.</param>
    /// <returns>
    /// <see langword="true"/> when the value is <c>"true"</c> (case-insensitive) or <c>"1"</c>;
    /// otherwise, <see langword="false"/>.
    /// </returns>
    public async Task<bool> IsTruthy(DefinedSettings setting)
    {
        var value = await Get(setting);

        _logger.LogInformation("IsTruthy check for setting '{Setting}': value='{Value}', result={Result}", setting, value, value.IsTruthy());

        return value.IsTruthy();
    }

    /// <summary>
    /// Sets a setting value by updating an existing persisted record or creating a new one,
    /// then refreshing the in-memory cache.
    /// </summary>
    /// <param name="setting">The setting identifier to store.</param>
    /// <param name="value">The value to persist and cache.</param>
    public async Task Set(DefinedSettings setting, string value)
    {
        var existingSetting = await _settingRepository.Get(s => s.Key == setting.ToString());

        if (existingSetting is not null)
        {
            existingSetting.Value = value;
            await _settingRepository.Update(existingSetting);
        }
        else
        {
            var newSetting = new Setting
            {
                Key = setting.ToString(),
                Value = value
            };
            await _settingRepository.Add(newSetting);
        }

        _configuratorStorageComponent.SettingsCache[setting.ToString()] = value;

        _logger.LogInformation("Set setting '{Setting}' to value '{Value}'", setting, value);
    }
}