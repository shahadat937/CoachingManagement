using System.Globalization;
using MediatR;

namespace Coaching.Exams.Application.Features;

public sealed record OwnExamResult(Guid ExamId, string Title, DateOnly ExamDate, int ClassLevel, string ClassName,
    string? BatchName, string SubjectName, decimal TotalMarks, decimal PassMarks, decimal? Score, bool IsAbsent,
    decimal? Percentage, string Result, DateTimeOffset? PublishedAt);
public sealed record OwnExamPage(IReadOnlyList<OwnExamResult> Items, int TotalCount, int Page, int PageSize, int TotalPages);
public sealed record OwnExamRecord
{
    public Guid ExamId { get; init; }
    public string Title { get; init; } = string.Empty;
    public DateOnly ExamDate { get; init; }
    public int ClassLevel { get; init; }
    public string ClassName { get; init; } = string.Empty;
    public string? BatchName { get; init; }
    public string SubjectName { get; init; } = string.Empty;
    public decimal TotalMarks { get; init; }
    public decimal PassMarks { get; init; }
    public decimal? Score { get; init; }
    public bool IsAbsent { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
}
public sealed record OwnExamPageData(IReadOnlyList<OwnExamRecord> Items, int TotalCount);

public interface IStudentExamStore
{
    Task<OwnExamPageData> ListAsync(Guid studentId, int year, int page, int pageSize, CancellationToken ct);
}

public sealed record GetOwnExamResultsQuery(Guid StudentId, int? Year = null, int Page = 1, int PageSize = 10) : IRequest<OwnExamPage>;
public sealed class GetOwnExamResultsHandler(IStudentExamStore store, TimeProvider clock)
    : IRequestHandler<GetOwnExamResultsQuery, OwnExamPage>
{
    public async Task<OwnExamPage> Handle(GetOwnExamResultsQuery query, CancellationToken ct)
    {
        if (query.StudentId == Guid.Empty) throw new ExamInputException("studentId", "A linked student account is required.");
        var year = query.Year ?? TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka")).Year;
        if (year is < 2000 or > 2100) throw new ExamInputException("year", "Year must be between 2000 and 2100.");
        if (query.Page is < 1 or > 1_000_000 || query.PageSize is < 1 or > 100)
            throw new ExamInputException("page", "Use a valid page and a page size between 1 and 100.");
        var data = await store.ListAsync(query.StudentId, year, query.Page, query.PageSize, ct);
        return new(data.Items.Select(Result).ToArray(), data.TotalCount, query.Page, query.PageSize,
            (int)Math.Ceiling(data.TotalCount / (double)query.PageSize));
    }

    public static OwnExamResult Result(OwnExamRecord row) => new(row.ExamId, row.Title, row.ExamDate, row.ClassLevel,
        string.IsNullOrWhiteSpace(row.ClassName) ? "Class " + row.ClassLevel.ToString(CultureInfo.InvariantCulture) : row.ClassName,
        row.BatchName, row.SubjectName, row.TotalMarks, row.PassMarks, row.Score, row.IsAbsent,
        row.Score is { } score && !row.IsAbsent && row.TotalMarks > 0
            ? decimal.Round(score * 100m / row.TotalMarks, 2, MidpointRounding.AwayFromZero) : null,
        row.IsAbsent ? "Absent" : row.Score is null ? "Unmarked" : row.Score >= row.PassMarks ? "Pass" : "Fail", row.PublishedAt);
}
