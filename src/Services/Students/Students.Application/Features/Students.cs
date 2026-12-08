using Coaching.BuildingBlocks.Contracts;
using Coaching.Students.Domain;
using MediatR;

namespace Coaching.Students.Application.Features;

public sealed record StudentResponse(
    Guid Id,
    DateTimeOffset CreatedAt,
    string StudentNo,
    string FullName,
    int ClassLevel,
    string GuardianPhone,
    string? DeviceUserId,
    bool IsActive,
    DateTimeOffset? DeactivatedAt,
    bool HasPhoto,
    DateTimeOffset? PhotoUpdatedAt,
    Guid? BatchId,
    string? BatchName,
    string? FullNameBangla = null,
    string? EducationSession = null,
    string? PresentAddress = null,
    string? PermanentAddress = null)
{
    public static StudentResponse From(Student student, StudentPhotoMetadata? photo = null) => new(
        student.Id,
        student.CreatedAt,
        student.StudentNo,
        student.FullName,
        student.ClassLevel,
        student.GuardianPhone,
        student.DeviceUserId,
        student.IsActive,
        student.DeactivatedAt,
        photo is not null,
        photo?.UpdatedAt,
        student.BatchId,
        student.BatchName,
        student.FullNameBangla,
        student.EducationSession,
        student.PresentAddress,
        student.PermanentAddress);
}

public sealed class StudentInputException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

public class StudentConflictException : Exception
{
    public StudentConflictException(string field, string message) : base(message) => Field = field;
    public StudentConflictException(string field, string message, Exception innerException) : base(message, innerException) => Field = field;

    public string Field { get; }
}

public sealed record StudentPageResponse(
    IReadOnlyList<StudentResponse> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages);

public record ListStudentsQuery(bool IsActive = true, int Page = 1, int PageSize = 10) : IRequest<StudentPageResponse>;

public class ListStudentsHandler(IStudentStore store) : IRequestHandler<ListStudentsQuery, StudentPageResponse>
{
    public async Task<StudentPageResponse> Handle(ListStudentsQuery query, CancellationToken ct)
    {
        if (query.Page < 1)
            throw new StudentInputException("page", "Page must be at least 1.");

        if (query.PageSize is < 1 or > 100)
            throw new StudentInputException("pageSize", "Page size must be between 1 and 100.");

        var totalCount = await store.CountAsync(query.IsActive, ct);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)query.PageSize));
        var page = Math.Min(query.Page, totalPages);
        var students = await store.ListPageAsync(query.IsActive, (page - 1) * query.PageSize, query.PageSize, ct);
        var photos = await store.ListPhotoMetadataAsync(students.Select(student => student.Id).ToArray(), ct);
        var items = students.Select(student =>
        {
            photos.TryGetValue(student.Id, out var photo);
            return StudentResponse.From(student, photo);
        }).ToList();

        return new StudentPageResponse(items, totalCount, page, query.PageSize, totalPages);
    }
}

/// <summary>
/// A minimal learner identity snapshot for class/batch workflows in other services.
/// Contact details, device identifiers, and photos stay in the Students service.
/// </summary>
public sealed record StudentRosterResponse(Guid StudentId, string StudentNo, string FullName);

public sealed record GetStudentRosterQuery(int ClassLevel, Guid BatchId) : IRequest<IReadOnlyList<StudentRosterResponse>>;

public sealed class GetStudentRosterHandler(IStudentStore store)
    : IRequestHandler<GetStudentRosterQuery, IReadOnlyList<StudentRosterResponse>>
{
    public async Task<IReadOnlyList<StudentRosterResponse>> Handle(GetStudentRosterQuery query, CancellationToken ct)
    {
        if (query.ClassLevel < 1)
            throw new StudentInputException("classLevel", "Select a valid class level.");
        if (query.BatchId == Guid.Empty)
            throw new StudentInputException("batchId", "Select a valid batch.");

        var students = await store.ListRosterAsync(query.ClassLevel, query.BatchId, ct);
        return students.Select(student => new StudentRosterResponse(student.Id, student.StudentNo, student.FullName)).ToArray();
    }
}

public record GetStudentQuery(Guid Id) : IRequest<StudentResponse?>;

public class GetStudentHandler(IStudentStore store) : IRequestHandler<GetStudentQuery, StudentResponse?>
{
    public async Task<StudentResponse?> Handle(GetStudentQuery query, CancellationToken ct)
    {
        var student = await store.GetByIdAsync(query.Id, ct);
        if (student is null)
            return null;

        return StudentResponse.From(student, await store.GetPhotoMetadataAsync(query.Id, ct));
    }
}

