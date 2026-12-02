using Coaching.Academic.Domain;
using MediatR;

namespace Coaching.Academic.Application.Features;

public sealed record AcademicClassResponse(int ClassLevel, int SubjectCount, int BatchCount, string Name);

public sealed record SubjectResponse(Guid Id, string Name, string Code, int ClassLevel)
{
    public static SubjectResponse From(Subject subject) => new(subject.Id, subject.Name, subject.Code, subject.ClassLevel);
}

public sealed record AcademicBatchResponse(
    Guid Id,
    string Name,
    string? Code,
    int ClassLevel,
    Guid? CoordinatorUserId,
    string? CoordinatorName)
{
    public static AcademicBatchResponse From(AcademicBatch batch) => new(
        batch.Id,
        batch.Name,
        batch.Code,
        batch.ClassLevel,
        batch.CoordinatorUserId,
        batch.CoordinatorName);
}

public sealed record AcademicSetupResponse(
    IReadOnlyList<SubjectResponse> Subjects,
    IReadOnlyList<AcademicBatchResponse> Batches);

public sealed class AcademicInputException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public sealed class AcademicConflictException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public sealed record ListAcademicClassesQuery : IRequest<IReadOnlyList<AcademicClassResponse>>;

public sealed class ListAcademicClassesHandler(IAcademicStore store)
    : IRequestHandler<ListAcademicClassesQuery, IReadOnlyList<AcademicClassResponse>>
{
    public async Task<IReadOnlyList<AcademicClassResponse>> Handle(ListAcademicClassesQuery query, CancellationToken ct)
    {
        var classes = await store.ListClassesAsync(ct);
        var subjectCounts = await store.CountSubjectsByClassLevelAsync(ct);
        var batchCounts = await store.CountBatchesByClassLevelAsync(ct);

        return classes
            .OrderBy(academicClass => academicClass.ClassLevel)
            .Select(academicClass => new AcademicClassResponse(
                academicClass.ClassLevel,
                subjectCounts.GetValueOrDefault(academicClass.ClassLevel),
                batchCounts.GetValueOrDefault(academicClass.ClassLevel),
                academicClass.Name))
            .ToArray();
    }
}

public sealed record CreateAcademicClassCommand(int? ClassLevel = null, string? Name = null) : IRequest<AcademicClassResponse>;

public sealed class CreateAcademicClassHandler(IAcademicStore store)
    : IRequestHandler<CreateAcademicClassCommand, AcademicClassResponse>
{
    public async Task<AcademicClassResponse> Handle(CreateAcademicClassCommand command, CancellationToken ct)
    {
        if (command.ClassLevel is not null)
        {
            if (command.ClassLevel is < 1 or > 12)
                throw new AcademicInputException("classLevel", "Numbered class levels must be between 1 and 12. Use a class name to create another class.");
            if (await store.FindClassByLevelAsync(command.ClassLevel.Value, ct) is not null)
                throw new AcademicConflictException("classLevel", "This class level already exists.");
        }

        var name = AcademicInput.NormalizeClassName(command.Name
            ?? (command.ClassLevel is not null ? $"Class {command.ClassLevel}" : null));
        if (await store.FindClassByNameAsync(name, ct) is not null)
            throw new AcademicConflictException("name", "A class with this name already exists.");

        var classLevel = command.ClassLevel ?? await store.NextCustomClassLevelAsync(ct);

        await store.AddClassAsync(new AcademicClass { ClassLevel = classLevel, Name = name }, ct);
        await store.SaveChangesAsync(ct);
        return new AcademicClassResponse(classLevel, 0, 0, name);
    }
}

public sealed record ListSubjectsQuery(int? ClassLevel = null) : IRequest<IReadOnlyList<SubjectResponse>>;

public sealed class ListSubjectsHandler(IAcademicStore store)
    : IRequestHandler<ListSubjectsQuery, IReadOnlyList<SubjectResponse>>
{
    public async Task<IReadOnlyList<SubjectResponse>> Handle(ListSubjectsQuery query, CancellationToken ct)
    {
        AcademicInput.ValidateClassLevel(query.ClassLevel);
        var subjects = await store.ListSubjectsAsync(query.ClassLevel, ct);
        return subjects.Select(SubjectResponse.From).ToArray();
    }
}

