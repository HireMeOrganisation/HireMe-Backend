// ReSharper disable RedundantNameQualifier

using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using HireMe.Helpers;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Signers;

namespace HireMe.Services.Crypto;

/// <summary>
/// Provides low-level Ed25519 cryptographic operations, including key generation,
/// key persistence, signing, and signature verification.
/// </summary>
[Service]
[Autowire]
public partial class CryptoCoreService
{
    /// <summary>
    /// Generates a new Ed25519 asymmetric key pair.
    /// </summary>
    /// <returns>
    /// A <see cref="ValueTask"/> containing the generated
    /// <see cref="AsymmetricCipherKeyPair"/>.
    /// </returns>
    public ValueTask<Org.BouncyCastle.Crypto.AsymmetricCipherKeyPair> GenerateKeyPair()
    {
        var keyPairGenerator = new Ed25519KeyPairGenerator();
        keyPairGenerator.Init(new KeyGenerationParameters(new Org.BouncyCastle.Security.SecureRandom(), 256));
        return new ValueTask<AsymmetricCipherKeyPair>(keyPairGenerator.GenerateKeyPair());
    }

    /// <summary>
    /// Saves the provided key pair to disk in DER-encoded byte format.
    /// </summary>
    /// <param name="keyPair">The asymmetric key pair to persist.</param>
    /// <param name="privateKeyPath">The destination file path for the private key.</param>
    /// <param name="publicKeyPath">The destination file path for the public key.</param>
    /// <returns>A task that completes when both files are written.</returns>
    /// <exception cref="IOException">Thrown when file I/O fails.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// Thrown when the process does not have permission to write the files.
    /// </exception>
    public async Task SaveKeyPairToFiles(Org.BouncyCastle.Crypto.AsymmetricCipherKeyPair keyPair, string privateKeyPath,
        string publicKeyPath)
    {
        await File.WriteAllTextAsync(privateKeyPath, (PemString)keyPair.Private);
        await File.WriteAllTextAsync(publicKeyPath, (PemString)keyPair.Public);
    }

    /// <summary>
    /// Loads an asymmetric key pair from DER-encoded key files.
    /// </summary>
    /// <param name="privateKeyPath">The file path containing the private key bytes.</param>
    /// <param name="publicKeyPath">The file path containing the public key bytes.</param>
    /// <returns>
    /// A task producing an <see cref="AsymmetricCipherKeyPair"/> composed from the loaded keys.
    /// </returns>
    /// <exception cref="IOException">Thrown when file I/O fails.</exception>
    /// <exception cref="Org.BouncyCastle.Security.SecurityUtilityException">
    /// Thrown when the key bytes cannot be parsed into valid key objects.
    /// </exception>
    public async Task<Org.BouncyCastle.Crypto.AsymmetricCipherKeyPair> LoadKeyPairFromFiles(string privateKeyPath,
        string publicKeyPath)
    {
        var privateKeyPem = await File.ReadAllTextAsync(privateKeyPath);
        var publicKeyPem = await File.ReadAllTextAsync(publicKeyPath);

        return new AsymmetricCipherKeyPair((PemString)publicKeyPem, (PemString)privateKeyPem);
    }

    /// <summary>
    /// Signs UTF-8 encoded input data using an Ed25519 private key.
    /// </summary>
    /// <param name="data">The plaintext data to sign.</param>
    /// <param name="privateKey">The private key used to generate the signature.</param>
    /// <returns>
    /// A task producing the signature encoded as a Base64 string.
    /// </returns>
    /// <exception cref="Exception">
    /// Propagates cryptographic and encoding errors via the returned task.
    /// </exception>
    public Task<string> SignDataAsync(string data, Org.BouncyCastle.Crypto.AsymmetricKeyParameter privateKey)
    {
        try
        {
            var signer = new Ed25519Signer();
            signer.Init(true, privateKey);
            var dataBytes = System.Text.Encoding.UTF8.GetBytes(data);
            signer.BlockUpdate(dataBytes, 0, dataBytes.Length);
            var signature = signer.GenerateSignature();
            return Task.FromResult(Convert.ToBase64String(signature));
        }
        catch (Exception exception)
        {
            return Task.FromException<string>(exception);
        }
    }

    /// <summary>
    /// Verifies a Base64-encoded Ed25519 signature against UTF-8 encoded input data.
    /// </summary>
    /// <param name="data">The original plaintext data that was signed.</param>
    /// <param name="signatureBase64">The Base64-encoded signature to validate.</param>
    /// <param name="publicKey">The public key used to verify the signature.</param>
    /// <returns>
    /// A task producing <see langword="true"/> when the signature is valid; otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="Exception">
    /// Propagates cryptographic, Base64 parsing, and encoding errors via the returned task.
    /// </exception>
    public Task<bool> VerifySignatureAsync(string data, string signatureBase64,
        Org.BouncyCastle.Crypto.AsymmetricKeyParameter publicKey)
    {
        try
        {
            var signer = new Ed25519Signer();
            signer.Init(false, publicKey);
            var dataBytes = System.Text.Encoding.UTF8.GetBytes(data);
            signer.BlockUpdate(dataBytes, 0, dataBytes.Length);
            var signatureBytes = Convert.FromBase64String(signatureBase64);
            return Task.FromResult(signer.VerifySignature(signatureBytes));
        }
        catch (Exception exception)
        {
            return Task.FromException<bool>(exception);
        }
    }
}