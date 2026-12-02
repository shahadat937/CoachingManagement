using Coaching.Exams.Application;
using Coaching.Exams.Application.Features;
using Coaching.Exams.Domain;
using Xunit;

namespace Coaching.Exams.Tests;

public sealed class ExamWorkflowTests
{
    private static CreateExamCommand ValidCreate() => new("  Monthly   assessment  ", 13,
        Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 12, 10), 100m, 40m);

    [Fact]
    public async Task Creation_snapshots_the_verified_roster_and_custom_class_setup_in_one_save()
    {
        var store = new MemoryExamStore();
        var directory = new SetupDirectory();
        var command = ValidCreate();
        var result = await new CreateExamHandler(store, directory).Handle(command, default);

        Assert.Equal("Monthly assessment", result.Title);
        Assert.Equal(13, result.ClassLevel);
        Assert.Equal("Nursery", result.ClassName);
        Assert.Equal("Morning", result.BatchName);
        Assert.Equal("Early literacy", result.SubjectName);
        Assert.Equal(command.BatchId, result.BatchId);
        Assert.Equal(2, result.TotalStudents);
        Assert.Equal(0, result.MarkedCount);
        Assert.False(result.IsPublished);
        Assert.Equal(1, store.SaveCount);
        Assert.Single(store.Exams);
        Assert.All(store.Results, row => Assert.Equal(result.Id, row.ExamId));
        Assert.Equal(directory.Setup.Students.Select(student => student.StudentId), store.Results.Select(row => row.StudentId));
        Assert.Equal((command.ClassLevel, command.BatchId, command.SubjectId), directory.Request);
        directory.Setup = directory.Setup with { Students = [] };
        Assert.Equal(2, (await new GetExamRegisterHandler(store).Handle(new(result.Id), default)).Rows.Count);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("classLevel")]
    [InlineData("batchId")]
    [InlineData("subjectId")]
    [InlineData("examDate")]
    [InlineData("totalMarks")]
    [InlineData("passMarks")]
    public async Task Creation_rejects_invalid_input_before_contacting_dependencies(string field)
    {
        var command = field switch
        {
            "title" => ValidCreate() with { Title = "  " },
            "classLevel" => ValidCreate() with { ClassLevel = 0 },
            "batchId" => ValidCreate() with { BatchId = Guid.Empty },
            "subjectId" => ValidCreate() with { SubjectId = Guid.Empty },
            "examDate" => ValidCreate() with { ExamDate = default },
            "totalMarks" => ValidCreate() with { TotalMarks = 0 },
            _ => ValidCreate() with { PassMarks = 101 },
        };
        var store = new MemoryExamStore();
        var directory = new SetupDirectory();
        var error = await Assert.ThrowsAsync<ExamInputException>(() => new CreateExamHandler(store, directory).Handle(command, default));
        Assert.Equal(field, error.Field);
        Assert.Equal(0, directory.CallCount);
        Assert.Empty(store.Exams);
        Assert.Equal(0, store.SaveCount);
    }

    [Theory]
    [InlineData(100.001, 40)]
    [InlineData(100, 40.001)]
    [InlineData(100, -1)]
    [InlineData(100001, 40)]
    public async Task Creation_rejects_mark_precision_and_bounds(decimal total, decimal pass)
    {
        await Assert.ThrowsAsync<ExamInputException>(() => new CreateExamHandler(new MemoryExamStore(), new SetupDirectory())
            .Handle(ValidCreate() with { TotalMarks = total, PassMarks = pass }, default));
    }

    [Fact]
    public async Task Empty_roster_rejects_exam_creation_without_persisting_an_unusable_exam()
    {
        var store = new MemoryExamStore();
        var directory = new SetupDirectory();
        directory.Setup = directory.Setup with { Students = [] };
        var error = await Assert.ThrowsAsync<ExamInputException>(() => new CreateExamHandler(store, directory).Handle(ValidCreate(), default));
        Assert.Equal("batchId", error.Field);
        Assert.Empty(store.Exams);
        Assert.Empty(store.Results);
        Assert.Equal(0, store.SaveCount);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("emptyId")]
    [InlineData("emptyNumber")]
    [InlineData("emptyName")]
    [InlineData("tooMany")]
    public async Task Unverifiable_roster_is_rejected_before_any_entities_are_added(string issue)
    {
        var store = new MemoryExamStore();
        var directory = new SetupDirectory();
        var student = directory.Setup.Students[0];
        IReadOnlyList<ExamStudent> students = issue switch
        {
            "duplicate" => [student, student],
            "emptyId" => [student with { StudentId = Guid.Empty }],
            "emptyNumber" => [student with { StudentNo = " " }],
            "emptyName" => [student with { FullName = "" }],
            _ => Enumerable.Range(1, 5001).Select(index => new ExamStudent(Guid.NewGuid(), $"ST-{index}", "Learner")).ToArray(),
        };
        directory.Setup = directory.Setup with { Students = students };
        await Assert.ThrowsAsync<ExamDependencyException>(() => new CreateExamHandler(store, directory).Handle(ValidCreate(), default));
        Assert.Empty(store.Exams);
        Assert.Empty(store.Results);
        Assert.Equal(0, store.SaveCount);
    }

    [Fact]
    public async Task Marks_support_zero_absent_pass_fail_percentages_and_competition_ranks()
    {
        var store = ReadyStore(6);
        var exam = store.Exams[0];
        var rows = store.Results;
        var marks = new[]
        {
            new ExamMark(rows[0].StudentId, 80m, false),
            new ExamMark(rows[1].StudentId, 80m, false),
            new ExamMark(rows[2].StudentId, 40m, false),
            new ExamMark(rows[3].StudentId, 0m, false),
            new ExamMark(rows[4].StudentId, null, true),
        };
        var report = await new SaveExamMarksHandler(store).Handle(new(exam.Id, marks), default);

        Assert.Equal(1, store.SaveCount);
        Assert.Equal(1, exam.Revision);
        Assert.Equal(5, report.Summary.MarkedCount);
        Assert.Equal(1, report.Summary.PendingCount);
        Assert.Equal(1, report.Summary.AbsentCount);
        Assert.Equal(3, report.Summary.PassedCount);
        Assert.Equal(1, report.Summary.FailedCount);
        Assert.Equal(50m, report.Summary.AverageScore);
        Assert.Equal(80m, report.Summary.HighestScore);
        var zero = Assert.Single(report.Rows, row => row.StudentId == rows[3].StudentId);
        Assert.Equal(0m, zero.Score);
        Assert.Equal(0m, zero.Percentage);
        Assert.Equal("Fail", zero.Result);
        Assert.Equal(4, zero.Rank);
        Assert.Equal(1, Assert.Single(report.Rows, row => row.StudentId == rows[0].StudentId).Rank);
        Assert.Equal(1, Assert.Single(report.Rows, row => row.StudentId == rows[1].StudentId).Rank);
        Assert.Equal(3, Assert.Single(report.Rows, row => row.StudentId == rows[2].StudentId).Rank);
        Assert.All(report.Rows.Where(row => row.Result is "Absent" or "Unmarked"), row => Assert.Null(row.Rank));
        Assert.All(rows.Take(5), row => Assert.NotNull(row.MarkedAt));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(10.001)]
    public async Task Every_mark_is_validated_before_any_result_is_changed(decimal badScore)
    {
        var store = ReadyStore(2);
        var error = await Assert.ThrowsAsync<ExamInputException>(() => new SaveExamMarksHandler(store).Handle(
            new(store.Exams[0].Id, [new(store.Results[0].StudentId, 50, false), new(store.Results[1].StudentId, badScore, false)]), default));
        Assert.Equal("score", error.Field);
        Assert.All(store.Results, row => Assert.Null(row.Score));
        Assert.All(store.Results, row => Assert.Null(row.MarkedAt));
        Assert.Equal(0, store.Exams[0].Revision);
        Assert.Equal(0, store.SaveCount);
    }

    [Fact]
    public async Task Duplicate_unknown_and_absent_with_score_submissions_are_rejected_atomically()
    {
        var store = ReadyStore(2);
        var examId = store.Exams[0].Id;
        var id = store.Results[0].StudentId;
        var handler = new SaveExamMarksHandler(store);
        await Assert.ThrowsAsync<ExamInputException>(() => handler.Handle(new(examId, [new(id, 40, false), new(id, 50, false)]), default));
        await Assert.ThrowsAsync<ExamInputException>(() => handler.Handle(new(examId, [new(id, 40, false), new(Guid.NewGuid(), 50, false)]), default));
        await Assert.ThrowsAsync<ExamInputException>(() => handler.Handle(new(examId, [new(id, 40, true)]), default));
        await Assert.ThrowsAsync<ExamInputException>(() => handler.Handle(new(examId, []), default));
        await Assert.ThrowsAsync<ExamInputException>(() => handler.Handle(new(examId, [null!]), default));
        Assert.All(store.Results, row => Assert.Null(row.Score));
        Assert.Equal(0, store.SaveCount);
    }

    [Fact]
    public async Task Null_score_and_not_absent_clears_a_saved_result()
    {
        var store = ReadyStore(1);
        var row = store.Results[0];
        row.Score = 78;
        row.MarkedAt = DateTimeOffset.UtcNow;
        var report = await new SaveExamMarksHandler(store).Handle(new(store.Exams[0].Id, [new(row.StudentId, null, false)]), default);
        Assert.Equal("Unmarked", Assert.Single(report.Rows).Result);
        Assert.Equal(0, report.Summary.MarkedCount);
        Assert.Null(row.MarkedAt);
    }

    [Fact]
    public async Task Publication_requires_a_nonempty_fully_marked_roster_and_reopening_unlocks_marks()
    {
        var empty = ReadyStore(0);
        await Assert.ThrowsAsync<ExamConflictException>(() => new PublishExamHandler(empty).Handle(new(empty.Exams[0].Id), default));
        var store = ReadyStore(2);
        var exam = store.Exams[0];
        await Assert.ThrowsAsync<ExamConflictException>(() => new PublishExamHandler(store).Handle(new(exam.Id), default));
        Assert.False(exam.IsPublished);
        await new SaveExamMarksHandler(store).Handle(new(exam.Id,
            [new(store.Results[0].StudentId, 55, false), new(store.Results[1].StudentId, null, true)]), default);
        var published = await new PublishExamHandler(store).Handle(new(exam.Id), default);
        Assert.True(published.Exam.IsPublished);
        Assert.NotNull(published.Exam.PublishedAt);
        await Assert.ThrowsAsync<ExamConflictException>(() => new SaveExamMarksHandler(store).Handle(
            new(exam.Id, [new(store.Results[0].StudentId, 99, false)]), default));
        Assert.Equal(55m, store.Results[0].Score);
        var saveCount = store.SaveCount;
        await new PublishExamHandler(store).Handle(new(exam.Id), default);
        Assert.Equal(saveCount, store.SaveCount);

        var reopened = await new ReopenExamHandler(store).Handle(new(exam.Id), default);
        Assert.False(reopened.Exam.IsPublished);
        Assert.Null(reopened.Exam.PublishedAt);
        var corrected = await new SaveExamMarksHandler(store).Handle(new(exam.Id, [new(store.Results[0].StudentId, 99, false)]), default);
        Assert.Equal(99m, Assert.Single(corrected.Rows, row => row.StudentId == store.Results[0].StudentId).Score);
    }

    [Fact]
    public async Task Listing_uses_class_batch_filters_and_returns_live_marked_counts()
    {
        var store = ReadyStore(2);
        var exam = store.Exams[0];
        exam.ClassLevel = 13;
        exam.BatchId = Guid.NewGuid();
        store.Results[0].IsAbsent = true;
        store.Exams.Add(new Exam { ClassLevel = 8, BatchId = Guid.NewGuid(), Title = "Other" });
        var result = Assert.Single(await new ListExamsHandler(store).Handle(new(13, exam.BatchId), default));
        Assert.Equal(exam.Id, result.Id);
        Assert.Equal(2, result.TotalStudents);
        Assert.Equal(1, result.MarkedCount);
    }

    [Fact]
    public async Task Legacy_exams_remain_readable_with_a_safe_empty_register()
    {
        var store = new MemoryExamStore();
        var legacy = new Exam { Title = "Legacy assessment", ClassLevel = 8, TotalMarks = 100 };
        store.Exams.Add(legacy);
        var report = await new GetExamRegisterHandler(store).Handle(new(legacy.Id), default);
        Assert.Equal("Class 8", report.Exam.ClassName);
        Assert.Equal("Subject", report.Exam.SubjectName);
        Assert.Null(report.Exam.BatchId);
        Assert.Empty(report.Rows);
        Assert.Equal(0, report.Summary.TotalStudents);
        Assert.Null(report.Summary.AverageScore);
        Assert.Null(report.Summary.HighestScore);
    }

    [Fact]
    public async Task Missing_or_empty_exam_ids_produce_domain_errors()
    {
        var handler = new GetExamRegisterHandler(new MemoryExamStore());
        await Assert.ThrowsAsync<ExamInputException>(() => handler.Handle(new(Guid.Empty), default));
        await Assert.ThrowsAsync<ExamNotFoundException>(() => handler.Handle(new(Guid.NewGuid()), default));
    }

    private static MemoryExamStore ReadyStore(int candidateCount)
    {
        var store = new MemoryExamStore();
        var exam = new Exam
        {
            Title = "Monthly assessment", ClassLevel = 13, ClassName = "Nursery", BatchId = Guid.NewGuid(),
            BatchName = "Morning", SubjectId = Guid.NewGuid(), SubjectName = "Early literacy",
            ExamDate = new DateOnly(2026, 12, 10), TotalMarks = 100, PassMarks = 40,
        };
        store.Exams.Add(exam);
        store.Results.AddRange(Enumerable.Range(1, candidateCount).Select(index => new ExamResult
        {
            ExamId = exam.Id, StudentId = Guid.NewGuid(), StudentNo = $"ST-{index:D3}", FullName = $"Learner {index:D3}",
        }));
        return store;
    }

    private sealed class SetupDirectory : IExamSetupDirectory
    {
        public ExamSetup Setup { get; set; } = new("Nursery", "Morning", "Early literacy",
            [new(Guid.NewGuid(), "NUR-001", "Amina Rahman"), new(Guid.NewGuid(), "NUR-002", "Hasan Ahmed")]);
        public int CallCount { get; private set; }
        public (int ClassLevel, Guid BatchId, Guid SubjectId)? Request { get; private set; }
        public Task<ExamSetup> GetSetupAsync(int classLevel, Guid batchId, Guid subjectId, CancellationToken ct)
        {
            CallCount++;
            Request = (classLevel, batchId, subjectId);
            return Task.FromResult(Setup);
        }
    }

    private sealed class MemoryExamStore : IExamStore
    {
        public List<Exam> Exams { get; } = [];
        public List<ExamResult> Results { get; } = [];
        public int SaveCount { get; private set; }
        public Task<IReadOnlyList<Exam>> ListAsync(int? classLevel, Guid? batchId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Exam>>(Exams.Where(exam => (classLevel is null || exam.ClassLevel == classLevel)
                && (batchId is null || exam.BatchId == batchId)).ToArray());
        public Task<IReadOnlyDictionary<Guid, ExamCandidateCounts>> CountCandidatesAsync(IReadOnlyCollection<Guid> examIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, ExamCandidateCounts>>(Results.Where(row => examIds.Contains(row.ExamId))
                .GroupBy(row => row.ExamId).ToDictionary(group => group.Key,
                    group => new ExamCandidateCounts(group.Count(), group.Count(row => row.Score is not null || row.IsAbsent))));
        public Task<Exam?> GetAsync(Guid examId, CancellationToken ct = default) => Task.FromResult(Exams.FirstOrDefault(exam => exam.Id == examId));
        public Task<Exam?> GetForUpdateAsync(Guid examId, CancellationToken ct = default) => GetAsync(examId, ct);
        public Task<IReadOnlyList<ExamResult>> ResultsAsync(Guid examId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ExamResult>>(Results.Where(row => row.ExamId == examId).ToArray());
        public Task<IReadOnlyList<ExamResult>> ResultsForUpdateAsync(Guid examId, CancellationToken ct = default) => ResultsAsync(examId, ct);
        public Task AddExamAsync(Exam exam, CancellationToken ct = default) { Exams.Add(exam); return Task.CompletedTask; }
        public Task AddResultsAsync(IReadOnlyCollection<ExamResult> results, CancellationToken ct = default) { Results.AddRange(results); return Task.CompletedTask; }
        public Task<int> SaveChangesAsync(CancellationToken ct = default) { SaveCount++; return Task.FromResult(1); }
    }
}
