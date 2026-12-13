using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Data.Entities;
using HireMe.Data.Repositories;
using HireMe.Extensions;
using HireMe.Services.Crypto;

namespace HireMe.Services.Configurator;

/// <summary>
/// Provides runtime access to persisted application settings, with an in-memory cache,
/// repository-backed persistence, and AES-GCM encrypted secret helpers.
/// </summary>
[Service]
[Autowire]
public partial class ConfiguratorService
{
    private readonly IRepository<Setting> _settingRepository;
    private readonly ILogger<ConfiguratorService> _logger;
    private readonly IConfiguratorStorageComponent _configuratorStorageComponent;
    private readonly ICryptoService _cryptoService;

    public ConfiguratorService(
        IRepository<Setting> settingRepository,
        ILogger<ConfiguratorService> logger,
        IConfiguratorStorageComponent configuratorStorageComponent,
        ICryptoService cryptoService)
    {
        _settingRepository = settingRepository;
        _logger = logger;
        _configuratorStorageComponent = configuratorStorageComponent;
        _cryptoService = cryptoService;
    }

    public Task<string?> Get(DefinedSettings setting)
    {
        _configuratorStorageComponent.SettingsCache.TryGetValue(setting.ToString(), out var value);
        return Task.FromResult(value);
    }

    public async Task<string> GetOrDefault(DefinedSettings setting, string fallback = "")
    {
        var value = await Get(setting);
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    public async Task<int> GetInt(DefinedSettings setting, int fallback)
    {
        var value = await Get(setting);
        return int.TryParse(value, out var parsed) ? parsed : fallback;
    }

    public async Task<double> GetDouble(DefinedSettings setting, double fallback)
    {
        var value = await Get(setting);
        return double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    public async Task<bool> IsTruthy(DefinedSettings setting)
    {
        var value = await Get(setting);
        return value.IsTruthy();
    }

    public async Task<bool> HasNonEmptyValue(DefinedSettings setting)
    {
        var value = await Get(setting);
        return !string.IsNullOrWhiteSpace(value);
    }

    public async Task<string> GetSecret(DefinedSettings setting)
    {
        var stored = await Get(setting);
        if (string.IsNullOrWhiteSpace(stored))
            return string.Empty;

        try
        {
            return _cryptoService.DecryptSecret(stored);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to decrypt secret setting '{Setting}'.", setting);
            return string.Empty;
        }
    }

    public async Task SetSecret(DefinedSettings setting, string plaintext)
    {
        var encrypted = string.IsNullOrWhiteSpace(plaintext)
            ? string.Empty
            : _cryptoService.EncryptSecret(plaintext.Trim());

        await Set(setting, encrypted, isSecret: true);
    }

    public Task Set(DefinedSettings setting, string value) => Set(setting, value, isSecret: false);

    private async Task Set(DefinedSettings setting, string value, bool isSecret)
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

        if (isSecret)
            _logger.LogInformation("Updated secret setting '{Setting}' (configured={Configured})", setting,
                !string.IsNullOrEmpty(value));
        else
            _logger.LogInformation("Set setting '{Setting}' to value '{Value}'", setting, value);
    }
}