public record UploadStudentPhotoCommand(Guid StudentId, string? DeclaredContentType, byte[] Content) : IRequest<StudentPhotoMetadata?>;

public class UploadStudentPhotoHandler(IStudentStore store) : IRequestHandler<UploadStudentPhotoCommand, StudentPhotoMetadata?>
{
    public async Task<StudentPhotoMetadata?> Handle(UploadStudentPhotoCommand command, CancellationToken ct)
    {
        var upload = StudentPhotoUploadValidation.Validate(command.DeclaredContentType, command.Content);
        if (await store.GetByIdAsync(command.StudentId, ct) is null)
            return null;

        var now = DateTimeOffset.UtcNow;
        var photo = await store.GetPhotoForUpdateAsync(command.StudentId, ct);
        if (photo is null)
        {
            photo = new StudentPhoto
            {
                StudentId = command.StudentId,
                Content = upload.Content,
                ContentType = upload.ContentType,
                SizeBytes = upload.Content.LongLength,
                UpdatedAt = now,
            };
            await store.AddPhotoAsync(photo, ct);
        }
        else
        {
            photo.Content = upload.Content;
            photo.ContentType = upload.ContentType;
            photo.SizeBytes = upload.Content.LongLength;
            photo.UpdatedAt = now;
        }

        await store.SaveChangesAsync(ct);
        return new StudentPhotoMetadata(photo.ContentType, photo.SizeBytes, photo.UpdatedAt);
    }
}

public record GetStudentPhotoQuery(Guid StudentId) : IRequest<StudentPhotoContent?>;

public class GetStudentPhotoHandler(IStudentStore store) : IRequestHandler<GetStudentPhotoQuery, StudentPhotoContent?>
{
    public async Task<StudentPhotoContent?> Handle(GetStudentPhotoQuery query, CancellationToken ct)
    {
        var photo = await store.GetPhotoAsync(query.StudentId, ct);
        return photo is null
            ? null
            : new StudentPhotoContent(
                photo.Content,
                new StudentPhotoMetadata(photo.ContentType, photo.SizeBytes, photo.UpdatedAt));
    }
}

public record CreateStudentCommand(
    string? StudentNo,
    string? FullName,
    int ClassLevel,
    string? GuardianPhone,
    string? DeviceUserId,
    Guid? BatchId = null,
    string? BatchName = null,
    string? FullNameBangla = null,
    string? EducationSession = null,
    string? PresentAddress = null,
    string? PermanentAddress = null) : IRequest<StudentResponse>;

public class CreateStudentHandler(IStudentStore store, IStudentEventOutbox outbox) : IRequestHandler<CreateStudentCommand, StudentResponse>
{
    public async Task<StudentResponse> Handle(CreateStudentCommand command, CancellationToken ct)
    {
        var input = StudentInputValidation.Validate(
            command.StudentNo,
            command.FullName,
            command.ClassLevel,
            command.GuardianPhone,
            command.DeviceUserId,
            command.BatchId,
            command.BatchName,
            command.FullNameBangla,
            command.EducationSession,
            command.PresentAddress,
            command.PermanentAddress);

        if (await store.FindByStudentNoAsync(input.StudentNo, ct) is not null)
            throw new StudentConflictException("studentNo", "A student with this student number already exists.");

        if (input.DeviceUserId is not null && await store.FindByDeviceUserIdAsync(input.DeviceUserId, ct) is not null)
            throw new StudentConflictException("deviceUserId", "This device user ID is already assigned to another student.");

        var student = new Student
        {
            StudentNo = input.StudentNo,
            FullName = input.FullName,
            FullNameBangla = input.FullNameBangla,
            EducationSession = input.EducationSession,
            PresentAddress = input.PresentAddress,
            PermanentAddress = input.PermanentAddress,
            ClassLevel = input.ClassLevel,
            GuardianPhone = input.GuardianPhone,
            DeviceUserId = input.DeviceUserId,
            BatchId = input.BatchId,
            BatchName = input.BatchName,
        };

        await store.AddAsync(student, ct);
        await outbox.EnqueueAsync(new StudentEnrolled(
            student.Id,
            student.FullName,
            student.ClassLevel,
            student.DeviceUserId,
            student.GuardianPhone,
            student.IsActive,
            student.BatchId,
            student.BatchName,
            student.StudentNo), ct);
        await store.SaveChangesAsync(ct);
        return StudentResponse.From(student);
    }
}

