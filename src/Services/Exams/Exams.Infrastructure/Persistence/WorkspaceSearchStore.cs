using Coaching.Exams.Application.Features;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Exams.Infrastructure;

public sealed class WorkspaceSearchStore(ExamsDbContext db) : IWorkspaceSearchStore
{
    public async Task<IReadOnlyList<DirectorySearchMatch>> ExamsAsync(string search, int limit, CancellationToken ct) =>
        await ExamsQuery(search, limit).ToListAsync(ct);
    internal IQueryable<DirectorySearchMatch> ExamsQuery(string search, int limit)
    {
        var pattern = "%" + WorkspaceSearchInput.Literal(search) + "%";
        var exact = search.ToUpperInvariant();
        return db.Exams.AsNoTracking()
            .Where(exam => EF.Functions.ILike(exam.Title, pattern, "!") || EF.Functions.ILike(exam.SubjectName, pattern, "!")
                || EF.Functions.ILike(exam.ClassName, pattern, "!") || (exam.BatchName != null && EF.Functions.ILike(exam.BatchName, pattern, "!")))
            .OrderByDescending(exam => exam.Title.ToUpper() == exact).ThenByDescending(exam => exam.ExamDate).ThenBy(exam => exam.Title).ThenBy(exam => exam.Id)
            .Take(limit).Select(exam => new DirectorySearchMatch(exam.Id.ToString(), "exam", exam.Title,
                exam.SubjectName + " · " + exam.ClassName, exam.ClassLevel));
    }
}

