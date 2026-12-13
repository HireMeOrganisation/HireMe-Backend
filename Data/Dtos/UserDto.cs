namespace HireMe.Data.Dtos;

public class UserDto
{
    public string Id { get; set; } = string.Empty;

    public string Username { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public DateTime DateJoined { get; set; }

    public bool IsActive { get; set; }

    public bool IsBanned { get; set; }

    public string? BanReason { get; set; }

    public DateTime? BannedAt { get; set; }

    public bool IsOp { get; set; }
}