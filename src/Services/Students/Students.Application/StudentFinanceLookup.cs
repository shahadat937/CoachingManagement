using Coaching.Students.Application.Features;

namespace Coaching.Students.Application;

/// <summary>Minimal, active learner identities available to the Accounts service.</summary>
public interface IStudentFinanceLookupStore
{
    Task<IReadOnlyList<StudentFinanceReference>> SearchAsync(string search, CancellationToken ct = default);
    Task<StudentFinanceReference?> GetActiveAsync(Guid id, CancellationToken ct = default);
}