public record UpdateStudentCommand(
    Guid Id,
    string? StudentNo,
    string? FullName,
    int ClassLevel,
    string? GuardianPhone,
    string? DeviceUserId,
    Guid? BatchId = null,
    string? BatchName = null,
    string? FullNameBangla = null,
    string? EducationSession = null,
    string? PresentAddress = null,
    string? PermanentAddress = null) : IRequest<StudentResponse?>;

public class UpdateStudentHandler(IStudentStore store, IStudentEventOutbox outbox) : IRequestHandler<UpdateStudentCommand, StudentResponse?>
{
    public async Task<StudentResponse?> Handle(UpdateStudentCommand command, CancellationToken ct)
    {
        var input = StudentInputValidation.Validate(
            command.StudentNo,
            command.FullName,
            command.ClassLevel,
            command.GuardianPhone,
            command.DeviceUserId,
            command.BatchId,
            command.BatchName,
            command.FullNameBangla,
            command.EducationSession,
            command.PresentAddress,
            command.PermanentAddress);

        var student = await store.GetByIdForUpdateAsync(command.Id, ct);
        if (student is null)
            return null;

        var studentNoOwner = await store.FindByStudentNoAsync(input.StudentNo, ct);
        if (studentNoOwner is not null && studentNoOwner.Id != student.Id)
            throw new StudentConflictException("studentNo", "A student with this student number already exists.");

        if (input.DeviceUserId is not null)
        {
            var deviceUserIdOwner = await store.FindByDeviceUserIdAsync(input.DeviceUserId, ct);
            if (deviceUserIdOwner is not null && deviceUserIdOwner.Id != student.Id)
            {
                throw new StudentConflictException("deviceUserId", "This device user ID is already assigned to another student.");
            }
        }

        student.StudentNo = input.StudentNo;
        student.FullName = input.FullName;
        student.FullNameBangla = input.FullNameBangla;
        student.EducationSession = input.EducationSession;
        student.PresentAddress = input.PresentAddress;
        student.PermanentAddress = input.PermanentAddress;
        student.ClassLevel = input.ClassLevel;
        student.GuardianPhone = input.GuardianPhone;
        student.DeviceUserId = input.DeviceUserId;
        student.BatchId = input.BatchId;
        student.BatchName = input.BatchName;

        await outbox.EnqueueAsync(new StudentEnrolled(
            student.Id,
            student.FullName,
            student.ClassLevel,
            student.DeviceUserId,
            student.GuardianPhone,
            student.IsActive,
            student.BatchId,
            student.BatchName,
            student.StudentNo), ct);
        await store.SaveChangesAsync(ct);

        return StudentResponse.From(student, await store.GetPhotoMetadataAsync(student.Id, ct));
    }
}

public sealed record DeactivateStudentResult(bool WasDeactivated);

public record DeactivateStudentCommand(Guid Id) : IRequest<DeactivateStudentResult?>;

public class DeactivateStudentHandler(IStudentStore store, IStudentEventOutbox outbox)
    : IRequestHandler<DeactivateStudentCommand, DeactivateStudentResult?>
{
    public async Task<DeactivateStudentResult?> Handle(DeactivateStudentCommand command, CancellationToken ct)
    {
        var student = await store.GetByIdForUpdateAsync(command.Id, ct);
        if (student is null)
            return null;

        if (!student.IsActive)
            return new DeactivateStudentResult(false);

        student.IsActive = false;
        student.DeactivatedAt = DateTimeOffset.UtcNow;

        await outbox.EnqueueAsync(new StudentEnrolled(
            student.Id,
            student.FullName,
            student.ClassLevel,
            student.DeviceUserId,
            student.GuardianPhone,
            student.IsActive,
            student.BatchId,
            student.BatchName,
            student.StudentNo), ct);
        await store.SaveChangesAsync(ct);

        return new DeactivateStudentResult(true);
    }
}

public sealed record ActivateStudentResult(bool WasActivated);

public record ActivateStudentCommand(Guid Id) : IRequest<ActivateStudentResult?>;

