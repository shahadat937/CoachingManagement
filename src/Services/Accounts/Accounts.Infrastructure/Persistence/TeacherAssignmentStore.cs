using Coaching.Accounts.Application;
using Coaching.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Coaching.Accounts.Infrastructure;

public sealed class TeacherAssignmentStore(AccountsDbContext db) : ITeacherAssignmentStore
{
    public Task<bool> HasAssignmentsAsync(Guid staffId, CancellationToken ct = default) =>
        db.TeacherClassAssignments.AnyAsync(item => item.StaffId == staffId, ct);

    public async Task<TeacherAssignmentData?> ReadAsync(Guid staffId, CancellationToken ct = default)
    {
        var staff = await db.StaffMembers.AsNoTracking()
            .Include(item => item.TeachingAssignments).ThenInclude(item => item.Batches)
            .AsSingleQuery().SingleOrDefaultAsync(item => item.Id == staffId, ct);
        return staff is null ? null : new(staff, staff.TeachingAssignments);
    }

    public async Task ReplaceAsync(Guid staffId, IReadOnlyList<TeacherClassAssignment> assignments, CancellationToken ct = default)
    {
        var current = await db.TeacherClassAssignments.Where(item => item.StaffId == staffId)
            .Include(item => item.Batches).ToListAsync(ct);
        var selectedLevels = assignments.Select(item => item.ClassLevel).ToHashSet();
        db.TeacherClassAssignments.RemoveRange(current.Where(item => !selectedLevels.Contains(item.ClassLevel)));
        foreach (var selection in assignments)
        {
            var existing = current.SingleOrDefault(item => item.ClassLevel == selection.ClassLevel);
            if (existing is null)
            {
                await db.TeacherClassAssignments.AddAsync(selection, ct);
                continue;
            }
            existing.ClassName = selection.ClassName;
            var batchIds = selection.Batches.Select(batch => batch.BatchId).ToHashSet();
            foreach (var removed in existing.Batches.Where(batch => !batchIds.Contains(batch.BatchId)).ToArray())
            {
                db.TeacherBatchAssignments.Remove(removed);
                existing.Batches.Remove(removed);
            }
            foreach (var batch in selection.Batches)
            {
                var retained = existing.Batches.SingleOrDefault(item => item.BatchId == batch.BatchId);
                if (retained is not null) retained.BatchName = batch.BatchName;
                else
                {
                    batch.ClassAssignmentId = existing.Id;
                    existing.Batches.Add(batch);
                    db.TeacherBatchAssignments.Add(batch);
                }
            }
        }
        // The caller saves this staged graph with the StaffMember revision in
        // one EF transaction, protecting replacement against concurrent edits.
    }
}
