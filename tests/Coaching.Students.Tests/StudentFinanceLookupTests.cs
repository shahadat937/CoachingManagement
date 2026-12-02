using Coaching.Students.Application;
using Coaching.Students.Application.Features;
using Coaching.Students.Infrastructure;
using Coaching.Students.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coaching.Students.Tests;

public sealed class StudentFinanceLookupTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("a")]
    [InlineData(" a ")]
    public async Task Search_rejects_missing_or_short_input_before_accessing_the_store(string? search)
    {
        var store = new RecordingLookupStore();

        var error = await Assert.ThrowsAsync<StudentInputException>(() =>
            new SearchStudentFinanceLookupHandler(store).Handle(new(search), CancellationToken.None));

        Assert.Equal("search", error.Field);
        Assert.Null(store.LastSearch);
    }

    [Fact]
    public async Task Search_rejects_overlong_input_before_accessing_the_store()
    {
        var store = new RecordingLookupStore();

        var error = await Assert.ThrowsAsync<StudentInputException>(() =>
            new SearchStudentFinanceLookupHandler(store).Handle(new(new string('a', 101)), CancellationToken.None));

        Assert.Equal("search", error.Field);
        Assert.Null(store.LastSearch);
    }

    [Theory]
    [InlineData(" DEMO-ST-0001 ", "DEMO-ST-0001")]
    [InlineData(" aMiNa ", "aMiNa")]
    [InlineData("  %_!  ", "%_!")]
    public async Task Search_trims_but_preserves_full_student_numbers_and_literal_characters(string input, string expected)
    {
        var reference = new StudentFinanceReference(Guid.NewGuid(), "DEMO-ST-0001", "Amina Rahman", 14, Guid.NewGuid(), "Nursery Morning");
        var store = new RecordingLookupStore { SearchResult = [reference] };

        var result = await new SearchStudentFinanceLookupHandler(store).Handle(new(input), CancellationToken.None);

        Assert.Equal(expected, store.LastSearch);
        Assert.Same(reference, Assert.Single(result));
        Assert.Equal(14, result[0].ClassLevel);
    }

    [Fact]
    public async Task Get_passes_the_selected_identity_to_the_active_only_lookup()
    {
        var reference = new StudentFinanceReference(Guid.NewGuid(), "DEMO-ST-0001", "Amina Rahman", 9, null, null);
        var store = new RecordingLookupStore { GetResult = reference };

        var result = await new GetStudentFinanceLookupHandler(store).Handle(new(reference.Id), CancellationToken.None);

        Assert.Equal(reference.Id, store.LastId);
        Assert.Same(reference, result);
    }

    [Fact]
    public async Task Get_preserves_not_found_for_missing_or_inactive_students()
    {
        var result = await new GetStudentFinanceLookupHandler(new RecordingLookupStore())
            .Handle(new(Guid.NewGuid()), CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task Get_rejects_an_empty_identity()
    {
        var store = new RecordingLookupStore();

        var error = await Assert.ThrowsAsync<StudentInputException>(() =>
            new GetStudentFinanceLookupHandler(store).Handle(new(Guid.Empty), CancellationToken.None));

        Assert.Equal("id", error.Field);
        Assert.Null(store.LastId);
    }

    [Theory]
    [InlineData("DEMO-ST-0001", "%DEMO-ST-0001%")]
    [InlineData("%_!", "%!%!_!!%")]
    public void PostgreSql_search_is_literal_case_insensitive_bounded_and_omits_private_columns(string search, string expectedPattern)
    {
        // Translation needs no database connection. Inspect the exact query used by
        // production, protecting wildcard handling and the finance data boundary.
        using var db = new StudentsDbContext(new DbContextOptionsBuilder<StudentsDbContext>()
            .UseNpgsql("Host=localhost;Database=translation_only;Username=test;Password=test")
            .Options);
        var sql = new StudentStore(db).FinanceSearchQuery(search).ToQueryString();

        Assert.Contains(expectedPattern, sql);
        Assert.Contains("ILIKE", sql);
        Assert.Contains("ESCAPE '!'", sql);
        Assert.Contains("\"IsActive\"", sql);
        Assert.Contains("LIMIT", sql);
        Assert.Contains("='20'", sql.Replace(" ", string.Empty));
        Assert.Contains("ORDER BY", sql);
        Assert.DoesNotContain("GuardianPhone", sql);
        Assert.DoesNotContain("DeviceUserId", sql);
        Assert.DoesNotContain("StudentPhotos", sql);
    }

    private sealed class RecordingLookupStore : IStudentFinanceLookupStore
    {
        public string? LastSearch { get; private set; }
        public Guid? LastId { get; private set; }
        public IReadOnlyList<StudentFinanceReference> SearchResult { get; init; } = [];
        public StudentFinanceReference? GetResult { get; init; }

        public Task<IReadOnlyList<StudentFinanceReference>> SearchAsync(string search, CancellationToken ct = default)
        {
            LastSearch = search;
            return Task.FromResult(SearchResult);
        }

        public Task<StudentFinanceReference?> GetActiveAsync(Guid id, CancellationToken ct = default)
        {
            LastId = id;
            return Task.FromResult(GetResult);
        }
    }
}
