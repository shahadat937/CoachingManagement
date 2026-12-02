namespace Coaching.Academic.Domain;

/// <summary>
/// A configured class level offered by the academy. The numeric key is shared
/// with existing student, subject, batch, and attendance records.
/// </summary>
public sealed class AcademicClass
{
    public int ClassLevel { get; set; }
    public string Name { get; set; } = default!;
}
