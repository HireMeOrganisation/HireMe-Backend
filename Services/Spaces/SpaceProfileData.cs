namespace HireMe.Services.Spaces;

public class SpaceProfileData
{
    public string Headline { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public List<string> Phones { get; set; } = [];
    public string Location { get; set; } = string.Empty;
    public string Website { get; set; } = string.Empty;
    public string LinkedIn { get; set; } = string.Empty;
    public string GitHub { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public List<WorkExperienceItem> Experience { get; set; } = [];
    public List<EducationItem> Education { get; set; } = [];
    public List<string> Skills { get; set; } = [];
    public List<ProjectItem> Projects { get; set; } = [];
    public List<LanguageItem> Languages { get; set; } = [];
    public List<CertificationItem> Certifications { get; set; } = [];
    public string AdditionalNotes { get; set; } = string.Empty;
}

public class WorkExperienceItem
{
    public string Company { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
    public bool IsCurrent { get; set; }
    public string Description { get; set; } = string.Empty;
    public List<string> Highlights { get; set; } = [];
}

public class EducationItem
{
    public string Institution { get; set; } = string.Empty;
    public string Degree { get; set; } = string.Empty;
    public string FieldOfStudy { get; set; } = string.Empty;
    public string StartDate { get; set; } = string.Empty;
    public string EndDate { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
}

public class ProjectItem
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Technologies { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public class LanguageItem
{
    public string Name { get; set; } = string.Empty;
    public string Proficiency { get; set; } = string.Empty;
}

public class CertificationItem
{
    public string Name { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string Date { get; set; } = string.Empty;
}
