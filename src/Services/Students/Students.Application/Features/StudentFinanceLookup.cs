using MediatR;

namespace Coaching.Students.Application.Features;

/// <summary>Finance receives identity and batch details without private contact, device or photo data.</summary>
public sealed record StudentFinanceReference(
    Guid Id, string StudentNo, string FullName, int ClassLevel, Guid? BatchId, string? BatchName);

public sealed record SearchStudentFinanceLookupQuery(string? Search) : IRequest<IReadOnlyList<StudentFinanceReference>>;

public sealed class SearchStudentFinanceLookupHandler(IStudentFinanceLookupStore store)
    : IRequestHandler<SearchStudentFinanceLookupQuery, IReadOnlyList<StudentFinanceReference>>
{
    public Task<IReadOnlyList<StudentFinanceReference>> Handle(SearchStudentFinanceLookupQuery query, CancellationToken ct)
    {
        var search = query.Search?.Trim();
        if (string.IsNullOrEmpty(search) || search.Length is < 2 or > 100)
            throw new StudentInputException("search", "Enter between 2 and 100 characters to find a student.");

        return store.SearchAsync(search, ct);
    }
}

public sealed record GetStudentFinanceLookupQuery(Guid Id) : IRequest<StudentFinanceReference?>;

public sealed class GetStudentFinanceLookupHandler(IStudentFinanceLookupStore store)
    : IRequestHandler<GetStudentFinanceLookupQuery, StudentFinanceReference?>
{
    public Task<StudentFinanceReference?> Handle(GetStudentFinanceLookupQuery query, CancellationToken ct)
    {
        if (query.Id == Guid.Empty)
            throw new StudentInputException("id", "Select a valid student.");

        return store.GetActiveAsync(query.Id, ct);
    }
}
