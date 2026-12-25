using AttendanceSystem.Application.DTOs.Attendance;
using AttendanceSystem.Application.Settings;
using AttendanceSystem.Application.Time;
using AttendanceSystem.Infrastructure.Persistence;
using AttendanceSystem.Infrastructure.Services;
using AttendanceSystem.Infrastructure.Time;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AttendanceSystem.UnitTests.PunchProcessing;

public sealed class PunchProcessorTests
{
    private static readonly DateOnly WorkDate = new(2026, 1, 15); // Thursday
    private static readonly TimeZoneInfo Karachi = TimeZoneInfo.FindSystemTimeZoneById("Asia/Karachi");
    private static readonly Guid EmployeeId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ShiftId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid DeviceId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid DepartmentId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly Guid HolidayCalendarId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

    [Fact]
    public async Task H115_DeviceMappingResolvesQuarantineAndDeduplicatesReplay()
    {
        await using var db = await SeedAsync("two_punch");
        var employee = await db.Employees.SingleAsync();
        employee.EmpCode = "001";
        await db.SaveChangesAsync();
        var processor = Processor(db);
        var punch = new PunchRecord("1", At(9,0), "fingerprint", "in");
        (await processor.StoreAndProcessAsync(DeviceId, [punch], default)).Should().Be(0);
        (await db.UnmatchedDeviceEvents.CountAsync()).Should().Be(1);
        db.EmployeeDeviceSyncs.Add(new AppEmployeeDeviceSync { Id = Guid.NewGuid(), DeviceId = DeviceId, EmployeeId = employee.Id, DeviceUserId = "1", Status = "mapped" });
        await db.SaveChangesAsync();
        (await processor.StoreAndProcessAsync(DeviceId, [punch], default)).Should().Be(1);
        (await processor.StoreAndProcessAsync(DeviceId, [punch], default)).Should().Be(0);
        (await db.AttendanceLogs.SingleAsync()).EmployeeId.Should().Be(employee.Id);
        (await db.UnmatchedDeviceEvents.SingleAsync()).ResolvedEmployeeId.Should().Be(employee.Id);
        (await db.OutboxEvents.CountAsync(x => x.EventType == "AttendancePunchReceived")).Should().Be(1);
    }

