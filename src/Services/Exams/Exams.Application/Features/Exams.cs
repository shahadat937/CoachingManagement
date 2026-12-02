using Coaching.Exams.Domain;
using MediatR;

namespace Coaching.Exams.Application.Features;

public sealed class ExamInputException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}
public sealed class ExamNotFoundException(string message) : Exception(message);
public sealed class ExamConflictException(string message) : Exception(message);
public sealed class ExamDependencyException(string message) : Exception(message);

public sealed record ExamSummary(
    Guid Id, string Title, int ClassLevel, string ClassName, Guid? BatchId, string? BatchName,
    Guid SubjectId, string SubjectName, DateOnly ExamDate, decimal TotalMarks, decimal PassMarks,
    bool IsPublished, DateTimeOffset? PublishedAt, DateTimeOffset CreatedAt, int TotalStudents, int MarkedCount);
public sealed record ExamResultRow(
    Guid StudentId, string StudentNo, string FullName, decimal? Score, bool IsAbsent,
    decimal? Percentage, string Result, int? Rank, DateTimeOffset? MarkedAt);
public sealed record ExamResultSummary(
    int TotalStudents, int MarkedCount, int PendingCount, int AbsentCount, int PassedCount,
    int FailedCount, decimal? AverageScore, decimal? HighestScore);
public sealed record ExamRegister(ExamSummary Exam, IReadOnlyList<ExamResultRow> Rows, ExamResultSummary Summary);

public sealed record ListExamsQuery(int? ClassLevel = null, Guid? BatchId = null) : IRequest<IReadOnlyList<ExamSummary>>;
public sealed class ListExamsHandler(IExamStore store) : IRequestHandler<ListExamsQuery, IReadOnlyList<ExamSummary>>
{
    public async Task<IReadOnlyList<ExamSummary>> Handle(ListExamsQuery query, CancellationToken ct)
    {
        if (query.ClassLevel is <= 0)
            throw new ExamInputException("classLevel", "Select a valid class.");
        if (query.BatchId == Guid.Empty)
            throw new ExamInputException("batchId", "Select a valid batch.");
        var exams = await store.ListAsync(query.ClassLevel, query.BatchId, ct);
        var counts = await store.CountCandidatesAsync(exams.Select(exam => exam.Id).ToArray(), ct);
        return exams.Select(exam => ExamReports.Summary(exam,
            counts.GetValueOrDefault(exam.Id) ?? new ExamCandidateCounts(0, 0))).ToArray();
    }
}

public sealed record CreateExamCommand(
    string? Title, int ClassLevel, Guid BatchId, Guid SubjectId, DateOnly ExamDate,
    decimal TotalMarks, decimal PassMarks) : IRequest<ExamSummary>;
public sealed class CreateExamHandler(IExamStore store, IExamSetupDirectory directory)
    : IRequestHandler<CreateExamCommand, ExamSummary>
{
    public async Task<ExamSummary> Handle(CreateExamCommand command, CancellationToken ct)
    {
        var title = ExamInput.ValidateCreate(command);
        var setup = await directory.GetSetupAsync(command.ClassLevel, command.BatchId, command.SubjectId, ct);
        if (setup is null || setup.Students is null)
            throw new ExamDependencyException("The exam setup could not be verified. Reload and try again.");
        if (setup.Students.Count == 0)
            throw new ExamInputException("batchId", "This batch has no active students. Enroll students before scheduling an exam.");
        if (setup.Students.Count > 5000 || setup.Students.Any(student => student is null || student.StudentId == Guid.Empty
                || string.IsNullOrWhiteSpace(student.StudentNo) || student.StudentNo.Length > 64
                || string.IsNullOrWhiteSpace(student.FullName) || student.FullName.Length > 256)
            || setup.Students.Select(student => student.StudentId).Distinct().Count() != setup.Students.Count)
            throw new ExamDependencyException("The student roster could not be verified. Reload and try again.");
        if (string.IsNullOrWhiteSpace(setup.ClassName) || setup.ClassName.Length > 100
            || string.IsNullOrWhiteSpace(setup.BatchName) || setup.BatchName.Length > 100
            || string.IsNullOrWhiteSpace(setup.SubjectName) || setup.SubjectName.Length > 120)
            throw new ExamDependencyException("The academic setup could not be verified. Reload and try again.");

        var exam = new Exam
        {
            Title = title, ClassLevel = command.ClassLevel, ClassName = setup.ClassName,
            BatchId = command.BatchId, BatchName = setup.BatchName,
            SubjectId = command.SubjectId, SubjectName = setup.SubjectName,
            ExamDate = command.ExamDate, TotalMarks = command.TotalMarks, PassMarks = command.PassMarks,
        };
        var candidates = setup.Students.Select(student => new ExamResult
        {
            ExamId = exam.Id, StudentId = student.StudentId,
            StudentNo = student.StudentNo, FullName = student.FullName,
        }).ToArray();
        await store.AddExamAsync(exam, ct);
        await store.AddResultsAsync(candidates, ct);
        await store.SaveChangesAsync(ct);
        return ExamReports.Summary(exam, new ExamCandidateCounts(candidates.Length, 0));
    }
}

