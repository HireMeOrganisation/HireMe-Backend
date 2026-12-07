using System.Security.Cryptography;
using DIAutowire.Attributes.Implementation;
using DIAutowire.Attributes.Interface;
using Isopoh.Cryptography.Argon2;

namespace HireMe.Services.Hasher;

/// <summary>
/// Provides hashing and hash-verification helpers using Argon2 and SHA-256.
/// </summary>
[Service]
[Autowire]
public partial class HasherService
{
    /// <summary>
    /// Computes an Argon2 hash for the provided plaintext.
    /// </summary>
    /// <param name="stringToHash">The plaintext value to hash.</param>
    /// <returns>
    /// An encoded Argon2 hash string containing the algorithm parameters and salt.
    /// </returns>
    public string Argon2Hash(string stringToHash) => Argon2.Hash(stringToHash);

    /// <summary>
    /// Computes a SHA-256 hash for the provided plaintext and returns it as Base64.
    /// </summary>
    /// <param name="stringToHash">The plaintext value to hash.</param>
    /// <returns>The Base64-encoded SHA-256 hash.</returns>
    public string Sha256Hash(string stringToHash) =>
        Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(stringToHash)));

    /// <summary>
    /// Verifies whether a plaintext value matches a previously generated Argon2 hash.
    /// </summary>
    /// <param name="stringToVerify">The plaintext value to verify.</param>
    /// <param name="hash">The stored Argon2 hash to compare against.</param>
    /// <returns>true if the plaintext matches the hash; otherwise, false.</returns>
    public bool Argon2Verify(string stringToVerify, string hash) => Argon2.Verify(hash, stringToVerify);

    /// <summary>
    /// Verifies whether a plaintext value matches a Base64-encoded SHA-256 hash.
    /// </summary>
    /// <param name="stringToVerify">The plaintext value to verify.</param>
    /// <param name="hash">The expected Base64-encoded SHA-256 hash.</param>
    /// <returns> true if the plaintext matches the hash; otherwise, false.</returns>
    public bool Sha256Verify(string stringToVerify, string hash) =>
        Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(stringToVerify))) == hash;
}