public class ActivateStudentHandler(IStudentStore store, IStudentEventOutbox outbox)
    : IRequestHandler<ActivateStudentCommand, ActivateStudentResult?>
{
    public async Task<ActivateStudentResult?> Handle(ActivateStudentCommand command, CancellationToken ct)
    {
        var student = await store.GetByIdForUpdateAsync(command.Id, ct);
        if (student is null)
            return null;

        if (student.IsActive)
            return new ActivateStudentResult(false);

        student.IsActive = true;
        student.DeactivatedAt = null;

        await outbox.EnqueueAsync(new StudentEnrolled(
            student.Id,
            student.FullName,
            student.ClassLevel,
            student.DeviceUserId,
            student.GuardianPhone,
            student.IsActive,
            student.BatchId,
            student.BatchName,
            student.StudentNo), ct);
        await store.SaveChangesAsync(ct);

        return new ActivateStudentResult(true);
    }
}

internal sealed record ValidatedStudentInput(
    string StudentNo,
    string FullName,
    int ClassLevel,
    string GuardianPhone,
    string? DeviceUserId,
    Guid? BatchId,
    string? BatchName,
    string? FullNameBangla,
    string? EducationSession,
    string? PresentAddress,
    string? PermanentAddress);

internal static class StudentInputValidation
{
    public static ValidatedStudentInput Validate(
        string? studentNo,
        string? fullName,
        int classLevel,
        string? guardianPhone,
        string? deviceUserId,
        Guid? batchId = null,
        string? batchName = null,
        string? fullNameBangla = null,
        string? educationSession = null,
        string? presentAddress = null,
        string? permanentAddress = null)
    {
        var normalizedStudentNo = NormalizeStudentNo(studentNo);
        var normalizedFullName = NormalizeRequired(fullName, "fullName", "Full name", 256);
        var normalizedGuardianPhone = NormalizeGuardianPhone(guardianPhone);
        var normalizedDeviceUserId = NormalizeOptional(deviceUserId, "deviceUserId", "Device user ID", 128);
        var batch = NormalizeBatch(batchId, batchName);

        if (classLevel < 1)
            throw new StudentInputException("classLevel", "Select a valid class level.");

        return new ValidatedStudentInput(
            normalizedStudentNo,
            normalizedFullName,
            classLevel,
            normalizedGuardianPhone,
            normalizedDeviceUserId,
            batch.BatchId,
            batch.BatchName,
            NormalizeOptional(fullNameBangla, "fullNameBangla", "Student name in Bangla", 256),
            NormalizeOptional(educationSession, "educationSession", "Education session", 64),
            NormalizeOptional(presentAddress, "presentAddress", "Present address", 1000),
            NormalizeOptional(permanentAddress, "permanentAddress", "Permanent address", 1000));
    }

    private static string NormalizeStudentNo(string? value) =>
        NormalizeRequired(value, "studentNo", "Student number", 64).ToUpperInvariant();

    private static string NormalizeGuardianPhone(string? value)
    {
        var phone = NormalizeRequired(value, "guardianPhone", "Guardian phone", 64);
        if (phone.Count(char.IsDigit) < 6 || phone.Any(character =>
                !char.IsDigit(character) && character is not '+' and not '-' and not ' ' and not '(' and not ')'))
        {
            throw new StudentInputException("guardianPhone", "Enter a valid guardian phone number.");
        }

        return phone;
    }

    private static string NormalizeRequired(string? value, string field, string displayName, int maximumLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
            throw new StudentInputException(field, $"{displayName} is required.");

        if (normalized.Length > maximumLength)
            throw new StudentInputException(field, $"{displayName} must be {maximumLength} characters or fewer.");

        return normalized;
    }

    private static string? NormalizeOptional(string? value, string field, string displayName, int maximumLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
            return null;

        if (normalized.Length > maximumLength)
            throw new StudentInputException(field, $"{displayName} must be {maximumLength} characters or fewer.");

        return normalized;
    }

    private static ValidatedBatchAssignment NormalizeBatch(Guid? batchId, string? batchName)
    {
        if (batchId is null)
        {
            if (!string.IsNullOrWhiteSpace(batchName))
                throw new StudentInputException("batchId", "Batch ID is required when a batch name is supplied.");

            return new ValidatedBatchAssignment(null, null);
        }

        if (batchId == Guid.Empty)
            throw new StudentInputException("batchId", "Batch is invalid.");

        return new ValidatedBatchAssignment(
            batchId,
            NormalizeRequired(batchName, "batchName", "Batch name", 100));
    }

    private sealed record ValidatedBatchAssignment(Guid? BatchId, string? BatchName);
}
