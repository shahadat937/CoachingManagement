using Coaching.Academic.Application;
using Coaching.Academic.Application.Features;
using Coaching.Academic.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Coaching.Academic.Infrastructure;

public sealed class AcademicStore(AcademicDbContext db) : IAcademicStore
{
    public async Task<IReadOnlyList<AcademicClass>> ListClassesAsync(CancellationToken ct = default) =>
        await db.AcademicClasses.AsNoTracking()
            .OrderBy(academicClass => academicClass.ClassLevel)
            .ToListAsync(ct);

    public async Task<AcademicClass?> FindClassByLevelAsync(int classLevel, CancellationToken ct = default) =>
        await db.AcademicClasses.FindAsync([classLevel], ct);

    public Task<AcademicClass?> FindClassByNameAsync(string name, CancellationToken ct = default) =>
        db.AcademicClasses.FirstOrDefaultAsync(academicClass => academicClass.Name.ToUpper() == name.ToUpper(), ct);

    public async Task<int> NextCustomClassLevelAsync(CancellationToken ct = default)
    {
        // Sequence allocation is separate from the later class save: gaps are
        // harmless, while concurrent requests must never choose the same key.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("""
            SELECT pg_advisory_xact_lock(81039321);
            SELECT setval('"AcademicClassLevelSequence"', configured.highest_class, true)
            FROM (SELECT GREATEST(COALESCE(MAX("ClassLevel"), 12), 12) AS highest_class
                  FROM "AcademicClasses") AS configured,
                 "AcademicClassLevelSequence" AS allocation_sequence
            WHERE allocation_sequence.last_value <= configured.highest_class;
            """, ct);
        var classLevel = await db.Database.SqlQueryRaw<int>("""
            SELECT nextval('"AcademicClassLevelSequence"')::integer AS "Value"
            """).SingleAsync(ct);
        await transaction.CommitAsync(ct);
        return classLevel;
    }

    public async Task AddClassAsync(AcademicClass academicClass, CancellationToken ct = default) =>
        await db.AcademicClasses.AddAsync(academicClass, ct);

    public async Task<IReadOnlyList<Subject>> ListSubjectsAsync(int? classLevel, CancellationToken ct = default)
    {
        var query = db.Subjects.AsNoTracking();
        if (classLevel is not null)
            query = query.Where(subject => subject.ClassLevel == classLevel);

        return await query
            .OrderBy(subject => subject.Name)
            .ThenBy(subject => subject.Code)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AcademicBatch>> ListBatchesAsync(int? classLevel, CancellationToken ct = default)
    {
        var query = db.AcademicBatches.AsNoTracking();
        if (classLevel is not null)
            query = query.Where(batch => batch.ClassLevel == classLevel);

        return await query
            .OrderBy(batch => batch.Name)
            .ThenBy(batch => batch.Code)
            .ToListAsync(ct);
    }

    public Task<IReadOnlyDictionary<int, int>> CountSubjectsByClassLevelAsync(CancellationToken ct = default) =>
        CountByClassLevelAsync(db.Subjects, subject => subject.ClassLevel, ct);

    public Task<IReadOnlyDictionary<int, int>> CountBatchesByClassLevelAsync(CancellationToken ct = default) =>
        CountByClassLevelAsync(db.AcademicBatches, batch => batch.ClassLevel, ct);

    public Task<Subject?> FindSubjectByClassLevelAndNameAsync(int classLevel, string name, CancellationToken ct = default) =>
        db.Subjects.FirstOrDefaultAsync(
            subject => subject.ClassLevel == classLevel && subject.Name.ToUpper() == name.ToUpper(), ct);

    public Task<Subject?> FindSubjectByClassLevelAndCodeAsync(int classLevel, string code, CancellationToken ct = default) =>
        db.Subjects.FirstOrDefaultAsync(
            subject => subject.ClassLevel == classLevel && subject.Code == code, ct);

    public Task<AcademicBatch?> FindBatchByClassLevelAndNameAsync(int classLevel, string name, CancellationToken ct = default) =>
        db.AcademicBatches.FirstOrDefaultAsync(
            batch => batch.ClassLevel == classLevel && batch.Name.ToUpper() == name.ToUpper(), ct);

    public Task<AcademicBatch?> FindBatchByClassLevelAndCodeAsync(int classLevel, string code, CancellationToken ct = default) =>
        db.AcademicBatches.FirstOrDefaultAsync(
            batch => batch.ClassLevel == classLevel && batch.Code == code, ct);

    public Task<Subject?> FindSubjectByIdAsync(Guid id, CancellationToken ct = default) =>
        db.Subjects.FirstOrDefaultAsync(subject => subject.Id == id, ct);

    public Task<AcademicBatch?> FindBatchByIdAsync(Guid id, CancellationToken ct = default) =>
        db.AcademicBatches.FirstOrDefaultAsync(batch => batch.Id == id, ct);

    public async Task<IReadOnlyList<BatchRoutineSlot>> ListRoutineSlotsAsync(Guid batchId, CancellationToken ct = default) =>
        await db.BatchRoutineSlots
            .AsNoTracking()
            .Where(slot => slot.BatchId == batchId)
            .OrderBy(slot => slot.DayOfWeek)
            .ThenBy(slot => slot.StartTime)
            .ToListAsync(ct);

    public Task<BatchRoutineSlot?> FindRoutineSlotByIdAsync(Guid id, CancellationToken ct = default) =>
        db.BatchRoutineSlots.FirstOrDefaultAsync(slot => slot.Id == id, ct);

    public Task<bool> HasRoutineOverlapAsync(
        Guid batchId,
        int dayOfWeek,
        TimeOnly startTime,
        TimeOnly endTime,
        Guid? excludingSlotId = null,
        CancellationToken ct = default) =>
        db.BatchRoutineSlots.AnyAsync(slot =>
            slot.BatchId == batchId
            && slot.DayOfWeek == dayOfWeek
            && (excludingSlotId == null || slot.Id != excludingSlotId)
            && slot.StartTime < endTime
            && startTime < slot.EndTime,
            ct);

    public async Task AddSubjectAsync(Subject subject, CancellationToken ct = default) =>
        await db.Subjects.AddAsync(subject, ct);

    public async Task AddBatchAsync(AcademicBatch batch, CancellationToken ct = default) =>
        await db.AcademicBatches.AddAsync(batch, ct);

    public async Task AddRoutineSlotAsync(BatchRoutineSlot slot, CancellationToken ct = default) =>
        await db.BatchRoutineSlots.AddAsync(slot, ct);

    public void RemoveRoutineSlot(BatchRoutineSlot slot) => db.BatchRoutineSlots.Remove(slot);

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            return await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: "23505", ConstraintName: "PK_AcademicClasses" })
        {
            throw new AcademicConflictException("classLevel", "This class level already exists.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: "23505", ConstraintName: "IX_AcademicClasses_NormalizedName" })
        {
            throw new AcademicConflictException("name", "A class with this name already exists.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new AcademicConflictException(
                "academic",
                "A record with the same class and name or code already exists.");
        }
    }

    private static async Task<IReadOnlyDictionary<int, int>> CountByClassLevelAsync<T>(
        IQueryable<T> query,
        System.Linq.Expressions.Expression<Func<T, int>> classLevel,
        CancellationToken ct)
        where T : class
    {
        var counts = await query
            .GroupBy(classLevel)
            .Select(group => new { ClassLevel = group.Key, Count = group.Count() })
            .ToListAsync(ct);

        return counts.ToDictionary(item => item.ClassLevel, item => item.Count);
    }
}
