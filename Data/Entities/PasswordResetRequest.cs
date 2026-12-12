using System.ComponentModel.DataAnnotations;

namespace HireMe.Data.Entities;

public class PasswordResetRequest : IRepositable
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public User User { get; set; } = null!;

    public DateTime RequestedAt { get; set; }

    [MaxLength(256)]
    public string ResetToken { get; set; } = string.Empty;

    public int AttemptCount { get; set; }
}