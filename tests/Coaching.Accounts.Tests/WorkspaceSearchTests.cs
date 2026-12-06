using Coaching.Accounts.Application.Features;
using Coaching.Accounts.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Accounts.Tests;

public sealed class WorkspaceSearchTests
{
    [Theory]
    [InlineData(null, 5)] [InlineData("", 5)] [InlineData("a", 5)] [InlineData("  ", 5)]
    [InlineData("valid", 0)] [InlineData("valid", 6)]
    public async Task Invalid_queries_are_rejected_before_store_access(string? query, int limit)
    {
        var store = new RecordingStore();
        await Assert.ThrowsAsync<ArgumentException>(() => new SearchEmployeesDirectoryHandler(store).Handle(new(query, limit), CancellationToken.None));
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Trims_unicode_query_and_preserves_literal_wildcards()
    {
        var store = new RecordingStore();
        await new SearchEmployeesDirectoryHandler(store).Handle(new("  বাংলা_%!  ", 3), CancellationToken.None);
        Assert.Equal("বাংলা_%!", store.Search); Assert.Equal(3, store.Limit);
        await Assert.ThrowsAsync<ArgumentException>(() => new SearchEmployeesDirectoryHandler(store).Handle(new(new string('x', 101), 5), CancellationToken.None));
    }

    [Fact]
    public void PostgreSql_search_is_bounded_literal_and_projects_only_result_cards()
    {
        using var db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test").Options);
        var store = new WorkspaceSearchStore(db);
        var staff = store.EmployeesQuery("QA_%!", 5).ToQueryString();
        Assert.Contains("%QA!_!%!!%", staff); Assert.Contains("ILIKE", staff); Assert.Contains("\"IsActive\"", staff);
        Assert.Contains("LIMIT", staff); Assert.Contains("upper(", staff);
        Assert.DoesNotContain("\"Phone\"", staff); Assert.DoesNotContain("\"Rate\"", staff);
        var invoices = store.InvoicesQuery("QA_%!", 5).ToQueryString();
        Assert.Contains("ILIKE", invoices); Assert.Contains("LIMIT", invoices);
        Assert.DoesNotContain("\"Amount\"", invoices); Assert.DoesNotContain("\"PaidAmount\"", invoices);
    }

    private sealed class RecordingStore : IWorkspaceSearchStore
    {
        public int Calls { get; private set; }
        public string? Search { get; private set; }
        public int Limit { get; private set; }
        public Task<IReadOnlyList<DirectorySearchMatch>> EmployeesAsync(string search, int limit, CancellationToken ct)
        {
            Calls++; Search = search; Limit = limit;
            return Task.FromResult<IReadOnlyList<DirectorySearchMatch>>([]);
        }
        public Task<IReadOnlyList<DirectorySearchMatch>> InvoicesAsync(string search, int limit, CancellationToken ct)
        {
            Calls++; Search = search; Limit = limit;
            return Task.FromResult<IReadOnlyList<DirectorySearchMatch>>([]);
        }
    }
}

