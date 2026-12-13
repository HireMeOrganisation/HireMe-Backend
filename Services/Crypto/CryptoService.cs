using System.Security.Cryptography;
using System.Text;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using Org.BouncyCastle.Crypto.Parameters;

namespace HireMe.Services.Crypto;

/// <summary>
/// Provides a high-level API for signing, verifying, and encrypting secrets using the application's
/// configured asymmetric key pair.
/// </summary>
[Service]
[Autowire]
public partial class CryptoService
{
    private const string EncryptedPrefix = "enc:v1:";
    private static readonly byte[] SecretKeyInfo = "hireme-settings-encryption-v1"u8.ToArray();
    private const int NonceSize = 12;
    private const int TagSize = 16;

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
    /// <returns>Base64-encoded signature string.</returns>
    public async ValueTask<string> Sign(string data)
    {
        return await _cryptoCoreService.SignDataAsync(data, _cryptoStorageComponent.KeyPair.Private);
    }

    /// <summary>
    /// Verifies that a signature was produced from the provided data using the configured key pair.
    /// </summary>
    /// <param name="data">The original plaintext data that was signed.</param>
    /// <param name="signature">The Base64-encoded signature to validate.</param>
    /// <returns>True if the signature is valid for the given data; otherwise, false.</returns>
    public async ValueTask<bool> Verify(string data, string signature)
    {
        return await _cryptoCoreService.VerifySignatureAsync(data, signature, _cryptoStorageComponent.KeyPair.Public);
    }

    /// <summary>
    /// Encrypts a sensitive string (such as an API key or IMAP password) with AES-256-GCM
    /// using a symmetric key derived from the server's persistent Ed25519 private key.
    /// </summary>
    public string EncryptSecret(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
            return string.Empty;

        if (plaintext.StartsWith(EncryptedPrefix, StringComparison.Ordinal))
            return plaintext;

        var key = DeriveSecretEncryptionKey();
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSize];

        using var aesGcm = new AesGcm(key, TagSize);
        aesGcm.Encrypt(nonce, plaintextBytes, ciphertext, tag);

        var combined = new byte[NonceSize + TagSize + ciphertext.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, combined, NonceSize, TagSize);
        Buffer.BlockCopy(ciphertext, 0, combined, NonceSize + TagSize, ciphertext.Length);

        return EncryptedPrefix + Convert.ToBase64String(combined);
    }

    /// <summary>
    /// Decrypts a secret previously encrypted by <see cref="EncryptSecret"/>.
    /// Returns plaintext unchanged if it does not carry the encrypted prefix.
    /// </summary>
    public string DecryptSecret(string storedValue)
    {
        if (string.IsNullOrEmpty(storedValue))
            return string.Empty;

        if (!storedValue.StartsWith(EncryptedPrefix, StringComparison.Ordinal))
            return storedValue;

        var combined = Convert.FromBase64String(storedValue[EncryptedPrefix.Length..]);
        if (combined.Length < NonceSize + TagSize)
            throw new CryptographicException("Encrypted secret payload is truncated.");

        var nonce = combined.AsSpan(0, NonceSize);
        var tag = combined.AsSpan(NonceSize, TagSize);
        var ciphertext = combined.AsSpan(NonceSize + TagSize);
        var plaintextBytes = new byte[ciphertext.Length];

        var key = DeriveSecretEncryptionKey();
        using var aesGcm = new AesGcm(key, TagSize);
        aesGcm.Decrypt(nonce, ciphertext, tag, plaintextBytes);

        return Encoding.UTF8.GetString(plaintextBytes);
    }

    private byte[] DeriveSecretEncryptionKey()
    {
        if (_cryptoStorageComponent.KeyPair.Private is not Ed25519PrivateKeyParameters edPrivate)
            throw new InvalidOperationException("Configured private key is not an Ed25519 private key.");

        var ikm = edPrivate.GetEncoded();
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, info: SecretKeyInfo);
    }
}
