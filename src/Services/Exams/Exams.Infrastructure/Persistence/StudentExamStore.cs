using System.Data;
using Coaching.Exams.Application.Features;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Exams.Infrastructure;

public sealed class StudentExamStore(ExamsDbContext db) : IStudentExamStore
{
    public IQueryable<OwnExamRecord> OwnedPublishedResultsQuery(Guid studentId, int year)
    {
        var fromDate = new DateOnly(year, 1, 1); var until = fromDate.AddYears(1);
        return from result in db.ExamResults.AsNoTracking()
               join exam in db.Exams.AsNoTracking() on result.ExamId equals exam.Id
               where result.StudentId == studentId && exam.IsPublished && exam.ExamDate >= fromDate && exam.ExamDate < until
               select new OwnExamRecord
               {
                   ExamId = exam.Id, Title = exam.Title, ExamDate = exam.ExamDate, ClassLevel = exam.ClassLevel,
                   ClassName = exam.ClassName, BatchName = exam.BatchName, SubjectName = exam.SubjectName,
                   TotalMarks = exam.TotalMarks, PassMarks = exam.PassMarks, Score = result.Score,
                   IsAbsent = result.IsAbsent, PublishedAt = exam.PublishedAt,
               };
    }

    public async Task<OwnExamPageData> ListAsync(Guid studentId, int year, int page, int pageSize, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var query = OwnedPublishedResultsQuery(studentId, year);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(row => row.ExamDate).ThenBy(row => row.ExamId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        await transaction.CommitAsync(ct);
        return new(rows, count);
    }
}
