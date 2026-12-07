using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.OpenSsl;

namespace HireMe.Helpers;

/// <summary>
/// Represents a PEM-encoded asymmetric key string and its parsed
/// <see cref="AsymmetricKeyParameter"/> representation.
/// </summary>
/// <remarks>
/// This type eagerly parses the provided PEM value in the constructor and exposes
/// implicit conversions to and from related types for ergonomic usage.
/// </remarks>
public class PemString
{
    private string _value = null!;
    private AsymmetricKeyParameter _keyParameter = null!;

    public PemString(string value)
    {
        _value = value;
        ConvertValueToKeyParameter();
    }

    public PemString(AsymmetricKeyParameter keyParameter)
    {
        _keyParameter = keyParameter;
        ConvertKeyParameterToValue();
    }

    /// <summary>
    /// Parses the internal PEM string and updates the cached key parameter.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the PEM value cannot be converted to an <see cref="AsymmetricKeyParameter"/>.
    /// </exception>
    private void ConvertValueToKeyParameter()
    {
        using var stringReader = new StringReader(_value);
        using var pemReader = new PemReader(stringReader);
        _keyParameter = pemReader.ReadObject() as AsymmetricKeyParameter ??
                        throw new InvalidOperationException("Failed to convert PEM string to AsymmetricKeyParameter.");
    }

    /// <summary>
    /// Converts the internal <see cref="AsymmetricKeyParameter"/> to a PEM string and updates the cached value.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the key parameter cannot be converted to a PEM string.
    /// </exception>
    private void ConvertKeyParameterToValue()
    {
        using var stringWriter = new StringWriter();
        using var pemWriter = new PemWriter(stringWriter);
        pemWriter.WriteObject(_keyParameter);
        pemWriter.Writer.Flush();
        _value = stringWriter.ToString();
    }

    /// <summary>
    /// Converts a <see cref="PemString"/> instance to its underlying PEM text.
    /// </summary>
    /// <param name="pemString">The source <see cref="PemString"/> instance.</param>
    public static implicit operator string(PemString pemString)
    {
        return pemString._value;
    }

    /// <summary>
    /// Converts a <see cref="PemString"/> instance to its parsed
    /// <see cref="AsymmetricKeyParameter"/>.
    /// </summary>
    /// <param name="pemString">The source <see cref="PemString"/> instance.</param>
    public static implicit operator AsymmetricKeyParameter(PemString pemString)
    {
        return pemString._keyParameter;
    }

    /// <summary>
    /// Converts PEM text to a new <see cref="PemString"/> instance.
    /// </summary>
    /// <param name="value">The PEM-encoded key string.</param>
    public static implicit operator PemString(string value)
    {
        return new PemString(value);
    }

    /// <summary>
    /// Converts an <see cref="AsymmetricKeyParameter"/> to a new <see cref="PemString"/> instance.
    /// </summary>
    /// <param name="keyParameter">The asymmetric key parameter.</param>
    public static implicit operator PemString(AsymmetricKeyParameter keyParameter)
    {
        return new PemString(keyParameter);
    }
}