using Coaching.BuildingBlocks;

namespace Coaching.Academic.Domain;

/// <summary>
/// A named teaching group within a class level, such as Morning, Evening, or Batch A.
/// Subjects remain attached to the class level and are shared by its batches.
/// </summary>
public class AcademicBatch : Entity
{
    public int ClassLevel { get; set; }
    public string Name { get; set; } = default!;
    public string? Code { get; set; }
    public Guid? CoordinatorUserId { get; private set; }
    public string? CoordinatorName { get; private set; }

    /// <summary>
    /// Assigns the staff member who coordinates this batch, or clears the assignment.
    /// The user identifier is deliberately a cross-service reference rather than an
    /// Identity database foreign key.
    /// </summary>
    public void SetCoordinator(Guid? coordinatorUserId, string? coordinatorName)
    {
        if (coordinatorUserId is null && coordinatorName is null)
        {
            CoordinatorUserId = null;
            CoordinatorName = null;
            return;
        }

        if (coordinatorUserId is null || coordinatorUserId == Guid.Empty)
            throw new ArgumentException("A non-empty coordinator user ID is required.", nameof(coordinatorUserId));
        if (string.IsNullOrWhiteSpace(coordinatorName))
            throw new ArgumentException("A coordinator name is required.", nameof(coordinatorName));
        if (coordinatorName.Length > 200)
            throw new ArgumentOutOfRangeException(nameof(coordinatorName), "Coordinator name must be 200 characters or fewer.");

        CoordinatorUserId = coordinatorUserId;
        CoordinatorName = coordinatorName;
    }
}
