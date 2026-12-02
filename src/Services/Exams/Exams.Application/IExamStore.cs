using Coaching.Exams.Domain;

namespace Coaching.Exams.Application;

public interface IExamStore
{
    Task<IReadOnlyList<Exam>> ListAsync(int? classLevel, Guid? batchId, CancellationToken ct = default);
    Task<IReadOnlyDictionary<Guid, ExamCandidateCounts>> CountCandidatesAsync(IReadOnlyCollection<Guid> examIds, CancellationToken ct = default);
    Task<Exam?> GetAsync(Guid examId, CancellationToken ct = default);
    Task<Exam?> GetForUpdateAsync(Guid examId, CancellationToken ct = default);
    Task<IReadOnlyList<ExamResult>> ResultsAsync(Guid examId, CancellationToken ct = default);
    Task<IReadOnlyList<ExamResult>> ResultsForUpdateAsync(Guid examId, CancellationToken ct = default);
    Task AddExamAsync(Exam exam, CancellationToken ct = default);
    Task AddResultsAsync(IReadOnlyCollection<ExamResult> results, CancellationToken ct = default);
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public sealed record ExamCandidateCounts(int TotalStudents, int MarkedCount);

/// <summary>Reads authoritative Academic setup and the active Students roster.</summary>
public interface IExamSetupDirectory
{
    Task<ExamSetup> GetSetupAsync(int classLevel, Guid batchId, Guid subjectId, CancellationToken ct);
}

public sealed record ExamSetup(string ClassName, string BatchName, string SubjectName, IReadOnlyList<ExamStudent> Students);
public sealed record ExamStudent(Guid StudentId, string StudentNo, string FullName);
