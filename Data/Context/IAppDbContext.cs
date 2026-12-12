using HireMe.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace HireMe.Data.Context;

public interface IAppDbContext : ICurrentDbContext
{
    DbSet<User> Users { get; set; }
    DbSet<Op> Ops { get; set; }
    DbSet<Avatar> Avatars { get; set; }
    DbSet<Setting> Settings { get; set; }
    DbSet<PasswordResetRequest> PasswordResetRequests { get; set; }
}