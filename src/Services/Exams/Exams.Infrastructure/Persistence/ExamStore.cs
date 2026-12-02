using Coaching.Exams.Application;
using Coaching.Exams.Application.Features;
using Coaching.Exams.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coaching.Exams.Infrastructure;

public sealed class ExamStore(ExamsDbContext db) : IExamStore
{
    public async Task<IReadOnlyList<Exam>> ListAsync(int? classLevel, Guid? batchId, CancellationToken ct = default) =>
        await db.Exams.AsNoTracking()
            .Where(exam => classLevel == null || exam.ClassLevel == classLevel)
            .Where(exam => batchId == null || exam.BatchId == batchId)
            .OrderByDescending(exam => exam.ExamDate).ThenByDescending(exam => exam.CreatedAt).ThenBy(exam => exam.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, ExamCandidateCounts>> CountCandidatesAsync(
        IReadOnlyCollection<Guid> examIds, CancellationToken ct = default)
    {
        if (examIds.Count == 0) return new Dictionary<Guid, ExamCandidateCounts>();
        var ids = examIds.ToArray();
        var counts = await db.ExamResults.AsNoTracking().Where(result => ids.Contains(result.ExamId))
            .GroupBy(result => result.ExamId)
            .Select(group => new { ExamId = group.Key, Total = group.Count(), Marked = group.Count(result => result.IsAbsent || result.Score != null) })
            .ToListAsync(ct);
        return counts.ToDictionary(count => count.ExamId, count => new ExamCandidateCounts(count.Total, count.Marked));
    }

    public Task<Exam?> GetAsync(Guid examId, CancellationToken ct = default) =>
        db.Exams.AsNoTracking().FirstOrDefaultAsync(exam => exam.Id == examId, ct);
    public Task<Exam?> GetForUpdateAsync(Guid examId, CancellationToken ct = default) =>
        db.Exams.FirstOrDefaultAsync(exam => exam.Id == examId, ct);
    public async Task<IReadOnlyList<ExamResult>> ResultsAsync(Guid examId, CancellationToken ct = default) =>
        await db.ExamResults.AsNoTracking().Where(result => result.ExamId == examId).ToListAsync(ct);
    public async Task<IReadOnlyList<ExamResult>> ResultsForUpdateAsync(Guid examId, CancellationToken ct = default) =>
        await db.ExamResults.Where(result => result.ExamId == examId).ToListAsync(ct);
    public async Task AddExamAsync(Exam exam, CancellationToken ct = default) => await db.Exams.AddAsync(exam, ct);
    public Task AddResultsAsync(IReadOnlyCollection<ExamResult> results, CancellationToken ct = default) => db.ExamResults.AddRangeAsync(results, ct);

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        try { return await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new ExamConflictException("This exam was changed by another request. Reload the register and try again.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new ExamConflictException("A result for this student already exists. Reload the register and try again.");
        }
    }
}
