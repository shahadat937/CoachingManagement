using Coaching.BuildingBlocks;

namespace Coaching.Students.Domain;

public class Student : Entity
{
    public string StudentNo { get; set; } = default!;
    public string FullName { get; set; } = default!;
    public string? FullNameBangla { get; set; }
    public string? EducationSession { get; set; }
    public string? PresentAddress { get; set; }
    public string? PermanentAddress { get; set; }
    public int ClassLevel { get; set; } // Stable key from the Academic class catalogue.
    public string GuardianPhone { get; set; } = default!;
    public string? DeviceUserId { get; set; } // id enrolled on the fingerprint / RFID / face device
    /// <summary>
    /// Cross-service reference to the Academic batch this learner currently belongs to.
    /// It intentionally is not a database foreign key because Academic owns batches.
    /// </summary>
    public Guid? BatchId { get; set; }
    /// <summary>Readable batch snapshot supplied from Academic during assignment.</summary>
    public string? BatchName { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? DeactivatedAt { get; set; }
}
