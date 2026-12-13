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
    DbSet<Space> Spaces { get; set; }
    DbSet<SpaceMember> SpaceMembers { get; set; }
    DbSet<CvApplication> CvApplications { get; set; }
    DbSet<GeneratedCv> GeneratedCvs { get; set; }
    DbSet<SpaceEmail> SpaceEmails { get; set; }
}