public sealed record GetExamRegisterQuery(Guid ExamId) : IRequest<ExamRegister>;
public sealed class GetExamRegisterHandler(IExamStore store) : IRequestHandler<GetExamRegisterQuery, ExamRegister>
{
    public async Task<ExamRegister> Handle(GetExamRegisterQuery query, CancellationToken ct)
    {
        ExamInput.RequireExamId(query.ExamId);
        var exam = await store.GetAsync(query.ExamId, ct) ?? throw new ExamNotFoundException("Exam was not found.");
        return ExamReports.Register(exam, await store.ResultsAsync(exam.Id, ct));
    }
}

public sealed record ExamMark(Guid StudentId, decimal? Score, bool IsAbsent);
public sealed record SaveExamMarksCommand(Guid ExamId, IReadOnlyList<ExamMark>? Marks) : IRequest<ExamRegister>;
public sealed class SaveExamMarksHandler(IExamStore store) : IRequestHandler<SaveExamMarksCommand, ExamRegister>
{
    public async Task<ExamRegister> Handle(SaveExamMarksCommand command, CancellationToken ct)
    {
        ExamInput.RequireExamId(command.ExamId);
        if (command.Marks is null || command.Marks.Count == 0)
            throw new ExamInputException("marks", "Enter at least one result before saving.");
        if (command.Marks.Any(mark => mark is null))
            throw new ExamInputException("marks", "Every result row must contain a student and mark values.");
        if (command.Marks.Count > 5000)
            throw new ExamInputException("marks", "Save at most 5000 results at a time.");
        if (command.Marks.Select(mark => mark.StudentId).Distinct().Count() != command.Marks.Count)
            throw new ExamInputException("marks", "Each student can appear only once in a submission.");
        var exam = await store.GetForUpdateAsync(command.ExamId, ct) ?? throw new ExamNotFoundException("Exam was not found.");
        if (exam.IsPublished)
            throw new ExamConflictException("This exam is published. Reopen it before changing results.");
        var results = await store.ResultsForUpdateAsync(exam.Id, ct);
        var byStudent = results.ToDictionary(result => result.StudentId);
        foreach (var mark in command.Marks)
        {
            if (mark.StudentId == Guid.Empty || !byStudent.ContainsKey(mark.StudentId))
                throw new ExamInputException("studentId", "A student is not enrolled in this exam's roster.");
            if (mark.IsAbsent && mark.Score is not null)
                throw new ExamInputException("score", "An absent student cannot have a score.");
            if (mark.Score is { } score && (score < 0 || score > exam.TotalMarks || !ExamInput.HasTwoDecimalPlaces(score)))
                throw new ExamInputException("score", "Scores must be between zero and the total marks, with at most two decimal places.");
        }

        // Validate the complete submission before mutating any tracked entity.
        var now = DateTimeOffset.UtcNow;
        foreach (var mark in command.Marks)
        {
            var result = byStudent[mark.StudentId];
            result.Score = mark.Score;
            result.IsAbsent = mark.IsAbsent;
            result.MarkedAt = mark.Score is not null || mark.IsAbsent ? now : null;
        }
        // The exam revision prevents simultaneous publish/reopen/save requests
        // from silently overwriting one another in EF's atomic transaction.
        exam.Revision++;
        await store.SaveChangesAsync(ct);
        return ExamReports.Register(exam, results);
    }
}

public sealed record PublishExamCommand(Guid ExamId) : IRequest<ExamRegister>;
public sealed class PublishExamHandler(IExamStore store) : IRequestHandler<PublishExamCommand, ExamRegister>
{
    public async Task<ExamRegister> Handle(PublishExamCommand command, CancellationToken ct)
    {
        ExamInput.RequireExamId(command.ExamId);
        var exam = await store.GetForUpdateAsync(command.ExamId, ct) ?? throw new ExamNotFoundException("Exam was not found.");
        var results = await store.ResultsAsync(exam.Id, ct);
        if (exam.IsPublished)
            return ExamReports.Register(exam, results);
        if (results.Count == 0 || results.Any(result => result.Score is null && !result.IsAbsent))
            throw new ExamConflictException("Enter a score or mark absent for every student before publishing.");
        exam.IsPublished = true;
        exam.PublishedAt = DateTimeOffset.UtcNow;
        exam.Revision++;
        await store.SaveChangesAsync(ct);
        return ExamReports.Register(exam, results);
    }
}

