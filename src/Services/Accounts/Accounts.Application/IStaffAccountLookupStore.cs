namespace Coaching.Accounts.Application;

public sealed record StaffAccountReference(Guid Id, string StaffNo, string FullName, string StaffType, bool IsActive);

public interface IStaffAccountLookupStore
{
    Task<IReadOnlyList<StaffAccountReference>> SearchAsync(string search, string staffType, CancellationToken ct);
    Task<StaffAccountReference?> GetAsync(Guid id, CancellationToken ct);
}
