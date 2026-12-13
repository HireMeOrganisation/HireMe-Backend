using HireMe.Data.Entities;

namespace HireMe.Services.CvTracker;

public record CvApplicationDto(
    Guid Id,
    Guid SpaceId,
    string EmployerName,
    string JobTitle,
    string? JobUrl,
    string? Location,
    string? SalaryRange,
    string? ContactPerson,
    string? ContactEmail,
    string JobDescription,
    string EmployerNotes,
    CvApplicationStatus Status,
    DateTime? AppliedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public record CreateCvApplicationRequest(
    string EmployerName,
    string JobTitle,
    string? JobUrl,
    string? Location,
    string? SalaryRange,
    string? ContactPerson,
    string? ContactEmail,
    string? JobDescription,
    string? EmployerNotes,
    CvApplicationStatus Status = CvApplicationStatus.Draft,
    DateTime? AppliedAt = null);

public record UpdateCvApplicationRequest(
    string EmployerName,
    string JobTitle,
    string? JobUrl,
    string? Location,
    string? SalaryRange,
    string? ContactPerson,
    string? ContactEmail,
    string? JobDescription,
    string? EmployerNotes,
    CvApplicationStatus Status,
    DateTime? AppliedAt);

public record UpdateCvApplicationStatusRequest(CvApplicationStatus Status);
