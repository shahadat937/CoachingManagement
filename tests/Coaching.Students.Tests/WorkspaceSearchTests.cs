using Coaching.Students.Application.Features;
using Coaching.Students.Infrastructure;
using Coaching.Students.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Students.Tests;

public sealed class WorkspaceSearchTests
{
    [Theory]
    [InlineData(null, 5)] [InlineData("", 5)] [InlineData("a", 5)] [InlineData("  ", 5)]
    [InlineData("valid", 0)] [InlineData("valid", 6)]
    public async Task Invalid_queries_are_rejected_before_store_access(string? query, int limit)
    {
        var store = new RecordingStore();
        await Assert.ThrowsAsync<ArgumentException>(() => new SearchStudentsDirectoryHandler(store).Handle(new(query, limit), CancellationToken.None));
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Trims_unicode_query_and_preserves_literal_wildcards()
    {
        var store = new RecordingStore();
        await new SearchStudentsDirectoryHandler(store).Handle(new("  বাংলা_%!  ", 3), CancellationToken.None);
        Assert.Equal("বাংলা_%!", store.Search); Assert.Equal(3, store.Limit);
        await Assert.ThrowsAsync<ArgumentException>(() => new SearchStudentsDirectoryHandler(store).Handle(new(new string('x', 101), 5), CancellationToken.None));
    }

    [Fact]
    public void PostgreSql_search_is_bounded_literal_and_projects_only_result_cards()
    {
        using var db = new StudentsDbContext(new DbContextOptionsBuilder<StudentsDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var store = new WorkspaceSearchStore(db);
        var sql = store.StudentsQuery("DEMO_%!", 5).ToQueryString();
        Assert.Contains("%DEMO!_!%!!%", sql);
        Assert.Contains("ILIKE", sql); Assert.Contains("ESCAPE '!'", sql);
        Assert.Contains("\"IsActive\"", sql); Assert.Contains("upper(", sql); Assert.Contains("LIMIT", sql);
        Assert.DoesNotContain("GuardianPhone", sql); Assert.DoesNotContain("DeviceUserId", sql);
        var owner = Guid.Parse("ed000000-0000-4000-8000-000000000001");
        var own = store.StudentsQuery("DEMO", 5, owner).ToQueryString();
        Assert.Contains(owner.ToString(), own); Assert.Contains("\"Id\" =", own);
        Assert.DoesNotContain("\"IsActive\"", own);
    }

    private sealed class RecordingStore : IWorkspaceSearchStore
    {
        public int Calls { get; private set; }
        public string? Search { get; private set; }
        public int Limit { get; private set; }
        public Task<IReadOnlyList<DirectorySearchMatch>> StudentsAsync(string search, int limit, Guid? studentId, CancellationToken ct)
        {
            Calls++; Search = search; Limit = limit;
            return Task.FromResult<IReadOnlyList<DirectorySearchMatch>>([]);
        }
    }
}

