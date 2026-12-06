using Coaching.Academic.Application.Features;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Academic.Infrastructure;

public sealed class WorkspaceSearchStore(AcademicDbContext db) : IWorkspaceSearchStore
{
    public async Task<IReadOnlyList<DirectorySearchMatch>> AcademicsAsync(string search, int limit, CancellationToken ct)
    {
        // The context is scoped; run its three bounded reads sequentially.
        var matches = new List<DirectorySearchMatch>();
        matches.AddRange(await ClassesQuery(search, limit).ToListAsync(ct));
        matches.AddRange(await BatchesQuery(search, limit).ToListAsync(ct));
        matches.AddRange(await SubjectsQuery(search, limit).ToListAsync(ct));
        return matches.OrderByDescending(item => string.Equals(item.Title, search, StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.Subtitle, search, StringComparison.OrdinalIgnoreCase))
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Type, StringComparer.Ordinal)
            .ThenBy(item => item.Id, StringComparer.Ordinal).Take(limit).ToArray();
    }
    internal IQueryable<DirectorySearchMatch> ClassesQuery(string search, int limit)
    {
        var pattern = "%" + WorkspaceSearchInput.Literal(search) + "%";
        var numeric = int.TryParse(search, out var level) ? level : -1;
        return db.AcademicClasses.AsNoTracking()
            .Where(item => EF.Functions.ILike(item.Name, pattern, "!") || item.ClassLevel == numeric)
            .OrderByDescending(item => item.ClassLevel == numeric).ThenBy(item => item.Name).ThenBy(item => item.ClassLevel).Take(limit)
            .Select(item => new DirectorySearchMatch(item.ClassLevel.ToString(), "class", item.Name, item.ClassLevel.ToString(), item.ClassLevel));
    }
    internal IQueryable<DirectorySearchMatch> BatchesQuery(string search, int limit)
    {
        var pattern = "%" + WorkspaceSearchInput.Literal(search) + "%";
        var exact = search.ToUpperInvariant();
        return db.AcademicBatches.AsNoTracking()
            .Where(item => EF.Functions.ILike(item.Name, pattern, "!") || (item.Code != null && EF.Functions.ILike(item.Code, pattern, "!")))
            .OrderByDescending(item => item.Code != null && item.Code.ToUpper() == exact).ThenBy(item => item.Name).ThenBy(item => item.Id).Take(limit)
            .Select(item => new DirectorySearchMatch(item.Id.ToString(), "batch", item.Name, item.Code, item.ClassLevel));
    }
    internal IQueryable<DirectorySearchMatch> SubjectsQuery(string search, int limit)
    {
        var pattern = "%" + WorkspaceSearchInput.Literal(search) + "%";
        var exact = search.ToUpperInvariant();
        return db.Subjects.AsNoTracking()
            .Where(item => EF.Functions.ILike(item.Name, pattern, "!") || EF.Functions.ILike(item.Code, pattern, "!"))
            .OrderByDescending(item => item.Code.ToUpper() == exact).ThenBy(item => item.Name).ThenBy(item => item.Id).Take(limit)
            .Select(item => new DirectorySearchMatch(item.Id.ToString(), "subject", item.Name, item.Code, item.ClassLevel));
    }
}

