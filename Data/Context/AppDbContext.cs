// ReSharper disable UnusedMember.Global
// ReSharper disable ConvertToPrimaryConstructor

using DIAutowire.Attributes.Method;
using DIAutowire.Enums;
using HireMe.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace HireMe.Data.Context;

public class AppDbContext : DbContext, IAppDbContext
{
    public DbContext Context => this;

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users { get; set; }
    public DbSet<Op> Ops { get; set; }
    public DbSet<Avatar> Avatars { get; set; }
    public DbSet<Setting> Settings { get; set; }
    public DbSet<PasswordResetRequest> PasswordResetRequests { get; set; }

    /// <summary>
    /// Automatically applies any pending migrations to the database when the application starts.
    /// </summary>
    [Autorun(Priority = AutorunPriority.High)]
    public void AutoMigration()
    {
        var loggerResolver = this.GetService<DIAutowire.Helpers.ServiceResolver<ILogger<AppDbContext>>>();
        using var loggerScope = loggerResolver.ResolveScoped();
        var logger = loggerScope.Component;

        logger.LogInformation("Starting auto migration...");
        Database.Migrate();
        logger.LogInformation("Auto migration complete.");
    }
}