using Coaching.Attendance.Application;
using Coaching.Attendance.Application.Features;
using Coaching.Attendance.Domain;
using Coaching.BuildingBlocks;
using Coaching.BuildingBlocks.Contracts;
using Xunit;

namespace Coaching.Attendance.Tests;

public class AttendanceFlowTests
{
    private static readonly DateTimeOffset SessionStart = new(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Class_session_applies_the_documented_punch_and_late_boundaries()
    {
        var session = CreateSession();

        Assert.True(session.AcceptsPunchAt(SessionStart.AddMinutes(-15)));
        Assert.False(session.AcceptsPunchAt(SessionStart.AddMinutes(-15).AddTicks(-1)));
        Assert.True(session.AcceptsPunchAt(SessionStart.AddHours(1)));
        Assert.False(session.AcceptsPunchAt(SessionStart.AddHours(1).AddTicks(1)));
        Assert.Equal(AttendanceStatus.Present, session.StatusFor(SessionStart.AddMinutes(10)));
        Assert.Equal(AttendanceStatus.Late, session.StatusFor(SessionStart.AddMinutes(10).AddTicks(1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Class_session_rejects_invalid_class_levels(int classLevel)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClassSession(
            classLevel,
            Guid.NewGuid(),
            "Mathematics",
            "A-101",
            SessionStart,
            SessionStart.AddHours(1)));
    }

    [Fact]
    public async Task Custom_class_keys_support_both_subject_and_batch_attendance()
    {
        var store = new InMemoryAttendanceStore();
        var batchId = Guid.NewGuid();
        await new CreateSessionHandler(store).Handle(new CreateSessionCommand(
            13, Guid.NewGuid(), "Early literacy", "N-101", SessionStart,
            SessionStart.AddHours(1), batchId, "Nursery Morning"), CancellationToken.None);
        await new CreateBatchAttendanceSessionHandler(store).Handle(new CreateBatchAttendanceSessionCommand(
            13, batchId, "Nursery Morning", "N-101", SessionStart.AddDays(1),
            SessionStart.AddDays(1).AddHours(1)), CancellationToken.None);

        Assert.Equal(2, store.Sessions.Count);
        Assert.All(store.Sessions, session => Assert.Equal(13, session.ClassLevel));
        Assert.Contains(store.Sessions, session => session.SessionKind == AttendanceSessionKind.Subject);
        Assert.Contains(store.Sessions, session => session.SessionKind == AttendanceSessionKind.Batch);
    }

    [Fact]
    public async Task Subject_session_creation_remains_subject_kind_and_requires_a_subject()
    {
        var store = new InMemoryAttendanceStore();
        var handler = new CreateSessionHandler(store);
        var subjectId = Guid.NewGuid();

        var sessionId = await handler.Handle(new CreateSessionCommand(
            8,
            subjectId,
            "Mathematics",
            "A-101",
            SessionStart,
            SessionStart.AddHours(1)), CancellationToken.None);

        var session = Assert.Single(store.Sessions);
        Assert.Equal(sessionId, session.Id);
        Assert.Equal(AttendanceSessionKind.Subject, session.SessionKind);
        Assert.Equal(subjectId, session.SubjectId);
        Assert.Equal("Mathematics", session.SubjectName);

        var missingSubject = await Assert.ThrowsAsync<AttendanceInputException>(() => handler.Handle(
            new CreateSessionCommand(
                8,
                Guid.Empty,
                "Mathematics",
                "A-101",
                SessionStart,
                SessionStart.AddHours(1)), CancellationToken.None));

        Assert.Equal("subjectId", missingSubject.Field);
    }

    [Fact]
    public async Task Batch_session_creation_requires_a_batch_and_returns_a_manual_batch_session()
    {
        var store = new InMemoryAttendanceStore();
        var handler = new CreateBatchAttendanceSessionHandler(store);
        var batchId = Guid.NewGuid();

        var sessionId = await handler.Handle(new CreateBatchAttendanceSessionCommand(
            8,
            batchId,
            "Morning",
            "A-101",
            SessionStart,
            SessionStart.AddHours(1)), CancellationToken.None);

        var session = Assert.Single(store.Sessions);
        Assert.Equal(sessionId, session.Id);
        Assert.Equal(AttendanceSessionKind.Batch, session.SessionKind);
        Assert.Equal(batchId, session.BatchId);
        Assert.Equal("Morning", session.BatchName);
        Assert.Null(session.SubjectId);
        Assert.Null(session.SubjectName);

        var missingBatch = await Assert.ThrowsAsync<AttendanceInputException>(() => handler.Handle(
            new CreateBatchAttendanceSessionCommand(
                8,
                null,
                null,
                "A-101",
                SessionStart,
                SessionStart.AddHours(1)), CancellationToken.None));

        Assert.Equal("batchId", missingBatch.Field);
    }

    [Fact]
    public async Task Device_punch_marks_once_and_publishes_an_attendance_event()
    {
        var studentId = Guid.NewGuid();
        var store = new InMemoryAttendanceStore
        {
            Session = CreateSession(),
            Student = new StudentRef
            {
                StudentId = studentId,
                FullName = "Amina Rahman",
                ClassLevel = 8,
                DeviceUserId = "device-user-8",
            },
        };
        var bus = new RecordingEventBus();
        var handler = new RecordDevicePunchHandler(store, bus);
        var command = new RecordDevicePunchCommand("device-user-8", "A-101", SessionStart.AddMinutes(5), "DEV-01");

        var accepted = await handler.Handle(command, CancellationToken.None);
        var duplicate = await handler.Handle(command, CancellationToken.None);

        Assert.True(accepted);
        Assert.False(duplicate);

        var record = Assert.Single(store.Records);
        Assert.Equal(studentId, record.StudentId);
        Assert.Equal(store.Session!.Id, record.SessionId);
        Assert.Equal(AttendanceStatus.Present, record.Status);
        Assert.Equal(AttendanceSource.Device, record.Source);

        var published = Assert.IsType<AttendanceMarked>(Assert.Single(bus.Events));
        Assert.Equal(record.SessionId, published.SessionId);
        Assert.Equal(record.StudentId, published.StudentId);
        Assert.Equal("Present", published.Status);
    }

    [Fact]
    public async Task Device_punch_is_ignored_when_the_student_projection_is_missing()
    {
        var store = new InMemoryAttendanceStore { Session = CreateSession() };
        var bus = new RecordingEventBus();
        var handler = new RecordDevicePunchHandler(store, bus);

        var accepted = await handler.Handle(
            new RecordDevicePunchCommand("unknown-user", "A-101", SessionStart, "DEV-01"),
            CancellationToken.None);

        Assert.False(accepted);
        Assert.Empty(store.Records);
        Assert.Empty(bus.Events);
    }

    [Fact]
    public async Task Device_punch_is_ignored_when_the_student_projection_is_inactive()
    {
        var store = new InMemoryAttendanceStore
        {
            Session = CreateSession(),
            Student = new StudentRef
            {
                StudentId = Guid.NewGuid(),
                FullName = "Inactive Learner",
                ClassLevel = 8,
                DeviceUserId = "inactive-device-user",
                IsActive = false,
            },
        };
        var bus = new RecordingEventBus();
        var handler = new RecordDevicePunchHandler(store, bus);

        var accepted = await handler.Handle(
            new RecordDevicePunchCommand("inactive-device-user", "A-101", SessionStart, "DEV-01"),
            CancellationToken.None);

        Assert.False(accepted);
        Assert.Empty(store.Records);
        Assert.Empty(bus.Events);
    }

    [Fact]
    public async Task Student_sync_preserves_inactive_status_in_the_local_projection()
    {
        var store = new InMemoryAttendanceStore();
        var handler = new UpsertStudentRefHandler(store);
        var studentId = Guid.NewGuid();

        await handler.Handle(
            new UpsertStudentRefCommand(
                studentId,
                "Inactive Learner",
                8,
                "inactive-device-user",
                IsActive: false,
                StudentNo: "ST-2026-008"),
            CancellationToken.None);

        var student = Assert.IsType<StudentRef>(store.Student);
        Assert.Equal(studentId, student.StudentId);
        Assert.Equal("ST-2026-008", student.StudentNo);
        Assert.False(student.IsActive);
    }

    [Fact]
    public async Task Session_directory_filters_by_class_and_selected_time_range()
    {
        var matching = CreateSession();
        var differentClass = new ClassSession(
            classLevel: 9,
            subjectId: Guid.NewGuid(),
            subjectName: "Science",
            roomCode: "B-201",
            startsAt: SessionStart,
            endsAt: SessionStart.AddHours(1));
        var outsideRange = new ClassSession(
            classLevel: 8,
            subjectId: Guid.NewGuid(),
            subjectName: "English",
            roomCode: "A-102",
            startsAt: SessionStart.AddDays(2),
            endsAt: SessionStart.AddDays(2).AddHours(1));
        var store = new InMemoryAttendanceStore();
        store.Sessions.AddRange([matching, differentClass, outsideRange]);

        var sessions = await new ListAttendanceSessionsHandler(store).Handle(
            new ListAttendanceSessionsQuery(
                ClassLevel: 8,
                StartsFrom: SessionStart.AddHours(-1),
                StartsTo: SessionStart.AddDays(1)),
            CancellationToken.None);

        var listed = Assert.Single(sessions);
        Assert.Equal(matching.Id, listed.Id);
        Assert.Equal("Mathematics", listed.SubjectName);
    }

    [Fact]
    public async Task Session_directory_accepts_Bangladesh_offset_filters_and_normalizes_them_to_utc()
    {
        var matching = CreateSession();
        var store = new InMemoryAttendanceStore();
        store.Sessions.Add(matching);
        var bangladeshDayStart = new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.FromHours(6));

        var sessions = await new ListAttendanceSessionsHandler(store).Handle(
            new ListAttendanceSessionsQuery(
                ClassLevel: 8,
                StartsFrom: bangladeshDayStart,
                StartsTo: bangladeshDayStart.AddDays(1)),
            CancellationToken.None);

        Assert.Equal(matching.Id, Assert.Single(sessions).Id);
    }

    [Fact]
    public async Task Register_merges_the_active_class_roster_with_existing_marks()
    {
        var session = CreateSession();
        var activeStudent = new StudentRef
        {
            StudentId = Guid.NewGuid(),
            StudentNo = "ST-2026-001",
            FullName = "Amina Rahman",
            ClassLevel = session.ClassLevel,
        };
        var inactiveButMarked = new StudentRef
        {
            StudentId = Guid.NewGuid(),
            StudentNo = "ST-2026-002",
            FullName = "Former Learner",
            ClassLevel = session.ClassLevel,
            IsActive = false,
        };
        var movedAfterSession = new StudentRef
        {
            StudentId = Guid.NewGuid(),
            StudentNo = "ST-2026-003",
            FullName = "Moved Learner",
            ClassLevel = 9,
        };
        var store = new InMemoryAttendanceStore { Session = session };
        store.StudentRefs.AddRange([activeStudent, inactiveButMarked, movedAfterSession]);
        await store.AddRecordAsync(new AttendanceRecord(
            session.Id,
            inactiveButMarked.StudentId,
            AttendanceStatus.Excused,
            AttendanceSource.Manual,
            SessionStart), CancellationToken.None);
        await store.AddRecordAsync(new AttendanceRecord(
            session.Id,
            movedAfterSession.StudentId,
            AttendanceStatus.Present,
            AttendanceSource.Device,
            SessionStart), CancellationToken.None);

        var register = await new GetSessionRegisterHandler(store).Handle(
            new GetSessionRegisterQuery(session.Id),
            CancellationToken.None);

        Assert.Equal(session.Id, register.Session.Id);
        Assert.Equal(3, register.Rows.Count);
        var activeRow = Assert.Single(register.Rows, row => row.StudentId == activeStudent.StudentId);
        Assert.Equal("ST-2026-001", activeRow.StudentNo);
        Assert.Null(activeRow.Status);
        var historicRow = Assert.Single(register.Rows, row => row.StudentId == inactiveButMarked.StudentId);
        Assert.Equal("ST-2026-002", historicRow.StudentNo);
        Assert.Equal("Excused", historicRow.Status);
        Assert.Equal("Manual", historicRow.Source);
        var movedRow = Assert.Single(register.Rows, row => row.StudentId == movedAfterSession.StudentId);
        Assert.Equal("ST-2026-003", movedRow.StudentNo);
        Assert.Equal("Present", movedRow.Status);
        Assert.Equal("Device", movedRow.Source);
    }

    [Fact]
    public async Task Manual_mark_rejects_a_student_from_another_class_or_an_inactive_student()
    {
        var session = CreateSession();
        var otherClassStudent = new StudentRef
        {
            StudentId = Guid.NewGuid(),
            FullName = "Class Nine Learner",
            ClassLevel = 9,
        };
        var inactiveStudent = new StudentRef
        {
            StudentId = Guid.NewGuid(),
            FullName = "Inactive Learner",
            ClassLevel = session.ClassLevel,
            IsActive = false,
        };
        var store = new InMemoryAttendanceStore { Session = session };
        store.StudentRefs.AddRange([otherClassStudent, inactiveStudent]);
        var handler = new MarkAttendanceHandler(store);

        var otherClass = await Assert.ThrowsAsync<AttendanceInputException>(() => handler.Handle(
            new MarkAttendanceCommand(session.Id, otherClassStudent.StudentId, AttendanceStatus.Present),
            CancellationToken.None));
        var inactive = await Assert.ThrowsAsync<AttendanceInputException>(() => handler.Handle(
            new MarkAttendanceCommand(session.Id, inactiveStudent.StudentId, AttendanceStatus.Present),
            CancellationToken.None));

        Assert.Equal("studentId", otherClass.Field);
        Assert.Equal("studentId", inactive.Field);
        Assert.Empty(store.Records);
    }

    [Fact]
    public async Task Register_save_validates_every_mark_before_writing_and_saves_valid_marks_together()
    {
        var session = CreateSession();
        var first = new StudentRef { StudentId = Guid.NewGuid(), FullName = "Amina Rahman", ClassLevel = session.ClassLevel };
        var second = new StudentRef { StudentId = Guid.NewGuid(), FullName = "Nabila Sultana", ClassLevel = session.ClassLevel };
        var invalid = new StudentRef { StudentId = Guid.NewGuid(), FullName = "Other Class", ClassLevel = 9 };
        var store = new InMemoryAttendanceStore { Session = session };
        store.StudentRefs.AddRange([first, second, invalid]);
        var handler = new SaveAttendanceRegisterHandler(store);

        await handler.Handle(new SaveAttendanceRegisterCommand(session.Id,
        [
            new AttendanceMark(first.StudentId, AttendanceStatus.Present),
            new AttendanceMark(second.StudentId, AttendanceStatus.Late),
        ]), CancellationToken.None);

        Assert.Equal(2, store.Records.Count);
        Assert.Equal(1, store.SaveChangesCount);

        var invalidStudent = await Assert.ThrowsAsync<AttendanceInputException>(() => handler.Handle(
            new SaveAttendanceRegisterCommand(session.Id,
            [
                new AttendanceMark(first.StudentId, AttendanceStatus.Absent),
                new AttendanceMark(invalid.StudentId, AttendanceStatus.Present),
            ]), CancellationToken.None));

        Assert.Equal("studentId", invalidStudent.Field);
        Assert.Equal(2, store.Records.Count);
        Assert.Equal(1, store.SaveChangesCount);
    }

    [Fact]
    public async Task Student_search_finds_matching_learners_by_name_or_student_number_and_respects_the_selected_class()
    {
        var matching = new StudentRef
        {
            StudentId = Guid.NewGuid(),
            StudentNo = "ST-2026-008",
            FullName = "Amina Rahman",
            ClassLevel = 8,
        };
        var differentClass = new StudentRef
        {
            StudentId = Guid.NewGuid(),
            FullName = "Amina Akter",
            ClassLevel = 9,
        };
        var store = new InMemoryAttendanceStore();
        store.StudentRefs.AddRange([matching, differentClass]);

        var results = await new SearchAttendanceStudentsHandler(store).Handle(
            new SearchAttendanceStudentsQuery("amina", ClassLevel: 8),
            CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal(matching.StudentId, result.StudentId);
        Assert.Equal("ST-2026-008", result.StudentNo);
        Assert.Equal("Amina Rahman", result.FullName);

        var byStudentNumber = await new SearchAttendanceStudentsHandler(store).Handle(
            new SearchAttendanceStudentsQuery("2026-008", ClassLevel: 8),
            CancellationToken.None);

        Assert.Equal(matching.StudentId, Assert.Single(byStudentNumber).StudentId);
    }

    [Fact]
    public async Task Monthly_history_summarizes_marks_unmarked_sessions_and_historical_marks()
    {
        var student = new StudentRef
        {
            StudentId = Guid.NewGuid(),
            FullName = "Amina Rahman",
            ClassLevel = 8,
        };
        var present = CreateSession();
        var late = CreateSessionAt(SessionStart.AddDays(1), "English");
        var absent = CreateSessionAt(SessionStart.AddDays(2), "Science");
        var excused = CreateSessionAt(SessionStart.AddDays(3), "Bangla");
        var unmarked = CreateSessionAt(SessionStart.AddDays(4), "ICT");
        var historical = new ClassSession(
            classLevel: 9,
            subjectId: Guid.NewGuid(),
            subjectName: "Mathematics",
            roomCode: "B-101",
            startsAt: SessionStart.AddDays(5),
            endsAt: SessionStart.AddDays(5).AddHours(1));
        var store = new InMemoryAttendanceStore();
        store.StudentRefs.Add(student);
        store.Sessions.AddRange([present, late, absent, excused, unmarked, historical]);
        await store.AddRecordAsync(new AttendanceRecord(
            present.Id, student.StudentId, AttendanceStatus.Present, AttendanceSource.Manual, present.StartsAt), CancellationToken.None);
        await store.AddRecordAsync(new AttendanceRecord(
            late.Id, student.StudentId, AttendanceStatus.Late, AttendanceSource.Device, late.StartsAt.AddMinutes(15)), CancellationToken.None);
        await store.AddRecordAsync(new AttendanceRecord(
            absent.Id, student.StudentId, AttendanceStatus.Absent, AttendanceSource.Manual, absent.StartsAt), CancellationToken.None);
        await store.AddRecordAsync(new AttendanceRecord(
            excused.Id, student.StudentId, AttendanceStatus.Excused, AttendanceSource.Manual, excused.StartsAt), CancellationToken.None);
        await store.AddRecordAsync(new AttendanceRecord(
            historical.Id, student.StudentId, AttendanceStatus.Present, AttendanceSource.Device, historical.StartsAt), CancellationToken.None);

        var report = await new GetStudentMonthlyAttendanceHandler(store).Handle(
            new GetStudentMonthlyAttendanceQuery(student.StudentId, "2026-11"),
            CancellationToken.None);

        Assert.Equal(student.StudentId, report.StudentId);
        Assert.Equal("2026-11", report.Month);
        Assert.Equal(6, report.TotalSessions);
        Assert.Equal(5, report.MarkedSessions);
        Assert.Equal(2, report.PresentCount);
        Assert.Equal(1, report.LateCount);
        Assert.Equal(1, report.AbsentCount);
        Assert.Equal(1, report.ExcusedCount);
        Assert.Equal(1, report.UnmarkedCount);
        Assert.Equal(50.0m, report.AttendancePercentage);
        Assert.Contains(report.Entries, entry => entry.SessionId == unmarked.Id && entry.Status is null);
        Assert.Contains(report.Entries, entry => entry.SessionId == historical.Id && entry.Status == "Present");
    }

    [Fact]
    public async Task Monthly_history_rejects_an_invalid_month()
    {
        var store = new InMemoryAttendanceStore
        {
            Student = new StudentRef
            {
                StudentId = Guid.NewGuid(),
                FullName = "Amina Rahman",
                ClassLevel = 8,
            },
        };
        var handler = new GetStudentMonthlyAttendanceHandler(store);

        var exception = await Assert.ThrowsAsync<AttendanceInputException>(() => handler.Handle(
            new GetStudentMonthlyAttendanceQuery(store.Student!.StudentId, "November 2026"),
            CancellationToken.None));

        Assert.Equal("month", exception.Field);
    }

    [Fact]
    public async Task Monthly_history_uses_Bangladesh_calendar_boundaries_with_utc_database_values()
    {
        var student = new StudentRef
        {
            StudentId = Guid.NewGuid(),
            FullName = "Amina Rahman",
            ClassLevel = 8,
        };
        // 00:30 on 1 November in Bangladesh is still 18:30 UTC on 31 October.
        var firstBangladeshSession = CreateSessionAt(
            new DateTimeOffset(2026, 10, 31, 18, 30, 0, TimeSpan.Zero),
            "Mathematics");
        // 00:30 on 1 December in Bangladesh is outside the November report.
        var firstDecemberSession = CreateSessionAt(
            new DateTimeOffset(2026, 11, 30, 18, 30, 0, TimeSpan.Zero),
            "English");
        var store = new InMemoryAttendanceStore();
        store.StudentRefs.Add(student);
        store.Sessions.AddRange([firstBangladeshSession, firstDecemberSession]);

        var report = await new GetStudentMonthlyAttendanceHandler(store).Handle(
            new GetStudentMonthlyAttendanceQuery(student.StudentId, "2026-11"),
            CancellationToken.None);

        var entry = Assert.Single(report.Entries);
        Assert.Equal(firstBangladeshSession.Id, entry.SessionId);
        Assert.Equal(1, report.TotalSessions);
    }

    [Fact]
    public async Task Register_filters_active_roster_to_the_session_batch_and_keeps_historical_marks()
    {
        var morningBatch = Guid.NewGuid();
        var eveningBatch = Guid.NewGuid();
        var session = CreateBatchWideSession(morningBatch, "Morning");
        var inBatch = new StudentRef
        {
            StudentId = Guid.NewGuid(), FullName = "Morning Learner", ClassLevel = 8, BatchId = morningBatch, BatchName = "Morning",
        };
        var otherBatchWithHistoricMark = new StudentRef
        {
            StudentId = Guid.NewGuid(), FullName = "Evening Learner", ClassLevel = 8, BatchId = eveningBatch, BatchName = "Evening",
        };
        var otherBatchUnmarked = new StudentRef
        {
            StudentId = Guid.NewGuid(), FullName = "Unmarked Evening Learner", ClassLevel = 8, BatchId = eveningBatch, BatchName = "Evening",
        };
        var store = new InMemoryAttendanceStore { Session = session };
        store.StudentRefs.AddRange([inBatch, otherBatchWithHistoricMark, otherBatchUnmarked]);
        await store.AddRecordAsync(new AttendanceRecord(
            session.Id,
            otherBatchWithHistoricMark.StudentId,
            AttendanceStatus.Present,
            AttendanceSource.Manual,
            SessionStart), CancellationToken.None);

        var register = await new GetSessionRegisterHandler(store).Handle(
            new GetSessionRegisterQuery(session.Id), CancellationToken.None);

        Assert.Equal(AttendanceSessionKind.Batch, register.Session.SessionKind);
        Assert.Null(register.Session.SubjectName);
        Assert.Contains(register.Rows, row => row.StudentId == inBatch.StudentId && row.Status is null);
        Assert.Contains(register.Rows, row => row.StudentId == otherBatchWithHistoricMark.StudentId && row.Status == "Present");
        Assert.DoesNotContain(register.Rows, row => row.StudentId == otherBatchUnmarked.StudentId);
    }

    [Fact]
    public async Task Manual_mark_rejects_a_same_class_student_from_another_or_missing_batch()
    {
        var batchId = Guid.NewGuid();
        var session = CreateBatchSession(batchId, "Morning");
        var differentBatch = new StudentRef
        {
            StudentId = Guid.NewGuid(), FullName = "Evening Learner", ClassLevel = 8, BatchId = Guid.NewGuid(),
        };
        var unassigned = new StudentRef
        {
            StudentId = Guid.NewGuid(), FullName = "Unassigned Learner", ClassLevel = 8,
        };
        var store = new InMemoryAttendanceStore { Session = session };
        store.StudentRefs.AddRange([differentBatch, unassigned]);
        var handler = new MarkAttendanceHandler(store);

        var wrongBatch = await Assert.ThrowsAsync<AttendanceInputException>(() => handler.Handle(
            new MarkAttendanceCommand(session.Id, differentBatch.StudentId, AttendanceStatus.Present), CancellationToken.None));
        var missingBatch = await Assert.ThrowsAsync<AttendanceInputException>(() => handler.Handle(
            new MarkAttendanceCommand(session.Id, unassigned.StudentId, AttendanceStatus.Present), CancellationToken.None));

        Assert.Equal("studentId", wrongBatch.Field);
        Assert.Equal("studentId", missingBatch.Field);
        Assert.Empty(store.Records);
    }

    [Fact]
    public async Task Device_punch_prefers_the_learners_batch_session_over_a_class_wide_fallback()
    {
        var batchId = Guid.NewGuid();
        var classWide = CreateSession();
        var batchSession = CreateBatchSession(batchId, "Morning");
        var student = new StudentRef
        {
            StudentId = Guid.NewGuid(), FullName = "Amina Rahman", ClassLevel = 8,
            BatchId = batchId, BatchName = "Morning", DeviceUserId = "batch-device",
        };
        var store = new InMemoryAttendanceStore { Student = student };
        store.Sessions.AddRange([classWide, batchSession]);
        var handler = new RecordDevicePunchHandler(store, new RecordingEventBus());

        var accepted = await handler.Handle(
            new RecordDevicePunchCommand("batch-device", "A-101", SessionStart.AddMinutes(5), "DEV-01"),
            CancellationToken.None);

        Assert.True(accepted);
        Assert.Equal(batchSession.Id, Assert.Single(store.Records).SessionId);
    }

    [Fact]
    public async Task Device_punch_ignores_a_manual_only_batch_session()
    {
        var batchId = Guid.NewGuid();
        var batchSession = CreateBatchWideSession(batchId, "Morning");
        var student = new StudentRef
        {
            StudentId = Guid.NewGuid(), FullName = "Amina Rahman", ClassLevel = 8,
            BatchId = batchId, BatchName = "Morning", DeviceUserId = "batch-only-device",
        };
        var store = new InMemoryAttendanceStore { Student = student };
        store.Sessions.Add(batchSession);
        var handler = new RecordDevicePunchHandler(store, new RecordingEventBus());

        var accepted = await handler.Handle(
            new RecordDevicePunchCommand("batch-only-device", "A-101", SessionStart.AddMinutes(5), "DEV-01"),
            CancellationToken.None);

        Assert.False(accepted);
        Assert.Empty(store.Records);
    }

    [Fact]
    public async Task Monthly_history_includes_class_wide_and_own_batch_sessions_but_excludes_other_batches()
    {
        var batchId = Guid.NewGuid();
        var otherBatchId = Guid.NewGuid();
        var student = new StudentRef
        {
            StudentId = Guid.NewGuid(), FullName = "Amina Rahman", ClassLevel = 8, BatchId = batchId, BatchName = "Morning",
        };
        var classWide = CreateSession();
        var ownBatch = CreateBatchSession(batchId, "Morning", SessionStart.AddDays(1));
        var otherBatch = CreateBatchSession(otherBatchId, "Evening", SessionStart.AddDays(2));
        var historicalOtherBatch = CreateBatchSession(otherBatchId, "Evening", SessionStart.AddDays(3));
        var store = new InMemoryAttendanceStore();
        store.StudentRefs.Add(student);
        store.Sessions.AddRange([classWide, ownBatch, otherBatch, historicalOtherBatch]);
        await store.AddRecordAsync(new AttendanceRecord(
            historicalOtherBatch.Id, student.StudentId, AttendanceStatus.Present, AttendanceSource.Manual, historicalOtherBatch.StartsAt), CancellationToken.None);

        var report = await new GetStudentMonthlyAttendanceHandler(store).Handle(
            new GetStudentMonthlyAttendanceQuery(student.StudentId, "2026-11"), CancellationToken.None);

        Assert.Equal(3, report.TotalSessions);
        Assert.Contains(report.Entries, entry => entry.SessionId == classWide.Id);
        Assert.Contains(report.Entries, entry => entry.SessionId == ownBatch.Id);
        Assert.DoesNotContain(report.Entries, entry => entry.SessionId == otherBatch.Id);
        Assert.Contains(report.Entries, entry => entry.SessionId == historicalOtherBatch.Id && entry.Status == "Present");
    }

    [Fact]
    public async Task Monthly_history_includes_batch_wide_attendance_with_its_session_kind()
    {
        var batchId = Guid.NewGuid();
        var student = new StudentRef
        {
            StudentId = Guid.NewGuid(), FullName = "Amina Rahman", ClassLevel = 8,
            BatchId = batchId, BatchName = "Morning",
        };
        var session = CreateBatchWideSession(batchId, "Morning");
        var store = new InMemoryAttendanceStore();
        store.StudentRefs.Add(student);
        store.Sessions.Add(session);

        var report = await new GetStudentMonthlyAttendanceHandler(store).Handle(
            new GetStudentMonthlyAttendanceQuery(student.StudentId, "2026-11"), CancellationToken.None);

        var entry = Assert.Single(report.Entries);
        Assert.Equal(session.Id, entry.SessionId);
        Assert.Equal(AttendanceSessionKind.Batch, entry.SessionKind);
        Assert.Null(entry.SubjectName);
    }

    private static ClassSession CreateSession() => new(
        classLevel: 8,
        subjectId: Guid.NewGuid(),
        subjectName: "Mathematics",
        roomCode: "A-101",
        startsAt: SessionStart,
        endsAt: SessionStart.AddHours(1));

    private static ClassSession CreateSessionAt(DateTimeOffset startsAt, string subjectName) => new(
        classLevel: 8,
        subjectId: Guid.NewGuid(),
        subjectName: subjectName,
        roomCode: $"A-{startsAt.Day:00}",
        startsAt: startsAt,
        endsAt: startsAt.AddHours(1));

    private static ClassSession CreateBatchSession(Guid batchId, string batchName, DateTimeOffset? startsAt = null) => new(
        classLevel: 8,
        subjectId: Guid.NewGuid(),
        subjectName: "Mathematics",
        roomCode: "A-101",
        startsAt: startsAt ?? SessionStart,
        endsAt: (startsAt ?? SessionStart).AddHours(1),
        batchId: batchId,
        batchName: batchName);

    private static ClassSession CreateBatchWideSession(Guid batchId, string batchName, DateTimeOffset? startsAt = null) =>
        ClassSession.CreateBatch(
            classLevel: 8,
            batchId: batchId,
            batchName: batchName,
            roomCode: "A-101",
            startsAt: startsAt ?? SessionStart,
            endsAt: (startsAt ?? SessionStart).AddHours(1));

    private sealed class InMemoryAttendanceStore : IAttendanceStore
    {
        private readonly List<AttendanceRecord> _records = [];

        public ClassSession? Session { get; init; }
        public StudentRef? Student { get; set; }
        public List<ClassSession> Sessions { get; } = [];
        public List<StudentRef> StudentRefs { get; } = [];
        public IReadOnlyList<AttendanceRecord> Records => _records;
        public int SaveChangesCount { get; private set; }

        private IEnumerable<ClassSession> AllSessions => Session is null
            ? Sessions
            : Sessions.Append(Session);

        private IEnumerable<StudentRef> AllStudents => Student is null
            ? StudentRefs
            : StudentRefs.Where(student => student.StudentId != Student.StudentId).Append(Student);

        public Task<ClassSession?> GetSessionAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(AllSessions.FirstOrDefault(session => session.Id == id));

        public Task<IReadOnlyList<ClassSession>> ListSessionsAsync(
            int? classLevel,
            Guid? batchId,
            DateTimeOffset? startsFrom,
            DateTimeOffset? startsTo,
            CancellationToken ct)
        {
            var sessions = AllSessions
                .Where(session => classLevel is null || session.ClassLevel == classLevel)
                .Where(session => batchId is null || session.BatchId == batchId)
                .Where(session => startsFrom is null || session.StartsAt >= startsFrom)
                .Where(session => startsTo is null || session.StartsAt < startsTo)
                .OrderByDescending(session => session.StartsAt)
                .ToArray();
            return Task.FromResult<IReadOnlyList<ClassSession>>(sessions);
        }

        public Task<ClassSession?> FindOpenSessionAsync(
            int classLevel,
            Guid? batchId,
            string roomCode,
            DateTimeOffset at,
            CancellationToken ct)
        {
            var candidates = AllSessions.Where(session =>
                session.SessionKind == AttendanceSessionKind.Subject
                && session.ClassLevel == classLevel
                && session.RoomCode == roomCode
                && session.AcceptsPunchAt(at));
            var matchingBatch = batchId is null
                ? null
                : candidates.FirstOrDefault(session => session.BatchId == batchId);
            return Task.FromResult(matchingBatch ?? candidates.FirstOrDefault(session => session.BatchId is null));
        }

        public Task AddSessionAsync(ClassSession session, CancellationToken ct)
        {
            Sessions.Add(session);
            return Task.CompletedTask;
        }

        public Task<AttendanceRecord?> GetRecordAsync(Guid sessionId, Guid studentId, CancellationToken ct) =>
            Task.FromResult(_records.FirstOrDefault(record => record.SessionId == sessionId && record.StudentId == studentId));

        public Task AddRecordAsync(AttendanceRecord record, CancellationToken ct)
        {
            _records.Add(record);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AttendanceRecord>> ListRecordsAsync(Guid sessionId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AttendanceRecord>>(_records.Where(record => record.SessionId == sessionId).ToList());

        public Task<StudentRef?> GetStudentRefAsync(Guid studentId, CancellationToken ct) =>
            Task.FromResult(AllStudents.FirstOrDefault(student => student.StudentId == studentId));

        public Task<IReadOnlyList<StudentRef>> ListStudentsByClassLevelAsync(
            int classLevel,
            Guid? batchId,
            CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<StudentRef>>(AllStudents
                .Where(student => student.ClassLevel == classLevel)
                .Where(student => batchId is null || student.BatchId == batchId)
                .OrderBy(student => student.FullName)
                .ToArray());

        public Task<IReadOnlyList<StudentRef>> SearchStudentsAsync(
            string? search,
            int? classLevel,
            Guid? batchId,
            int limit,
            CancellationToken ct)
        {
            var students = AllStudents
                .Where(student => classLevel is null || student.ClassLevel == classLevel.Value)
                .Where(student => batchId is null || student.BatchId == batchId)
                .Where(student => string.IsNullOrWhiteSpace(search)
                    || student.FullName.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || (student.DeviceUserId?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (student.StudentNo?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
                .OrderByDescending(student => student.IsActive)
                .ThenBy(student => student.FullName)
                .ThenBy(student => student.StudentId)
                .Take(limit)
                .ToArray();
            return Task.FromResult<IReadOnlyList<StudentRef>>(students);
        }

        public Task<IReadOnlyList<StudentAttendanceSession>> ListStudentAttendanceSessionsAsync(
            Guid studentId,
            int currentClassLevel,
            Guid? currentBatchId,
            DateTimeOffset startsFrom,
            DateTimeOffset startsTo,
            CancellationToken ct)
        {
            var sessions = AllSessions
                .Where(session => session.StartsAt >= startsFrom && session.StartsAt < startsTo)
                .Where(session => (session.ClassLevel == currentClassLevel
                                  && (session.BatchId is null || session.BatchId == currentBatchId))
                    || _records.Any(record => record.SessionId == session.Id && record.StudentId == studentId))
                .OrderByDescending(session => session.StartsAt)
                .ThenBy(session => session.RoomCode)
                .Select(session => new StudentAttendanceSession(
                    session,
                    _records.FirstOrDefault(record => record.SessionId == session.Id && record.StudentId == studentId)))
                .ToArray();
            return Task.FromResult<IReadOnlyList<StudentAttendanceSession>>(sessions);
        }

        public Task<StudentRef?> FindStudentByDeviceUserIdAsync(string deviceUserId, CancellationToken ct) =>
            Task.FromResult(AllStudents.FirstOrDefault(student => student.DeviceUserId == deviceUserId && student.IsActive));

        public Task UpsertStudentAsync(StudentRef student, CancellationToken ct)
        {
            if (Student?.StudentId == student.StudentId)
                Student = student;

            var existingIndex = StudentRefs.FindIndex(item => item.StudentId == student.StudentId);
            if (existingIndex >= 0)
                StudentRefs[existingIndex] = student;
            else if (Student is null)
                Student = student;
            else
                StudentRefs.Add(student);
            return Task.CompletedTask;
        }

        public Task<int> SaveChangesAsync(CancellationToken ct)
        {
            SaveChangesCount++;
            return Task.FromResult(1);
        }
    }

    private sealed class RecordingEventBus : IEventBus
    {
        public List<object> Events { get; } = [];

        public Task PublishAsync<T>(T @event, CancellationToken ct = default) where T : class
        {
            Events.Add(@event);
            return Task.CompletedTask;
        }
    }
}