public sealed record ReopenExamCommand(Guid ExamId) : IRequest<ExamRegister>;
public sealed class ReopenExamHandler(IExamStore store) : IRequestHandler<ReopenExamCommand, ExamRegister>
{
    public async Task<ExamRegister> Handle(ReopenExamCommand command, CancellationToken ct)
    {
        ExamInput.RequireExamId(command.ExamId);
        var exam = await store.GetForUpdateAsync(command.ExamId, ct) ?? throw new ExamNotFoundException("Exam was not found.");
        if (exam.IsPublished)
        {
            exam.IsPublished = false;
            exam.PublishedAt = null;
            exam.Revision++;
            await store.SaveChangesAsync(ct);
        }
        return ExamReports.Register(exam, await store.ResultsAsync(exam.Id, ct));
    }
}

internal static class ExamInput
{
    public static void RequireExamId(Guid examId)
    {
        if (examId == Guid.Empty)
            throw new ExamInputException("examId", "Select an exam.");
    }

    public static string ValidateCreate(CreateExamCommand command)
    {
        var title = string.Join(' ', (command.Title ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (title.Length is < 2 or > 200)
            throw new ExamInputException("title", "Exam title must be between 2 and 200 characters.");
        if (command.ClassLevel < 1)
            throw new ExamInputException("classLevel", "Select a valid class.");
        if (command.BatchId == Guid.Empty)
            throw new ExamInputException("batchId", "Select a batch.");
        if (command.SubjectId == Guid.Empty)
            throw new ExamInputException("subjectId", "Select a subject.");
        if (command.ExamDate.Year is < 2000 or > 2100)
            throw new ExamInputException("examDate", "Exam date must be between 2000 and 2100.");
        if (command.TotalMarks is <= 0 or > 100000 || !HasTwoDecimalPlaces(command.TotalMarks))
            throw new ExamInputException("totalMarks", "Total marks must be greater than zero and at most 100000, with at most two decimal places.");
        if (command.PassMarks < 0 || command.PassMarks > command.TotalMarks || !HasTwoDecimalPlaces(command.PassMarks))
            throw new ExamInputException("passMarks", "Pass marks must be between zero and the total marks, with at most two decimal places.");
        return title;
    }

    public static bool HasTwoDecimalPlaces(decimal value) => decimal.Round(value, 2) == value;
}

internal static class ExamReports
{
    public static ExamSummary Summary(Exam exam, ExamCandidateCounts counts) => new(
        exam.Id, string.IsNullOrWhiteSpace(exam.Title) ? "Untitled exam" : exam.Title,
        exam.ClassLevel, string.IsNullOrWhiteSpace(exam.ClassName) ? $"Class {exam.ClassLevel}" : exam.ClassName,
        exam.BatchId, exam.BatchName, exam.SubjectId,
        string.IsNullOrWhiteSpace(exam.SubjectName) ? "Subject" : exam.SubjectName,
        exam.ExamDate, exam.TotalMarks, exam.PassMarks, exam.IsPublished, exam.PublishedAt,
        exam.CreatedAt, counts.TotalStudents, counts.MarkedCount);

    public static ExamRegister Register(Exam exam, IReadOnlyList<ExamResult> results)
    {
        var scores = results.Where(result => !result.IsAbsent && result.Score is not null).Select(result => result.Score!.Value).ToArray();
        var rows = results.OrderBy(result => result.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(result => result.StudentNo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(result => result.StudentId)
            .Select(result => new ExamResultRow(
                result.StudentId, result.StudentNo, result.FullName, result.Score, result.IsAbsent,
                result.Score is { } score && !result.IsAbsent && exam.TotalMarks > 0
                    ? decimal.Round(score * 100m / exam.TotalMarks, 2, MidpointRounding.AwayFromZero) : null,
                result.IsAbsent ? "Absent" : result.Score is null ? "Unmarked" : result.Score >= exam.PassMarks ? "Pass" : "Fail",
                result.Score is { } rankedScore && !result.IsAbsent ? scores.Count(score => score > rankedScore) + 1 : null,
                result.MarkedAt)).ToArray();
        var pending = rows.Count(row => row.Result == "Unmarked");
        var marked = rows.Length - pending;
        var summary = new ExamResultSummary(
            rows.Length, marked, pending, rows.Count(row => row.Result == "Absent"),
            rows.Count(row => row.Result == "Pass"), rows.Count(row => row.Result == "Fail"),
            scores.Length == 0 ? null : decimal.Round(scores.Average(), 2, MidpointRounding.AwayFromZero),
            scores.Length == 0 ? null : scores.Max());
        return new ExamRegister(Summary(exam, new ExamCandidateCounts(rows.Length, marked)), rows, summary);
    }
}
