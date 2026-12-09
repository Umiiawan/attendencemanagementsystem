namespace AttendanceSystem.Infrastructure.Persistence;

public sealed class AppEmployeeCredential
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid DeviceId { get; set; }
    public string CredentialType { get; set; } = string.Empty;
    public string? TemplateRef { get; set; }
    public string Status { get; set; } = "pending";
    public DateTime EnrolledAt { get; set; }
}
