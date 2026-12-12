using System.ComponentModel.DataAnnotations;
using HireMe.Data.Dtos;

namespace HireMe.Data.Entities;

/// <summary>
/// Represents an application user persisted in the database.
/// </summary>
public class User : IRepositable, IDto<UserDto>
{
    /// <summary>
    /// Gets or sets the unique identifier for the user.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the user's public username.
    /// </summary>
    /// <remarks>Maximum length: 64 characters.</remarks>
    [MaxLength(64)]
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the user's email address.
    /// </summary>
    /// <remarks>Maximum length: 256 characters.</remarks>
    [MaxLength(256)]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the user's password representation.
    /// </summary>
    /// <remarks>Maximum length: 256 characters.</remarks>
    [MaxLength(256)]
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the date and time when the user account was created.
    /// </summary>
    public DateTime DateJoined { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user account is active.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// If not null, indicates that this user has operator privileges in the application.
    /// </summary>
    public Op? Op { get; set; }

    /// <summary>
    /// Gets or sets the unique identifier used for validating user tokens. Used for invalidating previously issued tokens.
    /// </summary>
    public Guid UserTokenValidationId { get; set; } = Guid.NewGuid();

    public Avatar? Avatar { get; set; }

    public PasswordResetRequest? PasswordResetRequest { get; set; }

    public UserDto ToDto()
    {
        return new UserDto
        {
            Id = Id.ToString(),
            Username = Username,
            Email = Email,
            IsActive = IsActive,
            IsOp = Op != null
        };
    }
}