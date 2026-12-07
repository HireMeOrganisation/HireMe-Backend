using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;

namespace HireMe.Services.Crypto;

/// <summary>
/// Provides a high-level API for signing and verifying data using the application's
/// configured asymmetric key pair.
/// </summary>
[Service]
[Autowire]
public partial class CryptoService
{
    private readonly ICryptoCoreService _cryptoCoreService;
    private readonly ICryptoStorageComponent _cryptoStorageComponent;

    public CryptoService(ICryptoCoreService cryptoCoreService, ICryptoStorageComponent cryptoStorageComponent)
    {
        _cryptoCoreService = cryptoCoreService;
        _cryptoStorageComponent = cryptoStorageComponent;
    }

    /// <summary>
    /// Signs the provided data using the configured private key.
    /// </summary>
    /// <param name="data">The plaintext data to sign.</param>
    /// <returns> True if the signing operation was successful; otherwise, false.</returns>
    public async ValueTask<string> Sign(string data)
    {
        return await _cryptoCoreService.SignDataAsync(data, _cryptoStorageComponent.KeyPair.Private);
    }

    /// <summary>
    /// Verifies that a signature was produced from the provided data using the configured key pair.
    /// </summary>
    /// <param name="data">The original plaintext data.</param>
    /// <param name="signature">The Base64-encoded signature to validate.</param>
    /// <returns> True if the signature is valid for the given data; otherwise, false.</returns>
    public async ValueTask<bool> Verify(string data, string signature)
    {
        return await _cryptoCoreService.VerifySignatureAsync(data, signature, _cryptoStorageComponent.KeyPair.Public);
    }
}