using MediatR;

namespace Coaching.Accounts.Application.Features;

public sealed record SearchStaffAccountsQuery(string? Search, string? StaffType) : IRequest<IReadOnlyList<StaffAccountReference>>;
public sealed class SearchStaffAccountsHandler(IStaffAccountLookupStore store)
    : IRequestHandler<SearchStaffAccountsQuery, IReadOnlyList<StaffAccountReference>>
{
    public Task<IReadOnlyList<StaffAccountReference>> Handle(SearchStaffAccountsQuery request, CancellationToken ct)
    {
        var search = FinanceInput.RequiredText(request.Search, 2, 100, "search");
        var staffType = StaffInput.Choice(request.StaffType, ["Teacher", "OfficeStaff"], "staffType")!;
        return store.SearchAsync(search, staffType, ct);
    }
}

public sealed record GetStaffAccountQuery(Guid Id) : IRequest<StaffAccountReference?>;
public sealed class GetStaffAccountHandler(IStaffAccountLookupStore store)
    : IRequestHandler<GetStaffAccountQuery, StaffAccountReference?>
{
    public Task<StaffAccountReference?> Handle(GetStaffAccountQuery request, CancellationToken ct)
    {
        StaffInput.Id(request.Id, "staffId");
        return store.GetAsync(request.Id, ct);
    }
}
