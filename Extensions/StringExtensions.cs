using System.Text;
using HireMe.Helpers;
using Newtonsoft.Json;

namespace HireMe.Extensions;

/// <summary>
/// Provides extension methods for JSON conversion and Base64 encoding/decoding operations on strings.
/// </summary>
public static class StringExtensions
{
    /// <summary>
    /// Deserializes a JSON string into an instance of <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">The target type to deserialize into.</typeparam>
    /// <param name="json">The JSON string to deserialize. Can be <see langword="null"/>.</param>
    /// <returns>
    /// An instance of <typeparamref name="T"/> when deserialization succeeds;
    /// otherwise <see langword="null"/>.
    /// </returns>
    public static T? ToObject<T>(this string? json)
    {
        return JsonConvert.DeserializeObject<T>(json);
    }

    /// <summary>
    /// Encodes a UTF-8 string into its Base64 representation.
    /// </summary>
    /// <param name="value">The plain text string to encode. If <see langword="null"/>, an empty string is used.</param>
    /// <returns>
    /// A Base64-encoded string when conversion succeeds; otherwise <see langword="null"/>.
    /// </returns>
    /// <remarks>
    /// Exceptions are captured internally via <see cref="Try.Invoke(System.Action)"/> and not rethrown.
    /// </remarks>
    public static string? ToBase64(this string? value)
    {
        string? output = null;

        Try.Invoke(() =>
        {
            var bytes = Encoding.UTF8.GetBytes(value ?? "");
            output = Convert.ToBase64String(bytes);
        });

        return output;
    }

    /// <summary>
    /// Decodes a Base64 string into its UTF-8 plain text representation.
    /// </summary>
    /// <param name="base64Value">The Base64 string to decode. If <see langword="null"/>, an empty string is used.</param>
    /// <returns>
    /// The decoded plain text string when conversion succeeds; otherwise <see langword="null"/>.
    /// </returns>
    /// <remarks>
    /// Exceptions are captured internally via <see cref="Try.Invoke(System.Action)"/> and not rethrown.
    /// Invalid Base64 input will therefore produce a <see langword="null"/> result.
    /// </remarks>
    public static string? FromBase64(this string? base64Value)
    {
        string? output = null;

        Try.Invoke(() =>
        {
            var bytes = Convert.FromBase64String(base64Value ?? "");
            output = Encoding.UTF8.GetString(bytes);
        });

        return output;
    }

    /// <summary>
    /// Determines whether a string represents a truthy value.
    /// </summary>
    /// <param name="value">The string to evaluate. Can be <see langword="null"/>.</param>
    /// <returns>
    /// <see langword="true"/> if the string is "true", "1", "yes", or "on" (case-insensitive); otherwise <see langword="false"/>.
    /// </returns>
    public static bool IsTruthy(this string? value)
    {
        if (value is null)
            return false;

        var lowerValue = value.ToLowerInvariant();
        return lowerValue is "true" or "1" or "yes" or "on";
    }
}