public sealed record CreateSubjectCommand(int ClassLevel, string? Name, string? Code) : IRequest<SubjectResponse>;

public sealed class CreateSubjectHandler(IAcademicStore store) : IRequestHandler<CreateSubjectCommand, SubjectResponse>
{
    public async Task<SubjectResponse> Handle(CreateSubjectCommand command, CancellationToken ct)
    {
        var input = AcademicInput.ValidateSubject(command.ClassLevel, command.Name, command.Code);
        if (await store.FindSubjectByClassLevelAndCodeAsync(input.ClassLevel, input.Code, ct) is not null)
            throw new AcademicConflictException("code", "A subject with this code already exists for the selected class.");
        if (await store.FindSubjectByClassLevelAndNameAsync(input.ClassLevel, input.Name, ct) is not null)
            throw new AcademicConflictException("name", "A subject with this name already exists for the selected class.");

        await AcademicClassSetup.EnsureExistsAsync(store, input.ClassLevel, ct);
        var subject = new Subject { ClassLevel = input.ClassLevel, Name = input.Name, Code = input.Code };
        await store.AddSubjectAsync(subject, ct);
        await store.SaveChangesAsync(ct);
        return SubjectResponse.From(subject);
    }
}

public sealed record ListBatchesQuery(int? ClassLevel = null) : IRequest<IReadOnlyList<AcademicBatchResponse>>;

public sealed class ListBatchesHandler(IAcademicStore store)
    : IRequestHandler<ListBatchesQuery, IReadOnlyList<AcademicBatchResponse>>
{
    public async Task<IReadOnlyList<AcademicBatchResponse>> Handle(ListBatchesQuery query, CancellationToken ct)
    {
        AcademicInput.ValidateClassLevel(query.ClassLevel);
        var batches = await store.ListBatchesAsync(query.ClassLevel, ct);
        return batches.Select(AcademicBatchResponse.From).ToArray();
    }
}

public sealed record CreateBatchCommand(int ClassLevel, string? Name, string? Code) : IRequest<AcademicBatchResponse>;

public sealed class CreateBatchHandler(IAcademicStore store) : IRequestHandler<CreateBatchCommand, AcademicBatchResponse>
{
    public async Task<AcademicBatchResponse> Handle(CreateBatchCommand command, CancellationToken ct)
    {
        var input = AcademicInput.ValidateBatch(command.ClassLevel, command.Name, command.Code);
        if (await store.FindBatchByClassLevelAndNameAsync(input.ClassLevel, input.Name, ct) is not null)
            throw new AcademicConflictException("name", "A batch with this name already exists for the selected class.");
        if (input.Code is not null && await store.FindBatchByClassLevelAndCodeAsync(input.ClassLevel, input.Code, ct) is not null)
            throw new AcademicConflictException("code", "A batch with this code already exists for the selected class.");

        await AcademicClassSetup.EnsureExistsAsync(store, input.ClassLevel, ct);
        var batch = new AcademicBatch { ClassLevel = input.ClassLevel, Name = input.Name, Code = input.Code };
        await store.AddBatchAsync(batch, ct);
        await store.SaveChangesAsync(ct);
        return AcademicBatchResponse.From(batch);
    }
}

public sealed record AssignBatchCoordinatorCommand(
    Guid BatchId,
    Guid? CoordinatorUserId,
    string? CoordinatorName) : IRequest<AcademicBatchResponse>;

public sealed class AssignBatchCoordinatorHandler(IAcademicStore store)
    : IRequestHandler<AssignBatchCoordinatorCommand, AcademicBatchResponse>
{
    public async Task<AcademicBatchResponse> Handle(AssignBatchCoordinatorCommand command, CancellationToken ct)
    {
        if (command.BatchId == Guid.Empty)
            throw new AcademicInputException("batchId", "Batch is required.");

        var coordinator = AcademicInput.ValidateCoordinator(command.CoordinatorUserId, command.CoordinatorName);
        var batch = await store.FindBatchByIdAsync(command.BatchId, ct)
            ?? throw new AcademicNotFoundException("Batch was not found.");

        batch.SetCoordinator(coordinator.CoordinatorUserId, coordinator.CoordinatorName);
        await store.SaveChangesAsync(ct);
        return AcademicBatchResponse.From(batch);
    }
}

