using Coaching.Exams.Application.Features;
using Coaching.Exams.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Exams.Tests;

public sealed class WorkspaceSearchTests
{
    [Theory]
    [InlineData(null, 5)] [InlineData("", 5)] [InlineData("a", 5)] [InlineData("  ", 5)]
    [InlineData("valid", 0)] [InlineData("valid", 6)]
    public async Task Invalid_queries_are_rejected_before_store_access(string? query, int limit)
    {
        var store = new RecordingStore();
        await Assert.ThrowsAsync<ArgumentException>(() => new SearchExamsDirectoryHandler(store).Handle(new(query, limit), CancellationToken.None));
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Trims_unicode_query_and_preserves_literal_wildcards()
    {
        var store = new RecordingStore();
        await new SearchExamsDirectoryHandler(store).Handle(new("  বাংলা_%!  ", 3), CancellationToken.None);
        Assert.Equal("বাংলা_%!", store.Search); Assert.Equal(3, store.Limit);
        await Assert.ThrowsAsync<ArgumentException>(() => new SearchExamsDirectoryHandler(store).Handle(new(new string('x', 101), 5), CancellationToken.None));
    }

    [Fact]
    public void PostgreSql_search_is_bounded_literal_and_projects_only_result_cards()
    {
        using var db = new ExamsDbContext(new DbContextOptionsBuilder<ExamsDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var store = new WorkspaceSearchStore(db);
        var sql = store.ExamsQuery("Math_%!", 5).ToQueryString();
        Assert.Contains("%Math!_!%!!%", sql); Assert.Contains("ILIKE", sql); Assert.Contains("LIMIT", sql);
        Assert.DoesNotContain("ExamResults", sql); Assert.DoesNotContain("\"Score\"", sql);
        Assert.DoesNotContain("\"TotalMarks\"", sql);
    }

    private sealed class RecordingStore : IWorkspaceSearchStore
    {
        public int Calls { get; private set; }
        public string? Search { get; private set; }
        public int Limit { get; private set; }
        public Task<IReadOnlyList<DirectorySearchMatch>> ExamsAsync(string search, int limit, CancellationToken ct)
        {
            Calls++; Search = search; Limit = limit;
            return Task.FromResult<IReadOnlyList<DirectorySearchMatch>>([]);
        }
    }
}

