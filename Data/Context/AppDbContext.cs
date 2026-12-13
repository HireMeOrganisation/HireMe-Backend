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
    public DbSet<Space> Spaces { get; set; }
    public DbSet<SpaceMember> SpaceMembers { get; set; }
    public DbSet<CvApplication> CvApplications { get; set; }
    public DbSet<GeneratedCv> GeneratedCvs { get; set; }
    public DbSet<SpaceEmail> SpaceEmails { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Space>(entity =>
        {
            entity.HasIndex(s => s.InboundAliasToken).IsUnique();
            entity.Property(s => s.ProfileDataJson).HasColumnType("jsonb");

            entity.HasOne(s => s.Owner)
                .WithMany()
                .HasForeignKey(s => s.OwnerUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SpaceMember>(entity =>
        {
            entity.HasIndex(m => new { m.SpaceId, m.UserId }).IsUnique();

            entity.HasOne(m => m.Space)
                .WithMany(s => s.Members)
                .HasForeignKey(m => m.SpaceId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(m => m.User)
                .WithMany()
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CvApplication>(entity =>
        {
            entity.HasIndex(a => new { a.SpaceId, a.UpdatedAt });
            entity.HasIndex(a => new { a.SpaceId, a.Status });

            entity.HasOne(a => a.Space)
                .WithMany()
                .HasForeignKey(a => a.SpaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<GeneratedCv>(entity =>
        {
            entity.HasIndex(c => new { c.CvApplicationId, c.Version }).IsUnique();
            entity.HasIndex(c => new { c.CvApplicationId, c.CreatedAt });

            entity.HasOne(c => c.CvApplication)
                .WithMany()
                .HasForeignKey(c => c.CvApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SpaceEmail>(entity =>
        {
            entity.HasIndex(e => new { e.SpaceId, e.ExternalMessageId }).IsUnique();
            entity.HasIndex(e => new { e.SpaceId, e.ReceivedAt });

            entity.HasOne(e => e.Space)
                .WithMany()
                .HasForeignKey(e => e.SpaceId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.CvApplication)
                .WithMany()
                .HasForeignKey(e => e.CvApplicationId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }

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
