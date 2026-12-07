// ReSharper disable EntityFramework.ModelValidation.UnlimitedStringLength

namespace HireMe.Data.Entities;

/// <summary>
/// Represents a persisted key-value application setting.
/// </summary>
public class Setting : IRepositable
{
    /// <summary>
    /// Gets or sets the unique identifier for this setting.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the setting key.
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the setting value associated with <see cref="Key"/>.
    /// </summary>
    public string Value { get; set; } = string.Empty;
}