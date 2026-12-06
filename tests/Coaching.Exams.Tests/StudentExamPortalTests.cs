using Coaching.Exams.Application.Features;
using Coaching.Exams.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Exams.Tests;

public sealed class StudentExamPortalTests
{
    [Fact]
    public void Published_result_query_filters_the_owner_and_publication_before_pagination_and_omits_peer_names()
    {
        using var db = new ExamsDbContext(new DbContextOptionsBuilder<ExamsDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var studentId = Guid.NewGuid();
        var sql = new StudentExamStore(db).OwnedPublishedResultsQuery(studentId, 2026)
            .OrderByDescending(row => row.ExamDate).Skip(10).Take(10).ToQueryString();
        Assert.Contains(studentId.ToString(), sql);
        Assert.Contains("\"StudentId\" =", sql);
        Assert.Contains(".\"IsPublished\"", sql);
        Assert.Contains("\"ExamDate\" >=", sql);
        Assert.Contains("\"ExamDate\" <", sql);
        Assert.DoesNotContain("\"FullName\"", sql);
        Assert.DoesNotContain("\"StudentNo\"", sql);
        Assert.True(sql.IndexOf("WHERE", StringComparison.Ordinal) < sql.IndexOf("LIMIT", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, false, "Unmarked", null)]
    [InlineData("20", true, "Absent", null)]
    [InlineData("39.99", false, "Fail", "39.99")]
    [InlineData("40", false, "Pass", "40")]
    public void Own_result_uses_only_the_published_score_without_inventing_a_class_rank(string? score, bool absent, string result, string? percentage)
    {
        var row = GetOwnExamResultsHandler.Result(Record() with { Score = Number(score), IsAbsent = absent });
        Assert.Equal(result, row.Result); Assert.Equal(Number(percentage), row.Percentage);
        Assert.DoesNotContain(typeof(OwnExamResult).GetProperties(), property => property.Name is "Rank" or "Rows" or "StudentNo" or "FullName");
    }

    [Fact]
    public async Task Handler_passes_the_linked_student_and_uses_Dhaka_year_and_store_totals()
    {
        var store = new Store { Data = new([Record() with { ClassName = "", TotalMarks = 6, Score = 1 }], 21) };
        var studentId = Guid.NewGuid();
        var result = await new GetOwnExamResultsHandler(store, new Clock()).Handle(new(studentId, null, 2, 10), default);
        Assert.Equal((studentId, 2027, 2, 10), store.Last);
        Assert.Equal(21, result.TotalCount); Assert.Equal(3, result.TotalPages);
        Assert.Equal("Class 13", result.Items[0].ClassName);
        Assert.Equal(16.67m, result.Items[0].Percentage);
    }

    [Theory]
    [InlineData(1999, 1, 10)]
    [InlineData(2101, 1, 10)]
    [InlineData(2026, 0, 10)]
    [InlineData(2026, 1, 101)]
    public async Task Invalid_filters_are_rejected_before_data_access(int year, int page, int size)
    {
        var store = new Store();
        await Assert.ThrowsAsync<ExamInputException>(() => new GetOwnExamResultsHandler(store, new Clock())
            .Handle(new(Guid.NewGuid(), year, page, size), default));
        Assert.Null(store.Last);
    }

    private static decimal? Number(string? value) => value is null ? null : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    private static OwnExamRecord Record() => new()
    { ExamId = Guid.NewGuid(), Title = "Published assessment", ExamDate = new(2026, 12, 1), ClassLevel = 13,
        ClassName = "Nursery", BatchName = "Morning", SubjectName = "Literacy", TotalMarks = 100, PassMarks = 40, Score = 75, PublishedAt = DateTimeOffset.UtcNow };
    private sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 12, 31, 20, 0, 0, TimeSpan.Zero); }
    private sealed class Store : IStudentExamStore
    {
        public (Guid, int, int, int)? Last { get; private set; }
        public OwnExamPageData Data { get; init; } = new([], 0);
        public Task<OwnExamPageData> ListAsync(Guid studentId, int year, int page, int pageSize, CancellationToken ct)
        { Last = (studentId, year, page, pageSize); return Task.FromResult(Data); }
    }
}