/// <summary>
/// Saves all of the class setup changes from one screen submission. Validation and
/// duplicate checks run before any entity is added, then EF Core persists the
/// complete set in one SaveChanges call.
/// </summary>
public sealed record SaveAcademicSetupCommand(
    int ClassLevel,
    IReadOnlyList<AcademicSetupSubjectInput>? Subjects,
    IReadOnlyList<AcademicSetupBatchInput>? Batches) : IRequest<AcademicSetupResponse>;

public sealed record AcademicSetupSubjectInput(string? Name, string? Code);
public sealed record AcademicSetupBatchInput(string? Name, string? Code);

public sealed class SaveAcademicSetupHandler(IAcademicStore store)
    : IRequestHandler<SaveAcademicSetupCommand, AcademicSetupResponse>
{
    public async Task<AcademicSetupResponse> Handle(SaveAcademicSetupCommand command, CancellationToken ct)
    {
        AcademicInput.ValidateClassLevel(command.ClassLevel);

        var subjects = (command.Subjects ?? [])
            .Select(item => AcademicInput.ValidateSubject(command.ClassLevel, item.Name, item.Code))
            .ToArray();
        var batches = (command.Batches ?? [])
            .Select(item => AcademicInput.ValidateBatch(command.ClassLevel, item.Name, item.Code))
            .ToArray();

        if (subjects.Length == 0 && batches.Length == 0)
            throw new AcademicInputException("setup", "Add at least one subject or batch before saving.");

        ValidateUniqueSubjects(subjects);
        ValidateUniqueBatches(batches);

        var existingSubjects = await store.ListSubjectsAsync(command.ClassLevel, ct);
        var existingBatches = await store.ListBatchesAsync(command.ClassLevel, ct);
        ValidateExistingSubjects(subjects, existingSubjects);
        ValidateExistingBatches(batches, existingBatches);

        await AcademicClassSetup.EnsureExistsAsync(store, command.ClassLevel, ct);
        var subjectEntities = subjects
            .Select(input => new Subject { ClassLevel = input.ClassLevel, Name = input.Name, Code = input.Code })
            .ToArray();
        var batchEntities = batches
            .Select(input => new AcademicBatch { ClassLevel = input.ClassLevel, Name = input.Name, Code = input.Code })
            .ToArray();

        foreach (var subject in subjectEntities)
            await store.AddSubjectAsync(subject, ct);
        foreach (var batch in batchEntities)
            await store.AddBatchAsync(batch, ct);

        await store.SaveChangesAsync(ct);
        return new AcademicSetupResponse(
            subjectEntities.Select(SubjectResponse.From).ToArray(),
            batchEntities.Select(AcademicBatchResponse.From).ToArray());
    }

    private static void ValidateUniqueSubjects(IEnumerable<ValidatedSubjectInput> subjects)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var subject in subjects)
        {
            if (!names.Add(subject.Name))
                throw new AcademicConflictException("subjects", "Each subject name can be added only once for the selected class.");
            if (!codes.Add(subject.Code))
                throw new AcademicConflictException("subjects", "Each subject code can be added only once for the selected class.");
        }
    }

    private static void ValidateUniqueBatches(IEnumerable<ValidatedBatchInput> batches)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var batch in batches)
        {
            if (!names.Add(batch.Name))
                throw new AcademicConflictException("batches", "Each batch name can be added only once for the selected class.");
            if (batch.Code is not null && !codes.Add(batch.Code))
                throw new AcademicConflictException("batches", "Each batch code can be added only once for the selected class.");
        }
    }

    private static void ValidateExistingSubjects(
        IEnumerable<ValidatedSubjectInput> subjects,
        IReadOnlyList<Subject> existingSubjects)
    {
        var names = existingSubjects.Select(subject => subject.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var codes = existingSubjects.Select(subject => subject.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var subject in subjects)
        {
            if (names.Contains(subject.Name))
                throw new AcademicConflictException("subjects", "A subject with this name already exists for the selected class.");
            if (codes.Contains(subject.Code))
                throw new AcademicConflictException("subjects", "A subject with this code already exists for the selected class.");
        }
    }

    private static void ValidateExistingBatches(
        IEnumerable<ValidatedBatchInput> batches,
        IReadOnlyList<AcademicBatch> existingBatches)
    {
        var names = existingBatches.Select(batch => batch.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var codes = existingBatches
            .Where(batch => batch.Code is not null)
            .Select(batch => batch.Code!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var batch in batches)
        {
            if (names.Contains(batch.Name))
                throw new AcademicConflictException("batches", "A batch with this name already exists for the selected class.");
            if (batch.Code is not null && codes.Contains(batch.Code))
                throw new AcademicConflictException("batches", "A batch with this code already exists for the selected class.");
        }
    }
}

internal static class AcademicClassSetup
{
    public static async Task EnsureExistsAsync(IAcademicStore store, int classLevel, CancellationToken ct)
    {
        // Existing subject/batch setup flows can still create their class in the
        // same unit of work, while standalone empty classes remain configurable.
        if (await store.FindClassByLevelAsync(classLevel, ct) is null)
            await store.AddClassAsync(new AcademicClass { ClassLevel = classLevel, Name = $"Class {classLevel}" }, ct);
    }
}

public sealed record ValidatedSubjectInput(int ClassLevel, string Name, string Code);
public sealed record ValidatedBatchInput(int ClassLevel, string Name, string? Code);
public sealed record ValidatedCoordinatorAssignment(Guid? CoordinatorUserId, string? CoordinatorName);

public static class AcademicInput
{
    public static void ValidateClassLevel(int? classLevel)
    {
        if (classLevel is < 1)
            throw new AcademicInputException("classLevel", "Select a valid class level.");
    }

    public static string NormalizeClassName(string? name) =>
        NormalizeRequired(name, "name", "Class name", 100);

    public static ValidatedSubjectInput ValidateSubject(int classLevel, string? name, string? code) => new(
        ValidateRequiredClassLevel(classLevel),
        NormalizeRequired(name, "name", "Subject name", 120),
        NormalizeCode(code, "code", "Subject code", required: true)!);

    public static ValidatedBatchInput ValidateBatch(int classLevel, string? name, string? code) => new(
        ValidateRequiredClassLevel(classLevel),
        NormalizeRequired(name, "name", "Batch name", 100),
        NormalizeCode(code, "code", "Batch code", required: false));

    public static ValidatedCoordinatorAssignment ValidateCoordinator(Guid? coordinatorUserId, string? coordinatorName)
    {
        if (coordinatorUserId is null && coordinatorName is null)
            return new ValidatedCoordinatorAssignment(null, null);

        if (coordinatorUserId is null || coordinatorUserId == Guid.Empty)
            throw new AcademicInputException("coordinatorUserId", "A coordinator user ID is required.");

        var normalizedName = CollapseWhitespace(coordinatorName);
        if (string.IsNullOrEmpty(normalizedName))
            throw new AcademicInputException("coordinatorName", "Coordinator name is required.");
        if (normalizedName.Length > 200)
            throw new AcademicInputException("coordinatorName", "Coordinator name must be 200 characters or fewer.");

        return new ValidatedCoordinatorAssignment(coordinatorUserId, normalizedName);
    }

    private static int ValidateRequiredClassLevel(int classLevel)
    {
        ValidateClassLevel(classLevel);
        return classLevel;
    }

    private static string NormalizeRequired(string? value, string field, string displayName, int maximumLength)
    {
        var normalized = CollapseWhitespace(value);
        if (string.IsNullOrEmpty(normalized))
            throw new AcademicInputException(field, $"{displayName} is required.");
        if (normalized.Length > maximumLength)
            throw new AcademicInputException(field, $"{displayName} must be {maximumLength} characters or fewer.");
        return normalized;
    }

    private static string? NormalizeCode(string? value, string field, string displayName, bool required)
    {
        var normalized = CollapseWhitespace(value)?.ToUpperInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            if (required)
                throw new AcademicInputException(field, $"{displayName} is required.");
            return null;
        }

        if (normalized.Length > 32)
            throw new AcademicInputException(field, $"{displayName} must be 32 characters or fewer.");
        if (!normalized.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
            throw new AcademicInputException(field, $"{displayName} can use only letters, numbers, hyphens, and underscores.");

        return normalized;
    }

    private static string? CollapseWhitespace(string? value)
    {
        var parts = value?.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts is { Length: > 0 } ? string.Join(' ', parts) : null;
    }
}