    [Fact]
    public async Task H115_LegacyReversedDirectionIsNotImportedAgain()
    {
        await using var db = await SeedAsync("two_punch");
        var processor = Processor(db);
        const string raw = "{\"status\":1,\"punch\":0,\"recordSize\":40}";
        await processor.StoreAndProcessAsync(DeviceId, [new PunchRecord("E-1", At(9,0), "password", "out", RawPayload: raw)], default);
        (await processor.StoreAndProcessAsync(DeviceId, [new PunchRecord("E-1", At(9,0), "fingerprint", "in", RawPayload: raw)], default)).Should().Be(0);
        (await db.AttendanceLogs.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task H115_AmbiguousOrOtherDeviceMappingDoesNotGuess()
    {
        await using var db = await SeedAsync("two_punch");
        var employee = await db.Employees.SingleAsync();
        employee.EmpCode = "001";
        db.EmployeeDeviceSyncs.Add(new AppEmployeeDeviceSync { Id = Guid.NewGuid(), DeviceId = Guid.NewGuid(), EmployeeId = employee.Id, DeviceUserId = "1", Status = "mapped" });
        await db.SaveChangesAsync();
        var processor = Processor(db);
        (await processor.StoreAndProcessAsync(DeviceId, [new PunchRecord("1", At(9,0), "fingerprint", "in")], default)).Should().Be(0);
        db.EmployeeDeviceSyncs.Add(new AppEmployeeDeviceSync { Id = Guid.NewGuid(), DeviceId = DeviceId, EmployeeId = employee.Id, DeviceUserId = "1", Status = "mapped" });
        db.Employees.Add(new AppEmployee { Id = Guid.NewGuid(), EmpCode = "1", FullName = "Conflicting", Status = "active" });
        await db.SaveChangesAsync();
        (await processor.StoreAndProcessAsync(DeviceId, [new PunchRecord("1", At(10,0), "fingerprint", "in")], default)).Should().Be(0);
        (await db.AttendanceLogs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task H116_ReprocessingUsesScopedMappingAndRecoversCorrectedFieldsExactlyOnce()
    {
        await using var db = await SeedAsync("two_punch", zone: Karachi);
        var employee = await db.Employees.SingleAsync();
        employee.EmpCode = "001";
        await db.SaveChangesAsync();
        var processor = Processor(db, Karachi);
        const string raw = "{\"status\":1,\"punch\":0,\"recordSize\":40}";
        var old = new PunchRecord("1", KarachiAt(9,0), "password", "out", RawPayload: raw);
        var first = await processor.StoreAndProcessDetailedAsync(DeviceId, [old], default);
        first.NewQuarantine.Should().Be(1);
        var repeat = await processor.StoreAndProcessDetailedAsync(DeviceId, [old], default);
        repeat.PendingQuarantine.Should().Be(1);
        repeat.Duplicates.Should().Be(0);
        repeat.UnresolvedReasons["no_exact_active_identity"].Should().Be(1);
        var original = await db.UnmatchedDeviceEvents.SingleAsync();
        db.EmployeeDeviceSyncs.Add(new AppEmployeeDeviceSync { Id = Guid.NewGuid(), DeviceId = DeviceId, EmployeeId = employee.Id, DeviceUserId = "1", Status = "mapped" });
        await db.SaveChangesAsync();
        (await processor.ReprocessQuarantinedAsync(default)).Should().Be(1);
        (await processor.ReprocessQuarantinedAsync(default)).Should().Be(0);
        var log = await db.AttendanceLogs.SingleAsync();
        log.EmployeeId.Should().Be(employee.Id);
        log.Direction.Should().Be("in");
        log.VerificationType.Should().Be("fingerprint");
        log.PunchTime.Should().Be(new DateTimeOffset(2026, 1, 15, 4, 0, 0, TimeSpan.Zero));
        original.Direction.Should().Be("out");
        original.RawPayload.Should().Be(raw);
        original.ResolvedEmployeeId.Should().Be(employee.Id);
        (await db.OutboxEvents.CountAsync(x => x.EventType == "AttendancePunchReceived")).Should().Be(1);
        var replay = await processor.StoreAndProcessDetailedAsync(DeviceId, [old with { Direction = "in", VerificationType = "fingerprint" }], default);
        replay.Duplicates.Should().Be(1);
        replay.Imported.Should().Be(0);
    }

    [Fact]
    public async Task H116_ReprocessingDoesNotSkipOtherExactEmployeeOnMappedDevice()
    {
        await using var db = await SeedAsync("two_punch");
        var employee = await db.Employees.SingleAsync();
        employee.EmpCode = "001";
        await db.SaveChangesAsync();
        var processor = Processor(db);
        await processor.StoreAndProcessDetailedAsync(DeviceId, [new PunchRecord("002", At(9,0), "fingerprint", "in")], default);
        var second = new AppEmployee { Id = Guid.NewGuid(), EmpCode = "002", FullName = "Second", Status = "active", ShiftId = ShiftId };
        db.Employees.Add(second);
        db.EmployeeDeviceSyncs.Add(new AppEmployeeDeviceSync { Id = Guid.NewGuid(), DeviceId = DeviceId, EmployeeId = employee.Id, DeviceUserId = "1", Status = "mapped" });
        await db.SaveChangesAsync();
        (await processor.ReprocessQuarantinedAsync(default)).Should().Be(1);
        (await db.AttendanceLogs.SingleAsync()).EmployeeId.Should().Be(second.Id);
    }

    [Fact]
    public async Task H116_ExplicitMappingMismatchIsNotNumericCoercion()
    {
        await using var db = await SeedAsync("two_punch");
        var employee = await db.Employees.SingleAsync();
        employee.EmpCode = "001";
        db.EmployeeDeviceSyncs.Add(new AppEmployeeDeviceSync { Id = Guid.NewGuid(), DeviceId = DeviceId, EmployeeId = employee.Id, DeviceUserId = "1", Status = "mapped" });
        await db.SaveChangesAsync();
        var processor = Processor(db);
        var result = await processor.StoreAndProcessDetailedAsync(DeviceId, [new PunchRecord("001", At(9,0), "fingerprint", "in")], default);
        result.NewQuarantine.Should().Be(1);
        result.UnresolvedReasons["employee_mapped_to_different_machine_id"].Should().Be(1);
        (await processor.ReprocessQuarantinedAsync(default)).Should().Be(0);
        (await db.AttendanceLogs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task H116_AlreadyImportedMatchingQuarantineResolvesWithoutAnotherOutboxEvent()
    {
        await using var db = await SeedAsync("two_punch");
        var processor = Processor(db);
        var punch = new PunchRecord("E-1", At(9,0), "fingerprint", "in");
        await processor.StoreAndProcessAsync(DeviceId, [punch], default);
        var log = await db.AttendanceLogs.SingleAsync();
        db.UnmatchedDeviceEvents.Add(new AppUnmatchedDeviceEvent { Id = Guid.NewGuid(), DeviceId = DeviceId, EventKey = log.EventKey!,
            EmployeeCode = punch.EmployeeCode, PunchTime = punch.PunchTime, Direction = punch.Direction, VerificationType = punch.VerificationType });
        await db.SaveChangesAsync();
        (await processor.ReprocessQuarantinedAsync(default)).Should().Be(1);
        (await db.AttendanceLogs.CountAsync()).Should().Be(1);
        (await db.OutboxEvents.CountAsync(x => x.EventType == "AttendancePunchReceived")).Should().Be(1);
    }

    [Fact]
    public async Task H116_MappingCorrectionRequiresExactPreviousIdAndObservedEvidence()
    {
        await using var db = await SeedAsync("two_punch");
        var employee = await db.Employees.SingleAsync();
        employee.EmpCode = "001";
        await db.SaveChangesAsync();
        var license = new Moq.Mock<AttendanceSystem.Application.Licensing.ILicenseEnforcement>();
        license.Setup(x => x.GetAsync(Moq.It.IsAny<CancellationToken>())).Returns(Task.FromResult(
            new AttendanceSystem.Application.Licensing.LicenseEnforcement(AttendanceSystem.Application.Licensing.LicenseMode.Active,true,true,true,true,true,true,30,null)));
        var audit = new Moq.Mock<AttendanceSystem.Application.Abstractions.IAuditService>();
        var service = new EmployeeDeviceSyncService(db, null!, null!, license.Object, audit.Object,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<EmployeeDeviceSyncService>.Instance);
        (await service.MapAttendanceIdentityAsync(DeviceId, "1", "001", default)).Should().BeNull();
        (await service.MapAttendanceIdentityAsync(DeviceId, "001", "001", default, "1")).Should().NotBeNull();
        var processor = Processor(db);
        await processor.StoreAndProcessAsync(DeviceId, [new PunchRecord("001", At(9,0), "fingerprint", "in")], default);
        (await service.MapAttendanceIdentityAsync(DeviceId, "001", "001", default, "wrong")).Should().NotBeNull();
        (await service.MapAttendanceIdentityAsync(DeviceId, "001", "001", default, "1")).Should().BeNull();
        (await db.EmployeeDeviceSyncs.SingleAsync()).DeviceUserId.Should().Be("001");
        (await processor.ReprocessQuarantinedAsync(default)).Should().Be(1);
        await processor.StoreAndProcessAsync(DeviceId, [new PunchRecord("1", At(10,0), "fingerprint", "in")], default);
        (await service.MapAttendanceIdentityAsync(DeviceId, "1", "001", default, "001")).Should().NotBeNull();
        (await db.EmployeeDeviceSyncs.SingleAsync()).DeviceUserId.Should().Be("001");
    }

    [Fact]
    public async Task H116_SameNormalizedKeyWithConflictingWireStateRemainsUnresolved()
    {
        await using var db = await SeedAsync("two_punch");
        var processor = Processor(db);
        var first = new PunchRecord("E-1", At(9,0), "fingerprint", "in", RawPayload: "{\"status\":1,\"punch\":0,\"recordSize\":40}");
        var second = first with { RawPayload = "{\"status\":1,\"punch\":3,\"recordSize\":40}" };
        (await processor.StoreAndProcessDetailedAsync(DeviceId, [first], default)).Imported.Should().Be(1);
        var conflict = await processor.StoreAndProcessDetailedAsync(DeviceId, [second], default);
        conflict.Duplicates.Should().Be(0);
        conflict.NewQuarantine.Should().Be(1);
        conflict.UnresolvedReasons["event_key_payload_conflict"].Should().Be(1);
        (await processor.ReprocessQuarantinedAsync(default)).Should().Be(0);
        (await db.AttendanceLogs.CountAsync()).Should().Be(1);
        (await db.UnmatchedDeviceEvents.SingleAsync()).ResolvedAt.Should().BeNull();
    }

    // ---------------------------------------------------------------- policy arithmetic

    [Fact] public async Task TwoPunch_NormalDay_ProducesOnePair(){await using var db=await SeedAsync("two_punch");await AddPunches(db,(9,0),(17,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var pair=await db.AttendancePunchPairs.SingleAsync();pair.DurationMinutes.Should().Be(480);(await db.AttendanceSummaries.SingleAsync()).Status.Should().Be("present");}
    [Fact] public async Task TwoPunch_OnlyIn_StatusIncomplete(){await using var db=await SeedAsync("two_punch");await AddPunches(db,(9,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.Status.Should().Be("incomplete");(await db.AttendancePunchPairs.SingleAsync()).OutTime.Should().BeNull();}
    [Fact] public async Task TwoPunch_OnlyIn_UseShiftEnd_ProducesOut(){await using var db=await SeedAsync("two_punch","use_shift_end");await AddPunches(db,(9,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var pair=await db.AttendancePunchPairs.SingleAsync();pair.OutTime.Should().Be(At(17,0));pair.DurationMinutes.Should().Be(480);}
    [Fact] public async Task Infinite_TenPunches_FivePairs(){await using var db=await SeedAsync("infinite");await AddPunches(db,(8,0),(9,0),(10,0),(11,0),(12,0),(13,0),(14,0),(15,0),(16,0),(17,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendancePunchPairs.CountAsync()).Should().Be(5);}
    [Fact] public async Task Infinite_OddPunches_LastPairIncomplete(){await using var db=await SeedAsync("infinite");await AddPunches(db,(9,0),(12,0),(13,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var last=await db.AttendancePunchPairs.OrderBy(x=>x.PairIndex).LastAsync();last.OutTime.Should().BeNull();(await db.AttendanceSummaries.SingleAsync()).Status.Should().Be("incomplete");}
    [Fact] public async Task Duplicate_Within60s_Filtered(){await using var db=await SeedAsync("two_punch");db.AttendanceLogs.Add(Log(At(9,0)));db.AttendanceLogs.Add(Log(At(9,0).AddSeconds(30)));db.AttendanceLogs.Add(Log(At(17,0)));await db.SaveChangesAsync();await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.TotalWorkMinutes.Should().Be(480);(await db.AttendancePunchPairs.CountAsync()).Should().Be(1);}
    [Fact] public async Task FourPunch_FullDay_ThreeSegments(){await using var db=await SeedAsync("four_punch");await AddPunches(db,(9,0),(12,0),(13,0),(17,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var pairs=await db.AttendancePunchPairs.OrderBy(x=>x.PairIndex).ToListAsync();pairs.Should().HaveCount(3);pairs.Select(x=>x.IsBreak).Should().Equal(false,true,false);pairs[1].DurationMinutes.Should().Be(60);}
    [Fact] public async Task FourPunch_LessThan4_FallsBackToTwo(){await using var db=await SeedAsync("four_punch");await AddPunches(db,(9,0),(12,0),(17,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var pairs=await db.AttendancePunchPairs.ToListAsync();pairs.Should().ContainSingle();pairs[0].DurationMinutes.Should().Be(480);pairs[0].IsBreak.Should().BeFalse();(await db.AttendanceSummaries.SingleAsync()).Status.Should().Be("present");}
    [Fact] public async Task NightShift_CrossMidnight(){await using var db=await SeedAsync("two_punch",start:new(22,0),end:new(6,0));db.AttendanceLogs.Add(Log(At(22,5)));db.AttendanceLogs.Add(Log(At(6,10,dayOffset:1)));await db.SaveChangesAsync();await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.TotalWorkMinutes.Should().Be(485);summary.LateMinutes.Should().Be(5);summary.EarlyOutMinutes.Should().Be(0);}
    [Fact] public async Task LateArrival_SetsLateStatusAndMinutes(){await using var db=await SeedAsync("two_punch");await AddPunches(db,(9,15),(17,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.LateMinutes.Should().Be(15);summary.Status.Should().Be("late");}
    [Fact] public async Task GracePeriod_SuppressesLateness(){await using var db=await SeedAsync("two_punch",graceMinutes:10);await AddPunches(db,(9,10),(17,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.LateMinutes.Should().Be(0);summary.Status.Should().Be("present");}
    [Fact] public async Task EarlyOut_CalculatesEarlyMinutes(){await using var db=await SeedAsync("two_punch");await AddPunches(db,(9,0),(16,45));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendanceSummaries.SingleAsync()).EarlyOutMinutes.Should().Be(15);}
    [Fact] public async Task Overtime_CalculatesExtraMinutes(){await using var db=await SeedAsync("two_punch");await AddPunches(db,(9,0),(18,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendanceSummaries.SingleAsync()).OvertimeMinutes.Should().Be(60);}
    [Fact] public async Task BreakDeduction_AppliedWhenNoBreakPair(){await using var db=await SeedAsync("two_punch",breakMinutes:30);await AddPunches(db,(9,0),(17,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.TotalWorkMinutes.Should().Be(450);summary.TotalBreakMinutes.Should().Be(30);}
    [Fact] public async Task HalfDay_OnlyWhenThresholdConfigured(){await using var db=await SeedAsync("two_punch",halfDayThreshold:240);await AddPunches(db,(9,0),(12,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendanceSummaries.SingleAsync()).Status.Should().Be("half_day");}
    [Fact] public async Task DirectionAware_InfinitePairsInOut(){await using var db=await SeedAsync("infinite");db.AttendanceLogs.Add(Log(At(9,0),"in"));db.AttendanceLogs.Add(Log(At(12,0),"out"));db.AttendanceLogs.Add(Log(At(13,0),"in"));db.AttendanceLogs.Add(Log(At(17,0),"out"));await db.SaveChangesAsync();await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var pairs=await db.AttendancePunchPairs.OrderBy(x=>x.PairIndex).ToListAsync();pairs.Should().HaveCount(2);pairs[0].DurationMinutes.Should().Be(180);pairs[1].DurationMinutes.Should().Be(240);}
    [Fact] public async Task MissingIn_UseShiftEnd_PairsShiftStartToOrphanOut(){await using var db=await SeedAsync("two_punch","use_shift_end");db.AttendanceLogs.Add(Log(At(17,0),"out"));await db.SaveChangesAsync();await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var pair=await db.AttendancePunchPairs.SingleAsync();pair.InTime.Should().Be(At(9,0));pair.OutTime.Should().Be(At(17,0));(await db.AttendanceSummaries.SingleAsync()).Status.Should().Be("present");}

    // ---------------------------------------------------------------- scheduling rules

    [Fact] public async Task Holiday_NoPunches_IsHolidayNotAbsent(){await using var db=await SeedAsync("two_punch");await SeedHolidayAsync(db);await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.Status.Should().Be("holiday");summary.TotalWorkMinutes.Should().Be(0);}
    [Fact] public async Task Holiday_WithPunches_CountsAllWorkAsOvertime(){await using var db=await SeedAsync("two_punch");await SeedHolidayAsync(db);await AddPunches(db,(9,0),(13,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.Status.Should().Be("holiday");summary.LateMinutes.Should().Be(0);summary.OvertimeMinutes.Should().Be(240);}
    [Fact] public async Task NonWorkingDay_NoPunches_ProducesNoSummary(){await using var db=await SeedAsync("two_punch",workingDays:"1,2,3,4,5");var saturday=new DateOnly(2026,1,17);await Processor(db).ProcessRangeAsync(saturday,saturday,null,default);(await db.AttendanceSummaries.CountAsync()).Should().Be(0);}
    [Fact] public async Task NonWorkingDay_WithPunches_CountsAsUnscheduledWork(){await using var db=await SeedAsync("two_punch",workingDays:"1,2,3,4,5");var saturday=new DateOnly(2026,1,17);db.AttendanceLogs.Add(Log(AtOn(saturday,9,0)));db.AttendanceLogs.Add(Log(AtOn(saturday,11,0)));await db.SaveChangesAsync();await Processor(db).ProcessRangeAsync(saturday,saturday,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.Status.Should().Be("present");summary.LateMinutes.Should().Be(0);summary.OvertimeMinutes.Should().Be(120);}
    [Fact] public async Task EmployeeWithoutShift_IsNotMarkedAbsent(){await using var db=await SeedAsync("two_punch");var employee=await db.Employees.SingleAsync();employee.ShiftId=null;await db.SaveChangesAsync();await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendanceSummaries.CountAsync()).Should().Be(0);}
    [Fact] public async Task Absent_OnScheduledWorkingDay_WithNoPunches(){await using var db=await SeedAsync("two_punch");await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendanceSummaries.SingleAsync()).Status.Should().Be("absent");}

    // ---------------------------------------------------------------- time zone correctness

    [Fact] public async Task Karachi_ShiftBoundaries_AreConvertedFromLocalToUtc(){await using var db=await SeedAsync("two_punch",zone:Karachi);AddLogs(db,KarachiAt(9,15),KarachiAt(17,0));await db.SaveChangesAsync();await Processor(db,Karachi).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.LateMinutes.Should().Be(15);summary.TotalWorkMinutes.Should().Be(465);summary.LateMinutes.Should().NotBe(300);}
    [Fact] public async Task Karachi_NightShift_UsesNextLocalDay(){await using var db=await SeedAsync("two_punch",start:new(22,0),end:new(6,0),zone:Karachi);AddLogs(db,KarachiAt(22,5),KarachiAt(6,10,dayOffset:1));await db.SaveChangesAsync();await Processor(db,Karachi).ProcessRangeAsync(WorkDate,WorkDate,null,default);var summary=await db.AttendanceSummaries.SingleAsync();summary.TotalWorkMinutes.Should().Be(485);summary.LateMinutes.Should().Be(5);}
    [Fact] public async Task UtcZone_BehavesLikeUtc(){await using var db=await SeedAsync("two_punch",zone:TimeZoneInfo.Utc);await AddPunches(db,(9,0),(17,0));await Processor(db,TimeZoneInfo.Utc).ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendanceSummaries.SingleAsync()).TotalWorkMinutes.Should().Be(480);}
    [Fact] public void Dst_SpringForwardGap_IsShiftedForwardSafely(){var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");var utc=TimeZoneResolver.LocalToUtc(zone,new DateOnly(2026,3,8),new TimeOnly(2,30));utc.UtcDateTime.Should().Be(new DateTime(2026,3,8,7,0,0,DateTimeKind.Utc));}
    [Fact] public void Dst_FallBackAmbiguity_PicksEarliestInstant(){var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");var utc=TimeZoneResolver.LocalToUtc(zone,new DateOnly(2026,11,1),new TimeOnly(1,30));utc.UtcDateTime.Should().Be(new DateTime(2026,11,1,5,30,0,DateTimeKind.Utc));}
    [Fact] public void Dst_OvernightShiftWindow_CrossesFallBackOnce(){var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");var (start,end)=TimeZoneResolver.ShiftWindow(zone,new DateOnly(2026,10,31),new TimeOnly(22,0),new TimeOnly(6,0));(end-start).TotalHours.Should().Be(9);}

    // ---------------------------------------------------------------- idempotency and ingestion

    [Fact] public async Task Recompute_IsIdempotent_AndDoesNotDuplicateOutboxEvents(){await using var db=await SeedAsync("two_punch");await AddPunches(db,(9,0),(17,0));var processor=Processor(db);await processor.ProcessRangeAsync(WorkDate,WorkDate,null,default);var pairs=await db.AttendancePunchPairs.CountAsync();var events=await db.OutboxEvents.CountAsync(x=>x.EventType=="AttendanceSummaryUpdated");await processor.ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendancePunchPairs.CountAsync()).Should().Be(pairs);(await db.OutboxEvents.CountAsync(x=>x.EventType=="AttendanceSummaryUpdated")).Should().Be(events);(await db.AttendanceSummaries.CountAsync()).Should().Be(1);}
    [Fact] public async Task Recompute_AfterPunchChanges_ReplacesDerivedPairsOnly(){await using var db=await SeedAsync("two_punch");await AddPunches(db,(9,0),(17,0));var processor=Processor(db);await processor.ProcessRangeAsync(WorkDate,WorkDate,null,default);db.AttendanceLogs.Add(Log(At(18,0)));await db.SaveChangesAsync();await processor.ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendanceLogs.CountAsync()).Should().Be(3);(await db.AttendanceSummaries.SingleAsync()).TotalWorkMinutes.Should().Be(540);(await db.AttendancePunchPairs.CountAsync()).Should().Be(1);}
    [Fact] public async Task StoreAndProcess_DeduplicatesByEventKey(){await using var db=await SeedAsync("two_punch");var processor=Processor(db);var punch=new PunchRecord("E-1",At(9,0),Direction:"in");await processor.StoreAndProcessAsync(DeviceId,[punch],default);await processor.StoreAndProcessAsync(DeviceId,[punch],default);(await db.AttendanceLogs.CountAsync()).Should().Be(1);}
    [Fact] public async Task StoreAndProcess_QuarantinesUnknownEmployeeCodes(){await using var db=await SeedAsync("two_punch");var processor=Processor(db);await processor.StoreAndProcessAsync(DeviceId,[new PunchRecord("UNKNOWN-9",At(9,0),Direction:"in")],default);(await db.AttendanceLogs.CountAsync()).Should().Be(0);(await db.UnmatchedDeviceEvents.CountAsync()).Should().Be(1);}
    [Fact] public async Task QuarantinedEvents_AreRecoveredAfterEmployeeExists(){await using var db=await SeedAsync("two_punch");var processor=Processor(db);await processor.StoreAndProcessAsync(DeviceId,[new PunchRecord("UNKNOWN-9",At(9,0),Direction:"in")],default);db.Employees.Add(new AppEmployee{Id=Guid.NewGuid(),EmpCode="UNKNOWN-9",FullName="New Hire",Status="active",ShiftId=ShiftId});await db.SaveChangesAsync();(await processor.ReprocessQuarantinedAsync(default)).Should().Be(1);(await db.AttendanceLogs.CountAsync()).Should().Be(1);(await db.UnmatchedDeviceEvents.SingleAsync()).ResolvedAt.Should().NotBeNull();}

    // ---------------------------------------------------------------- policy selection

    [Fact] public async Task DepartmentPunchPolicy_IsUsedWhenEmployeeHasNone(){await using var db=await SeedAsync("two_punch");var policy=new AppPunchPolicy{Id=Guid.NewGuid(),Name="Dept four",Type="four_punch",DuplicateWindowSec=60,IncompleteHandling="mark_incomplete"};db.PunchPolicies.Add(policy);db.Departments.Add(new AppDepartment{Id=DepartmentId,Name="Ops",DefaultPunchPolicyId=policy.Id});var employee=await db.Employees.SingleAsync();employee.DepartmentId=DepartmentId;await db.SaveChangesAsync();await AddPunches(db,(9,0),(12,0),(13,0),(17,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendancePunchPairs.CountAsync()).Should().Be(3);}
    [Fact] public async Task EmployeePunchPolicy_OverridesDepartmentPolicy(){await using var db=await SeedAsync("two_punch");var policy=new AppPunchPolicy{Id=Guid.NewGuid(),Name="Employee four",Type="four_punch",DuplicateWindowSec=60,IncompleteHandling="mark_incomplete"};db.PunchPolicies.Add(policy);var employee=await db.Employees.SingleAsync();employee.PunchPolicyId=policy.Id;await db.SaveChangesAsync();await AddPunches(db,(9,0),(12,0),(13,0),(17,0));await Processor(db).ProcessRangeAsync(WorkDate,WorkDate,null,default);(await db.AttendancePunchPairs.CountAsync()).Should().Be(3);}

    // ---------------------------------------------------------------- helpers

    private static PunchProcessor Processor(AppDbContext db, TimeZoneInfo? zone = null)
        => new(db, new FixedTimeZone(zone ?? TimeZoneInfo.Utc), new FixedSettings());

    private static AppAttendanceLog Log(DateTimeOffset at, string direction = "unknown") => new()
    {
        Id = Guid.NewGuid(), EmployeeId = EmployeeId, DeviceId = DeviceId, PunchTime = at,
        VerificationType = "unknown", Direction = direction
    };

    private static DateTimeOffset At(int hour, int minute, int dayOffset = 0)
        => new(WorkDate.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);

    private static DateTimeOffset AtOn(DateOnly date, int hour, int minute)
        => new(date.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.Zero);

    private static DateTimeOffset KarachiAt(int hour, int minute, int dayOffset = 0)
    {
        var local = WorkDate.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, minute));
        return new DateTimeOffset(local, Karachi.GetUtcOffset(local)).ToUniversalTime();
    }

    private static void AddLogs(AppDbContext db, params DateTimeOffset[] times)
        => db.AttendanceLogs.AddRange(times.Select(x => Log(x)));

    private static async Task AddPunches(AppDbContext db, params (int Hour, int Minute)[] punches)
    {
        db.AttendanceLogs.AddRange(punches.Select(x => Log(At(x.Hour, x.Minute))));
        await db.SaveChangesAsync();
    }

    private static async Task SeedHolidayAsync(AppDbContext db)
    {
        var shift = await db.Shifts.SingleAsync();
        shift.HolidayCalendarId = HolidayCalendarId;
        await db.SaveChangesAsync();
        db.HolidayCalendars.Add(new AppHolidayCalendar { Id = HolidayCalendarId, Name = "Pakistan" });
        db.Holidays.Add(new AppHoliday { Id = Guid.NewGuid(), CalendarId = HolidayCalendarId, Date = WorkDate, Name = "Test holiday" });
        await db.SaveChangesAsync();
    }

    private static async Task<AppDbContext> SeedAsync(string type, string handling = "mark_incomplete",
        TimeOnly? start = null, TimeOnly? end = null, int graceMinutes = 0, int breakMinutes = 0,
        int halfDayThreshold = 0, string? workingDays = null, TimeZoneInfo? zone = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var db = new AppDbContext(options);
        var shift = new AppShift
        {
            Id = ShiftId, Name = "Test", StartTime = start ?? new TimeOnly(9, 0), EndTime = end ?? new TimeOnly(17, 0),
            GraceMinutes = graceMinutes, BreakMinutes = breakMinutes, HalfDayThresholdMinutes = halfDayThreshold,
            WorkingDays = workingDays
        };
        db.Shifts.Add(shift);
        db.Employees.Add(new AppEmployee { Id = EmployeeId, EmpCode = "E-1", FullName = "Test Employee", Status = "active", ShiftId = ShiftId, Shift = shift });
        db.PunchPolicies.Add(new AppPunchPolicy
        {
            Id = Guid.NewGuid(), Name = "Test policy", Type = type, DuplicateWindowSec = 60,
            IncompleteHandling = handling, IsDefault = true
        });
        db.Devices.Add(new AppDevice { Id = DeviceId, Name = "Test", Brand = "zkteco", IpAddress = "127.0.0.1", Port = 4370, Protocol = "tcp" });
        await db.SaveChangesAsync();
        _ = zone;
        return db;
    }

    private sealed class FixedTimeZone(TimeZoneInfo zone) : IInstallationTimeZone
    {
        public Task<TimeZoneInfo> GetAsync(CancellationToken cancellationToken = default) => Task.FromResult(zone);
    }

    private sealed class FixedSettings : ISystemSettingsService
    {
        public Task<SystemSettingsDto> GetAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new SystemSettingsDto("Test", "UTC", null, null, "15 0 * * *", 3, 15, "0 23 * * *", "backups", 30, 30, 24));
        public Task<string> GetTimeZoneIdAsync(CancellationToken cancellationToken = default) => Task.FromResult("UTC");
        public Task<Guid?> GetDefaultPunchPolicyIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);
        public Task<Guid?> GetDefaultShiftIdAsync(CancellationToken cancellationToken = default) => Task.FromResult<Guid?>(null);
        public Task<int> GetLicenseWarningDaysAsync(CancellationToken cancellationToken = default) => Task.FromResult(15);
        public Task<SystemSettingsDto> SaveAsync(SaveSystemSettingsRequest request, CancellationToken cancellationToken = default) => GetAsync(cancellationToken);
        public Task EnsureDefaultsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
