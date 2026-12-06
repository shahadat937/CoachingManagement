using Coaching.Students.Application.Features;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Students.Infrastructure.Persistence;

public sealed class WorkspaceSearchStore(StudentsDbContext db) : IWorkspaceSearchStore
{
    public async Task<IReadOnlyList<DirectorySearchMatch>> StudentsAsync(string search, int limit, Guid? studentId, CancellationToken ct) =>
        await StudentsQuery(search, limit, studentId).ToListAsync(ct);

    internal IQueryable<DirectorySearchMatch> StudentsQuery(string search, int limit, Guid? studentId = null)
    {
        var pattern = "%" + WorkspaceSearchInput.Literal(search) + "%";
        var exact = search.ToUpperInvariant();
        var students = db.Students.AsNoTracking();
        students = studentId is { } owner ? students.Where(student => student.Id == owner) : students.Where(student => student.IsActive);
        var kind = studentId.HasValue ? "own-student" : "student";
        return students.Where(student => EF.Functions.ILike(student.StudentNo, pattern, "!") || EF.Functions.ILike(student.FullName, pattern, "!"))
            .OrderByDescending(student => student.StudentNo.ToUpper() == exact)
            .ThenBy(student => student.FullName).ThenBy(student => student.StudentNo).ThenBy(student => student.Id)
            .Take(limit).Select(student => new DirectorySearchMatch(student.Id.ToString(), kind, student.FullName, student.StudentNo, student.ClassLevel));
    }
}

