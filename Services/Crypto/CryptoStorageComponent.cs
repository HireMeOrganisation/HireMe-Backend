// ReSharper disable RedundantNameQualifier

using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using DIAutowire.Attributes.Method;
using DIAutowire.Helpers;
using Org.BouncyCastle.Crypto;

namespace HireMe.Services.Crypto;

/// <summary>
/// A component responsible for managing the storage and retrieval of cryptographic keys.
/// </summary>
[Component]
[Autowire(ServiceLifetime.Singleton)]
public partial class CryptoStorageComponent
{
    private readonly ServiceResolver<ICryptoCoreService> _cryptoCoreServiceResolver;
    private readonly IConfiguration _configuration;
    private readonly ILogger<CryptoStorageComponent> _logger;

    /// <summary>
    /// Gets or sets the asymmetric cipher key pair.
    /// </summary>
    public AsymmetricCipherKeyPair KeyPair
    {
        get => field ??
               throw new InvalidOperationException(
                   "KeyPair has not been initialized. Run the Initialize method first.");
        set;
    }

    public CryptoStorageComponent(ServiceResolver<ICryptoCoreService> cryptoCoreServiceResolver,
        IConfiguration configuration, ILogger<CryptoStorageComponent> logger)
    {
        _cryptoCoreServiceResolver = cryptoCoreServiceResolver;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Initializes the in-memory asymmetric key pair used by the crypto layer.
    /// </summary>
    /// <remarks>
    /// Startup flow:
    /// <list type="number">
    /// <item><description>Reads configured private/public key file paths.</description></item>
    /// <item><description>Attempts to load an existing key pair from disk.</description></item>
    /// <item><description>If keys are missing or unreadable, generates and saves a new key pair.</description></item>
    /// <item><description>Fails fast (process exit) if key generation/loading repeatedly fails.</description></item>
    /// </list>
    /// This method is marked with <see cref="AutorunAttribute"/>, so it executes automatically during application startup.
    /// </remarks>
    [Autorun]
    public async Task Initialize()
    {
        AsymmetricCipherKeyPair? output = null;

        // Becomes true after the first generation attempt (success or failure).
        // If initialization still cannot recover after that, the app exits as a critical failure.
        var criticalErrorFlag = false;

        var privateKeyPath = _configuration["PrivateKeyPath"];
        var publicKeyPath = _configuration["PublicKeyPath"];

        using var cryptoCoreScope = _cryptoCoreServiceResolver.ResolveScoped();
        var cryptoCore = cryptoCoreScope.Component;

        // Keep trying until a valid key pair is available.
        while (output is null)
        {
            if (!KeysExist())
            {
                _logger.LogInformation("Key pair files not found. Generating a new key pair.");
                await GenerateAndSaveKeyPairAsync();
                continue;
            }

            try
            {
                output = await cryptoCore.LoadKeyPairFromFiles(privateKeyPath, publicKeyPath);
                _logger.LogInformation("Loaded existing key pair from files.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load key pair from files. Generating a new key pair.");
                await GenerateAndSaveKeyPairAsync();
            }
        }

        KeyPair = output;
        return;

        // Checks whether both configured key files exist.
        bool KeysExist() => File.Exists(privateKeyPath) && File.Exists(publicKeyPath);

        // Generates a new key pair and persists it to disk.
        async Task GenerateAndSaveKeyPairAsync()
        {
            if (criticalErrorFlag)
            {
                _logger.LogCritical(
                    "Critical error occurred while initializing CryptoStorageComponent: Unable to generate or load key pair. Exiting application.");
                Environment.Exit(1);
            }

            try
            {
                var newKeyPair = await cryptoCore.GenerateKeyPair();
                await cryptoCore.SaveKeyPairToFiles(newKeyPair, privateKeyPath, publicKeyPath);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to generate or save key pair.");
                criticalErrorFlag = true;
                return;
            }

            criticalErrorFlag = true; // Mark that at least one generation attempt has already occurred.
            _logger.LogInformation("Generated and saved new key pair to files.");
        }
    }
}