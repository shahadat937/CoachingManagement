using Coaching.Students.Application;
using Coaching.Students.Application.Features;
using Coaching.Students.Domain;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Coaching.Students.Tests;

public sealed class StudentPortalTests
{
    [Fact]
    public async Task Own_profile_uses_linked_identity_and_omits_the_device_identifier()
    {
        var student = new Student { StudentNo = "ST-OWN", FullName = "Own learner", ClassLevel = 13,
            GuardianPhone = "+8801700000000", DeviceUserId = "private-device", BatchId = Guid.NewGuid(), BatchName = "Nursery Morning" };
        var store = new Store(student);
        using var services = new ServiceCollection().AddApplication().AddSingleton<IStudentStore>(store).BuildServiceProvider();
        var profile = await services.GetRequiredService<ISender>().Send(new GetOwnStudentProfileQuery(student.Id));
        Assert.NotNull(profile); Assert.Equal(student.Id, profile.StudentId); Assert.Equal(student.Id, store.ReadId);
        Assert.Equal(student.GuardianPhone, profile.GuardianPhone); Assert.Equal(student.BatchId, profile.BatchId);
        Assert.True(profile.HasPhoto);
        Assert.DoesNotContain(typeof(OwnStudentProfile).GetProperties(), property => property.Name is "DeviceUserId" or "PasswordHash" or "PhotoBytes");
    }

    [Fact]
    public async Task Missing_or_empty_profile_identity_never_falls_back_to_another_student()
    {
        var store = new Store(new Student { StudentNo = "OTHER", FullName = "Other student" });
        using var services = new ServiceCollection().AddApplication().AddSingleton<IStudentStore>(store).BuildServiceProvider();
        var sender = services.GetRequiredService<ISender>();
        Assert.Null(await sender.Send(new GetOwnStudentProfileQuery(Guid.NewGuid())));
        await Assert.ThrowsAsync<StudentInputException>(() => sender.Send(new GetOwnStudentProfileQuery(Guid.Empty)));
    }

    private sealed class Store(Student student) : IStudentStore
    {
        public Guid? ReadId { get; private set; }
        public Task<Student?> GetByIdAsync(Guid id, CancellationToken ct = default)
        { ReadId = id; return Task.FromResult(id == student.Id ? student : null); }
        public Task<StudentPhotoMetadata?> GetPhotoMetadataAsync(Guid studentId, CancellationToken ct = default) =>
            Task.FromResult<StudentPhotoMetadata?>(new("image/png", 8, DateTimeOffset.UtcNow));
        public Task<Student?> GetByIdForUpdateAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Student?> FindByStudentNoAsync(string studentNo, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Student?> FindByDeviceUserIdAsync(string deviceUserId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> CountAsync(bool isActive, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Student>> ListPageAsync(bool isActive, int skip, int take, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Student>> ListRosterAsync(int classLevel, Guid batchId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, StudentPhotoMetadata>> ListPhotoMetadataAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<StudentPhoto?> GetPhotoAsync(Guid studentId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<StudentPhoto?> GetPhotoForUpdateAsync(Guid studentId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddAsync(Student student, CancellationToken ct = default) => throw new NotSupportedException();
        public Task AddPhotoAsync(StudentPhoto photo, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
}
