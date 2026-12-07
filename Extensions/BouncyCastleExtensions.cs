using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.X509;

namespace HireMe.Extensions;

public static class BouncyCastleKeyExtensions
{
    /// <summary>
    /// Converts a BouncyCastle <see cref="AsymmetricKeyParameter"/> to its DER-encoded byte array representation.
    /// </summary>
    /// <param name="key">The asymmetric key parameter to convert.</param>
    /// <returns>A byte array containing the DER-encoded representation of the key.</returns>
    public static byte[] ToDerBytes(this AsymmetricKeyParameter key)
    {
        return key.IsPrivate
            ? PrivateKeyInfoFactory.CreatePrivateKeyInfo(key).GetDerEncoded()
            : SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(key).GetDerEncoded();
    }
}