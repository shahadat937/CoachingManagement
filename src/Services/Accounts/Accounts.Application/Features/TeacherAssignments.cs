using Coaching.Accounts.Domain;
using MediatR;

namespace Coaching.Accounts.Application.Features;

public sealed record TeacherAssignmentBatch(Guid Id, string Name);
public sealed record TeacherAssignmentClass(int ClassLevel, string ClassName, IReadOnlyList<TeacherAssignmentBatch> Batches);
public sealed record TeacherAssignments(StaffDto Staff, IReadOnlyList<TeacherAssignmentClass> Assignments);
public sealed record TeacherAssignmentInput(int ClassLevel, IReadOnlyList<Guid>? BatchIds);

public sealed record GetTeachingOptionsQuery : IRequest<TeachingOptions>;
public sealed class GetTeachingOptionsHandler(ITeacherAcademicDirectory directory) : IRequestHandler<GetTeachingOptionsQuery, TeachingOptions>
{
    public async Task<TeachingOptions> Handle(GetTeachingOptionsQuery query, CancellationToken ct) =>
        TeacherAssignmentReports.ValidateOptions(await directory.GetOptionsAsync(ct));
}

public sealed record GetTeacherAssignmentsQuery(Guid StaffId) : IRequest<TeacherAssignments>;
public sealed class GetTeacherAssignmentsHandler(ITeacherAssignmentStore assignments)
    : IRequestHandler<GetTeacherAssignmentsQuery, TeacherAssignments>
{
    public async Task<TeacherAssignments> Handle(GetTeacherAssignmentsQuery query, CancellationToken ct)
    {
        StaffInput.Id(query.StaffId, "staffId");
        var data = await assignments.ReadAsync(query.StaffId, ct)
            ?? throw new FinanceNotFoundException("Staff member was not found.");
        TeacherAssignmentReports.RequireTeacher(data.Staff);
        return TeacherAssignmentReports.Result(data);
    }
}

public sealed record SaveTeacherAssignmentsCommand(Guid StaffId, int Revision, IReadOnlyList<TeacherAssignmentInput>? Assignments)
    : IRequest<TeacherAssignments>;
public sealed class SaveTeacherAssignmentsHandler(IStaffStore staffStore, ITeacherAssignmentStore assignmentStore,
    ITeacherAcademicDirectory directory) : IRequestHandler<SaveTeacherAssignmentsCommand, TeacherAssignments>
{
    public async Task<TeacherAssignments> Handle(SaveTeacherAssignmentsCommand command, CancellationToken ct)
    {
        StaffInput.Id(command.StaffId, "staffId");
        var inputs = command.Assignments;
        if (inputs is null || inputs.Count > 100 || inputs.Any(item => item is null || item.ClassLevel <= 0 || item.BatchIds is null))
            throw new FinanceInputException("assignments", "Choose at most 100 valid class levels with batch selections.");
        if (inputs.Select(item => item.ClassLevel).Distinct().Count() != inputs.Count)
            throw new FinanceInputException("assignments", "Each class level can be assigned only once.");
        if (inputs.Sum(item => (long)item.BatchIds!.Count) > 500)
            throw new FinanceInputException("assignments", "Select at most 500 batches in total.");
        foreach (var input in inputs)
        {
            var selectedBatches = input.BatchIds!;
            if (selectedBatches.Any(id => id == Guid.Empty) || selectedBatches.Distinct().Count() != selectedBatches.Count)
                throw new FinanceInputException("batchIds", "Each batch must be valid and selected only once per class.");
        }

        var staff = await staffStore.GetStaffForUpdateAsync(command.StaffId, ct)
            ?? throw new FinanceNotFoundException("Staff member was not found.");
        TeacherAssignmentReports.RequireTeacher(staff);
        StaffInput.Revision(staff.Revision, command.Revision);
        if (!staff.IsActive) throw new FinanceConflictException("Reactivate this teacher before changing teaching assignments.");

        // Clearing current assignments needs no remote dependency. Every selected
        // class and batch is otherwise verified before staging any local change.
        var options = inputs.Count == 0 ? new TeachingOptions([], [])
            : TeacherAssignmentReports.ValidateOptions(await directory.GetOptionsAsync(ct));
        var classes = options.Classes.ToDictionary(item => item.ClassLevel);
        var batches = options.Batches.ToDictionary(item => item.Id);
        var canonical = new List<TeacherClassAssignment>();
        foreach (var input in inputs)
        {
            if (!classes.TryGetValue(input.ClassLevel, out var academicClass))
                throw new FinanceInputException("classLevel", "Choose an existing academic class level.");
            var row = new TeacherClassAssignment { StaffId = staff.Id, ClassLevel = input.ClassLevel, ClassName = academicClass.Name };
            foreach (var batchId in input.BatchIds!)
            {
                if (!batches.TryGetValue(batchId, out var batch) || batch.ClassLevel != input.ClassLevel)
                    throw new FinanceInputException("batchIds", "Choose batches belonging to their selected class level.");
                row.Batches.Add(new TeacherBatchAssignment { ClassAssignmentId = row.Id, BatchId = batch.Id, BatchName = batch.Name });
            }
            canonical.Add(row);
        }

        await assignmentStore.ReplaceAsync(staff.Id, canonical, ct);
        staff.Revision++;
        await staffStore.SaveChangesAsync(ct);
        var saved = await assignmentStore.ReadAsync(staff.Id, ct)
            ?? throw new FinanceNotFoundException("Staff member was not found.");
        return TeacherAssignmentReports.Result(saved);
    }
}

internal static class TeacherAssignmentReports
{
    public static void RequireTeacher(StaffMember staff)
    {
        if (staff.StaffType != "Teacher")
            throw new FinanceInputException("staffType", "Teaching assignments are available for teachers only.");
    }

    public static TeachingOptions ValidateOptions(TeachingOptions? options)
    {
        if (options?.Classes is null || options.Batches is null
            || options.Classes.Any(item => item is null || item.ClassLevel <= 0 || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 100)
            || options.Batches.Any(item => item is null || item.Id == Guid.Empty || item.ClassLevel <= 0 || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 100)
            || options.Classes.Select(item => item.ClassLevel).Distinct().Count() != options.Classes.Count
            || options.Batches.Select(item => item.Id).Distinct().Count() != options.Batches.Count
            || options.Batches.Any(batch => !options.Classes.Any(academicClass => academicClass.ClassLevel == batch.ClassLevel)))
            throw new FinanceDependencyException("Academic returned invalid teaching options. Reload and try again.");
        return options;
    }

    public static TeacherAssignments Result(TeacherAssignmentData data) => new(StaffReports.Staff(data.Staff),
        data.Assignments.OrderBy(item => item.ClassLevel).Select(item => new TeacherAssignmentClass(item.ClassLevel, item.ClassName,
            item.Batches.OrderBy(batch => batch.BatchName, StringComparer.OrdinalIgnoreCase).ThenBy(batch => batch.BatchId)
                .Select(batch => new TeacherAssignmentBatch(batch.BatchId, batch.BatchName)).ToArray())).ToArray());
}
