using Core.DTO.EventAPI;
using Core.Model.Profiles;
using Core.Components.Database;
using Xunit;
using FluentAssertions;
using Core.Tests.Setup;
using Core.Model.Events;
using MongoDB.Bson;
using MongoDB.Driver;
using Core.Model.Events.Recurrence;
using Amazon.S3.Model;
using Core.Model.Util.Extensions;

namespace Core.Tests.Services.Events.Recurrence;

[Collection("DatabaseTests")]
public class UpdateAllSequenceTests(MongoDbFixture fixture) : RecurrentEventTestBase(fixture) {

  #region exceptions

  [SkippableFact]
  public async Task UpdateAllTheSequence_ShouldThrow_WhenUpdateTypeIsInvalid() {
    // ARRANGE
    var request = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.ThisInstance, // Wrong type for this method
      InstanceId = "any_id",
      MasterEventId = ObjectId.GenerateNewId().ToString()
    };

    // ACT & ASSERT
    await Assert.ThrowsAsync<InvalidOperationException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(request, _creatorProfile));
  }

  [SkippableFact]
  public async Task UpdateAllTheSequence_ShouldThrow_NoUpdatesWereMade() {
    // ARRANGE
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    var updateDto = GetUpdateDto(
			oldMaster.Id,
			startTime,
    	RecurrentUpdateType.AllTheSequence
		);

    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile));

    var updateDto3 = GetUpdateDto(
			oldMaster.Id,
			startTime,
    	RecurrentUpdateType.AllTheSequence,
			updateStartTime: startTime,
      endTime: startTime.AddHours(1)
		);

    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDto3, _creatorProfile));
  }

  [SkippableFact]
  public async Task UpdateRecurrentEventInstance_ShouldThrow_WhenDatesShiftToDifferentDayInLocalTimeZone() {
    // ARRANGE
    // Using UTC+9 (Tokyo) to create a clear offset from UTC midnight.
    var timeZoneId = "Tokyo Standard Time";

    // Base Start Time: 2026-07-05 12:00:00 UTC
    // Local Tokyo Time: 2026-07-05 21:00:00 (9:00 PM)
    // Local Midnight boundary for July 5th in UTC: 2026-07-04 15:00:00 UTC to 2026-07-05 14:59:59 UTC
    var startTimeUtc = new DateTimeOffset(2026, 7, 5, 12, 0, 0, TimeSpan.Zero);
    var endTimeUtc = startTimeUtc.AddHours(1); // 2026-07-05 13:00:00 UTC (22:00 Local)

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(timeZone: timeZoneId, start: startTimeUtc, end: endTimeUtc);

    // Generate instanceId
    var datePart = startTimeUtc.ToString("yyyyMMddTHHmmssZ");
    var instanceId = $"{oldMaster.Id}_{datePart}";

    // ACT & ASSERT

    // 1. Both shift to the PREVIOUS day in local time.
    // Start: Local July 4th 22:00 | End: Local July 4th 23:00
    var updateDto1 = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.AllTheSequence,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = instanceId,
      StartTime = new DateTimeOffset(2026, 7, 4, 13, 0, 0, TimeSpan.Zero),
      EndTime = new DateTimeOffset(2026, 7, 4, 14, 0, 0, TimeSpan.Zero)
    };
    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDto1, _creatorProfile));

    // 2. Both shift to the NEXT day in local time.
    // Start: Local July 6th 01:00 | End: Local July 6th 02:00
    var updateDto2 = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.AllTheSequence,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = instanceId,
      StartTime = new DateTimeOffset(2026, 7, 5, 16, 0, 0, TimeSpan.Zero),
      EndTime = new DateTimeOffset(2026, 7, 5, 17, 0, 0, TimeSpan.Zero)
    };
    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDto2, _creatorProfile));

    // 3. Start is valid (July 5), but End spills to the NEXT day in local time.
    // Start: Local July 5th 23:00 | End: Local July 6th 00:30
    var updateDto3 = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.AllTheSequence,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = instanceId,
      StartTime = new DateTimeOffset(2026, 7, 5, 14, 0, 0, TimeSpan.Zero),
      EndTime = new DateTimeOffset(2026, 7, 5, 15, 30, 0, TimeSpan.Zero)
    };
    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDto3, _creatorProfile));

    // 4. Start begins PREVIOUS day, but End is valid (July 5) in local time.
    // Start: Local July 4th 23:00 | End: Local July 5th 01:00
    var updateDto4 = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.AllTheSequence,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = instanceId,
      StartTime = new DateTimeOffset(2026, 7, 4, 14, 0, 0, TimeSpan.Zero),
      EndTime = new DateTimeOffset(2026, 7, 4, 16, 0, 0, TimeSpan.Zero)
    };
    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDto4, _creatorProfile));

    // 5. Spanning completely out of bounds: Starts previous day, ends next day.
    // Start: Local July 4th 23:00 | End: Local July 6th 01:00
    var updateDto5 = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.AllTheSequence,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = instanceId,
      StartTime = new DateTimeOffset(2026, 7, 4, 14, 0, 0, TimeSpan.Zero),
      EndTime = new DateTimeOffset(2026, 7, 5, 16, 0, 0, TimeSpan.Zero)
    };
    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDto5, _creatorProfile));
  }

  [SkippableFact]
  public async Task UpdateAllTheSequence_ShouldThrow_WhenTimesUpdatedFromPastEvent() {

    // Generated

    // ARRANGE
    // Start 5 days ago so it is strictly in the past day-wise
    var startTime = DateTimeOffset.UtcNow.AddDays(-5);

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    // Generate ID for the FIRST instance (from 5 days ago)
    var recurrencyId = startTime.ToString("yyyyMMddTHHmmssZ");
    var instanceId = $"{oldMaster.Id}_{recurrencyId}";

    // Attempting to update the Time from a past instance
    var updateDtoStartTime = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.AllTheSequence,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = instanceId,
      StartTime = startTime.AddHours(2),
      EndTime = startTime.AddHours(3)
    };

    // ACT & ASSERT
    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDtoStartTime, _creatorProfile));

    // Detached

    // Detach the first instance from 5 days ago (allowed since we aren't shifting AllTheSequence times yet)
    var detachDto = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.ThisInstance,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = instanceId,
      Title = "Past Standup (Detached)"
    };
    var detachedResult = await _recurrentUpdateService.UpdateRecurrentEvent(detachDto, _creatorProfile);

    // Attempt to update Time for AllTheSequence via the past detached instance
    var updateDto = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.AllTheSequence,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = detachedResult.Id.ToString(),
      StartTime = startTime.AddHours(2),
      EndTime = startTime.AddHours(3)
    };

    // ACT & ASSERT
    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile));
  }

  [SkippableFact]
  public async Task UpdateAllTheSequence_ShouldThrow_WhenTimesUpdatedFromNonFirstInstance() {

    // Generated

    // ARRANGE
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    // Generate a valid InstanceId for a NON-FIRST occurrence (e.g., 2 weeks later)
    var datePart = startTime.AddDays(14).ToString("yyyyMMddTHHmmssZ");
    var instanceId = $"{oldMaster.Id}_{datePart}";

    // Attempting to update the StartTime from a non-first instance
    var updateDtoStartTime = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.AllTheSequence,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = instanceId,
      StartTime = startTime.AddHours(2),
      EndTime = startTime.AddHours(3)
    };

    // ACT & ASSERT
    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDtoStartTime, _creatorProfile));

    // Detached

    // ARRANGE
    // Mock a detached instance by detaching it via the service
    var detachDto = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.ThisInstance,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = instanceId,
      Title = "Weekly Yoga (Detached)"
    };

    var detachedResult = await _recurrentUpdateService.UpdateRecurrentEvent(detachDto, _creatorProfile);

    // The DTO receives the ObjectId of the detached event, NOT the generated string format
    var updateDto = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.AllTheSequence,
      MasterEventId = oldMaster.Id.ToString(),
      InstanceId = detachedResult.Id.ToString(),
      StartTime = startTime.AddHours(2),
      EndTime = startTime.AddHours(3)
    };

    // ACT & ASSERT
    // This ensures your service looks up the detached event, extracts its internal RecurrencyInstanceId,
    // realizes it is not the first occurrence, and blocks the date update.
    await Assert.ThrowsAsync<ArgumentException>(() =>
        _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile));
  }

  #endregion

  #region Current generated

  #region first instance

  [SkippableFact]
  public async Task UpdateAllTheSequenceGeneratedFirstInstance_ShouldSucceed_WithNewTitle() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster,oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    // Generate other detached events
    var (detached1, profileEvent1) = await BuildDetachedEvent(startTime.AddDays(14),	oldMaster.Id.ToString(),	"Modified Yoga Session 1");
		var (detached2, profileEvent2) = await BuildDetachedEvent(startTime.AddDays(28),	oldMaster.Id.ToString(),	"Modified Yoga Session 2", description: "Description 2");

    // ACT
		var updateDto = GetUpdateDto(
      oldMaster.Id,
      startTime,
      RecurrentUpdateType.AllTheSequence,
      title: "Modified Yoga Session"
    );

    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			newMaster.Id,
			"Modified Yoga Session",
			oldMaster.StartTime,
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Don't forget the mat!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: DetachedInstances
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detached1.Id,
				newMaster.Title,
				detached1.StartTime,
				detached1.EndTime,
				detached1.RecurrencyInstanceId!,
				profileEvent1.Confirmed,
				profileEvent1.Role,
				null
			),
			(
				detached2.Id,
				newMaster.Title,
				detached2.StartTime,
				detached2.EndTime,
				detached2.RecurrencyInstanceId!,
				profileEvent2.Confirmed,
				profileEvent2.Role,
				"Description 2"
			)
		);
  }

  [SkippableFact]
  public async Task UpdateAllTheSequenceGeneratedFirstInstance_ShouldSucceed_WithNewDescription() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end:	startTime.AddHours(1) );

    // Generate other detached events
    var (detached1, profileEvent1) = await BuildDetachedEvent(startTime.AddDays(14),	oldMaster.Id.ToString(),	"Modified Yoga Session 1");
		var (detached2, profileEvent2) = await BuildDetachedEvent(startTime.AddDays(28),	oldMaster.Id.ToString(),	"Modified Yoga Session 2", description: "Description 2");

		// ACT
		var updateDto = GetUpdateDto(oldMaster.Id, startTime, RecurrentUpdateType.AllTheSequence,
      description: "Bring your own mat today!"
    );

    await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			oldMaster.Id.ToString(),
			"Weekly Yoga",
			startTime,
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Bring your own mat today!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: DetachedInstances
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detached1.Id,
				detached1.Title,
				detached1.StartTime,
				detached1.EndTime,
				detached1.RecurrencyInstanceId!,
				profileEvent1.Confirmed,
				profileEvent1.Role,
				"Bring your own mat today!"
			),
			(
				detached2.Id,
				detached2.Title,
				detached2.StartTime,
				detached2.EndTime,
				detached2.RecurrencyInstanceId!,
				profileEvent2.Confirmed,
				profileEvent2.Role,
				"Bring your own mat today!"
			)
		);
  }

  [SkippableFact]
  public async Task UpdateAllTheSequenceGeneratedFirstInstance_ShouldSucceed_WithBothTimeUpdate() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end:	startTime.AddHours(1));

    // Generate other detached events
    var(detached1, profileEvent1) = await BuildDetachedEvent(startTime.AddDays(14),	oldMaster.Id.ToString(), updateStartTime: startTime.AddDays(14).AddHours(1),	endTime: startTime.AddDays(14).AddHours(2));
		var(detached2, profileEvent2) = await BuildDetachedEvent(startTime.AddDays(28),	oldMaster.Id.ToString(), updateStartTime: startTime.AddDays(28).AddHours(-2),	endTime: startTime.AddDays(28).AddHours(-1));

		var updateDto = GetUpdateDto(oldMaster.Id, startTime, RecurrentUpdateType.AllTheSequence,
     	updateStartTime: startTime.AddHours(4),
      endTime: startTime.AddHours(5)
    );

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			oldMaster.Id.ToString(),
			oldMaster.Title,
			startTime,
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Don't forget the mat!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: DetachedInstances
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detached1.Id,
				oldMaster.Title,
				newMaster.StartTime.AddDays(14),
				newMaster.EndTime.AddDays(14),
				newMaster.StartTime.AddDays(14).ToString("yyyyMMddTHHmmssZ"),
				profileEvent1.Confirmed,
				profileEvent1.Role,
				"Don't forget the mat!"
			),
			(
				detached2.Id,
				oldMaster.Title,
				newMaster.StartTime.AddDays(28),
				newMaster.EndTime.AddDays(28),
				newMaster.StartTime.AddDays(28).ToString("yyyyMMddTHHmmssZ"),
				profileEvent2.Confirmed,
				profileEvent2.Role,
				"Don't forget the mat!"
			)
		);
  }

  #endregion

  #region n-th instance
  [SkippableFact]
  public async Task UpdateAllTheSequenceGeneratedNthInstance_ShouldSucceed_WithNewTitle() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var(oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    // Generate other detached events
		var (detached1, profileEvent1) = await BuildDetachedEvent(startTime.AddDays(14),	oldMaster.Id.ToString(), title: "Modified Yoga Session 1");
    var (detached2, profileEvent2) = await BuildDetachedEvent(startTime.AddDays(28),	oldMaster.Id.ToString(), title: "Modified Yoga Session 2", description: "Description 2");

		var updateDto = GetUpdateDto(oldMaster.Id, startTime.AddDays(21), RecurrentUpdateType.AllTheSequence,
      title: "Modified Yoga Session"
    );

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			newMaster.Id,
			"Modified Yoga Session",
			oldMaster.StartTime,
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Don't forget the mat!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: DetachedInstances
		await AssertDetachedInstancesAndCollection(
			newMaster.Id,
			(
				detached1.Id,
				"Modified Yoga Session",
				startTime.AddDays(14),
				startTime.AddDays(14).AddHours(1),
				detached1.RecurrencyInstanceId!,
				profileEvent1.Confirmed,
				profileEvent1.Role,
				"Don't forget the mat!"
			),
			(
				detached2.Id,
				"Modified Yoga Session",
				startTime.AddDays(28),
				startTime.AddDays(28).AddHours(1),
				detached2.RecurrencyInstanceId!,
				profileEvent2.Confirmed,
				profileEvent2.Role,
				"Description 2"
			)
		);
  }

  [SkippableFact]
  public async Task UpdateAllTheSequenceGeneratedNthInstance_ShouldSucceed_WithNewDescription() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    // Generate other detached events
		var (detached1, profileEvent1) = await BuildDetachedEvent(startTime.AddDays(14),	oldMaster.Id.ToString(), title: "Modified Yoga Session 1");
    var (detached2, profileEvent2) = await BuildDetachedEvent(startTime.AddDays(28),	oldMaster.Id.ToString(), title: "Modified Yoga Session 2", description: "Description 2");

		var updateDto = GetUpdateDto(
      oldMaster.Id,
      startTime.AddDays(21),
      RecurrentUpdateType.AllTheSequence,
      description: "Bring your own mat today!"
    );

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			newMaster.Id,
			"Weekly Yoga",
			startTime,
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Bring your own mat today!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

		await AssertDetachedInstancesAndCollection(
			newMaster.Id,
			(
				detached1.Id,
				"Modified Yoga Session 1",
				startTime.AddDays(14),
				startTime.AddDays(14).AddHours(1),
				detached1.RecurrencyInstanceId!,
				profileEvent1.Confirmed,
				profileEvent1.Role,
				"Bring your own mat today!"
			),
			(
				detached2.Id,
				"Modified Yoga Session 2",
				startTime.AddDays(28),
				startTime.AddDays(28).AddHours(1),
				detached2.RecurrencyInstanceId!,
				profileEvent2.Confirmed,
				profileEvent2.Role,
				"Bring your own mat today!"
			)
		);

  }

	// no time update, only for the first
  #endregion

  #endregion

  #region Current detached

  #region first instance

  [SkippableFact]
  public async Task UpdateAllTheSequenceDetachedFirstInstance_ShouldSucceed_WithNewTitle() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start:	startTime, end:startTime.AddHours(1));

    // Generated this detached instance
    var (previousEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), "Created Yoga Session");

		// Generate other detached events
		var (detached1, profileEvent1) = await BuildDetachedEvent(startTime.AddDays(14),	oldMaster.Id.ToString(), title: "Modified Yoga Session 1");
    var (detached2, profileEvent2) = await BuildDetachedEvent(startTime.AddDays(28),	oldMaster.Id.ToString(), title: "Modified Yoga Session 2", description: "Description 2");

		var updateDto = GetUpdateDto(oldMaster.Id, startTime, RecurrentUpdateType.AllTheSequence,
      title: "Modified Yoga Session"
    );

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			newMaster.Id,
			"Modified Yoga Session",
			oldMaster.StartTime,
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Don't forget the mat!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: Event
		await AssertDetachedInstancesAndCollection(
			newMaster.Id,
			(
				previousEvent.Id,
				"Modified Yoga Session",
				startTime,
				startTime.AddHours(1),
				previousEvent.RecurrencyInstanceId!,
				profileEvent.Confirmed,
				profileEvent.Role,
				"Don't forget the mat!"
			),
			(
				detached1.Id,
				"Modified Yoga Session",
				startTime.AddDays(14),
				startTime.AddDays(14).AddHours(1),
				detached1.RecurrencyInstanceId!,
				profileEvent1.Confirmed,
				profileEvent1.Role,
				"Don't forget the mat!"
			),
			(
				detached2.Id,
				"Modified Yoga Session",
				startTime.AddDays(28),
				startTime.AddDays(28).AddHours(1),
				detached2.RecurrencyInstanceId!,
				profileEvent2.Confirmed,
				profileEvent2.Role,
				"Description 2"
			)
		);
  }

  [SkippableFact]
  public async Task UpdateAllTheSequenceDetachedFirstInstance_ShouldSucceed_WithNewDescription() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    var (previousEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), description: "description");

    // Generate detached events
	  var (detached1, profileEvent1) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), title: "Modified Yoga Session 1");
		var (detached2, profileEvent2) = await BuildDetachedEvent(startTime.AddDays(28), oldMaster.Id.ToString(), title: "Modified Yoga Session 2", description: "Description 2");

		var updateDto = GetUpdateDto(oldMaster.Id, startTime, RecurrentUpdateType.AllTheSequence,
      description: "Bring your own mat today!"
    );

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			newMaster.Id,
			"Weekly Yoga",
			oldMaster.StartTime,
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Bring your own mat today!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: Event
		await AssertDetachedInstancesAndCollection(
			newMaster.Id,
			(
				previousEvent.Id,
				"Weekly Yoga",
				startTime,
				startTime.AddHours(1),
				previousEvent.RecurrencyInstanceId!,
				profileEvent.Confirmed,
				profileEvent.Role,
				"Bring your own mat today!"
			),
			(
				detached1.Id,
				"Modified Yoga Session 1",
				startTime.AddDays(14),
				startTime.AddDays(14).AddHours(1),
				detached1.RecurrencyInstanceId!,
				profileEvent1.Confirmed,
				profileEvent1.Role,
				"Bring your own mat today!"
			),
			(
				detached2.Id,
				"Modified Yoga Session 2",
				startTime.AddDays(28),
				startTime.AddDays(28).AddHours(1),
				detached2.RecurrencyInstanceId!,
				profileEvent2.Confirmed,
				profileEvent2.Role,
				"Bring your own mat today!"
			)
		);
  }

  [SkippableFact]
  public async Task UpdateAllTheSequenceDetachedFirstInstance_ShouldSucceed_WithBothTimeUpdate() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    var (previousEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), title: "Created Yoga Session");

    // Generate other detached events
    var (detached1, profileEvent1) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), updateStartTime: startTime.AddDays(14).AddHours(1), endTime: startTime.AddDays(14).AddHours(2));
		var (detached2, profileEvent2) = await BuildDetachedEvent(startTime.AddDays(28), oldMaster.Id.ToString(), updateStartTime: startTime.AddDays(28).AddHours(-2), endTime: startTime.AddDays(28).AddHours(-1));

    var updateDto = GetUpdateDto(oldMaster.Id, startTime, RecurrentUpdateType.AllTheSequence,
      updateStartTime: startTime.AddHours(4),
      endTime: startTime.AddHours(5)
		);

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			newMaster.Id,
			"Weekly Yoga",
			startTime.AddHours(4),
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Don't forget the mat!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

		await AssertDetachedInstancesAndCollection(
			newMaster.Id,
			(
				previousEvent.Id,
				"Weekly Yoga",
				startTime.AddHours(4),
				startTime.AddHours(5),
				previousEvent.RecurrencyInstanceId!,
				profileEvent.Confirmed,
				profileEvent.Role,
				"Don't forget the mat!"
			),
			(
				detached1.Id,
				"Weekly Yoga",
				startTime.AddDays(14).AddHours(4),
				startTime.AddDays(14).AddHours(5),
				detached1.RecurrencyInstanceId!,
				profileEvent1.Confirmed,
				profileEvent1.Role,
				"Don't forget the mat!"
			),
			(
				detached2.Id,
				"Weekly Yoga",
				startTime.AddDays(28).AddHours(4),
				startTime.AddDays(28).AddHours(5),
				detached2.RecurrencyInstanceId!,
				profileEvent2.Confirmed,
				profileEvent2.Role,
				"Don't forget the mat!"
			)
		);
  }

  #endregion

  #region n-th instance

  [SkippableFact]
  public async Task UpdateAllTheSequenceDetachedNthInstance_ShouldSucceed_WithNewTitle() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end:  startTime.AddHours(1));

    var (previousEvent, profileEvent) = await BuildDetachedEvent(startTime.AddDays(21), oldMaster.Id.ToString(), "Created Yoga Session");

    // Generate detached events
    var (detachedBefore, profileEventBefore) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), title: "Modified Yoga Session 1");
		var (detachedAfter, profileEventAfter) = await BuildDetachedEvent(startTime.AddDays(28), oldMaster.Id.ToString(), title: "Modified Yoga Session 2", description: "Description 2");

		var updateDto = GetUpdateDto(oldMaster.Id, startTime,	RecurrentUpdateType.AllTheSequence,
			title: "Modified Yoga Session"
		);

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
    await AssertMaster(
			newMaster.Id,
			"Modified Yoga Session",
			startTime,
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Don't forget the mat!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: The Event document
		await AssertDetachedInstancesAndCollection(
			newMaster.Id,
			(
				previousEvent.Id,
				newMaster.Title,
				previousEvent.StartTime,
				previousEvent.EndTime,
				previousEvent.RecurrencyInstanceId!,
				profileEvent.Confirmed,
				profileEvent.Role,
				"Don't forget the mat!"
			),
			(
				detachedBefore.Id,
				newMaster.Title,
				detachedBefore.StartTime,
				detachedBefore.EndTime,
				detachedBefore.RecurrencyInstanceId!,
				profileEventBefore.Confirmed,
				profileEventBefore.Role,
				"Don't forget the mat!"
			),
			(
				detachedAfter.Id,
				newMaster.Title,
				detachedAfter.StartTime,
				detachedAfter.EndTime,
				detachedAfter.RecurrencyInstanceId!,
				profileEventAfter.Confirmed,
				profileEventAfter.Role,
				"Description 2"
			)
		);
  }

  [SkippableFact]
  public async Task UpdateAllTheSequenceDetachedNthInstance_ShouldSucceed_WithNewDescription() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		var (previousEvent, profileEvent) = await BuildDetachedEvent(startTime.AddDays(21), oldMaster.Id.ToString(), description: "description");


    // Generate detached events
		var (detachedBefore, profileEventBefore) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), title: "Modified Yoga Session 1");
		var (detachedAfter, profileEventAfter) = await BuildDetachedEvent(startTime.AddDays(28), oldMaster.Id.ToString(), title: "Modified Yoga Session 2", description: "Description 2");

    var updateDto = GetUpdateDto ( oldMaster.Id, startTime.AddDays(21), RecurrentUpdateType.AllTheSequence,
      description: "Bring your own mat today!"
		);

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
    await AssertMaster(
			newMaster.Id,
			oldMaster.Title,
			startTime,
			1,
			oldMaster.RecurrenceEnd,
			oldMaster.RecurrenceRule,
			"Bring your own mat today!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: Detached's EventDetails
		await AssertDetachedInstancesAndCollection(
			newMaster.Id,
			(
				previousEvent.Id,
				previousEvent.Title,
				previousEvent.StartTime,
				previousEvent.EndTime,
				previousEvent.RecurrencyInstanceId!,
				profileEvent.Confirmed,
				profileEvent.Role,
				"Bring your own mat today!"
			),
			(
				detachedBefore.Id,
				detachedBefore.Title,
				detachedBefore.StartTime,
				detachedBefore.EndTime,
				detachedBefore.RecurrencyInstanceId!,
				profileEventBefore.Confirmed,
				profileEventBefore.Role,
				"Bring your own mat today!"
			),
			(
				detachedAfter.Id,
				detachedAfter.Title,
				detachedAfter.StartTime,
				detachedAfter.EndTime,
				detachedAfter.RecurrencyInstanceId!,
				profileEventAfter.Confirmed,
				profileEventAfter.Role,
				"Bring your own mat today!"
			)
		);
  }

	// no time update, only for the first
  #endregion

  #endregion

  #region RecurrenceRule

  [SkippableFact]
  public async Task UpdateAllTheSequence_ShouldThrow_WhenRecurrenceRuleFromPastEvent() {
    var startTime = DateTimeOffset.UtcNow.AddDays(-5);

    // Generated
    var (oldMaster, profileEvent) = await BuildMasterAsync(rrule: "FREQ=DAILY;COUNT=10", start: startTime, end: startTime.AddHours(1));

		var updateDto = GetUpdateDto(oldMaster.Id, startTime, RecurrentUpdateType.AllTheSequence,
			recurrenceRule: "FREQ=DAILY;COUNT=11"
		);

    // ACT & ASSERT
    await Assert.ThrowsAsync<ArgumentException>(() => _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile));

    // Detached
    var (detachedEvent, profileDetachedEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), title: "Past Standup (Detached)");

		var updateDtoDetached = GetUpdateDto(oldMaster.Id, startTime, RecurrentUpdateType.AllTheSequence,
			recurrenceRule: "FREQ=DAILY;COUNT=12"
		);

    // ACT & ASSERT
    await Assert.ThrowsAsync<ArgumentException>(() => _recurrentUpdateService.UpdateRecurrentEvent(updateDtoDetached, _creatorProfile));
  }

  [SkippableFact]
  public async Task UpdateAllTheSequence_ShouldThrow_WhenRecurrenceRuleFromNonFirstInstance() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		// Generated
    var updateDto = GetUpdateDto(oldMaster.Id, startTime.AddDays(14), RecurrentUpdateType.AllTheSequence,
      recurrenceRule: "FREQ=WEEKLY;INTERVAL=2"
		);

    // ACT & ASSERT
    await Assert.ThrowsAsync<ArgumentException>(() => _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile));

    // Detached

    // ARRANGE
    var detachedResult = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), "Weekly Yoga (Detached)");

    var updateDetachedDto = GetUpdateDto(oldMaster.Id, startTime.AddDays(14), RecurrentUpdateType.AllTheSequence,
			recurrenceRule: "FREQ=WEEKLY;INTERVAL=2"
		);

    // ACT & ASSERT
    await Assert.ThrowsAsync<ArgumentException>(() => _recurrentUpdateService.UpdateRecurrentEvent(updateDetachedDto, _creatorProfile));
  }

  [SkippableFact]
  public async Task UpdateAllTheSequence_ShouldSucceed_WithRecurrencyRuleUntilUpdate() {
    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();
    var recurrenceEnd = startTime.AddDays(21);

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    // Generate other detached events
		var (detachedBefore, profileEventBefore) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), updateStartTime: startTime.AddDays(14).AddHours(1), endTime: startTime.AddDays(14).AddHours(2) );
		var (detachedAfter, profileEventAfter) = await BuildDetachedEvent(startTime.AddDays(28), oldMaster.Id.ToString(), updateStartTime: startTime.AddDays(28).AddHours(-2), endTime: startTime.AddDays(28).AddHours(-1) );

		var updateDto = GetUpdateDto(oldMaster.Id, startTime,	RecurrentUpdateType.AllTheSequence,
			recurrenceRule: $"FREQ=WEEKLY;INTERVAL=1;UNTIL={recurrenceEnd:yyyyMMdd'T'HHmmss'Z'}"
		);

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			newMaster.Id,
			oldMaster.Title,
			startTime,
			1,
			recurrenceEnd,
			$"FREQ=WEEKLY;INTERVAL=1;UNTIL={recurrenceEnd:yyyyMMdd'T'HHmmss'Z'}",
			"Don't forget the mat!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: DetachedInstances Collection
		await AssertDetachedInstancesAndCollection(
			newMaster.Id,
			(
				detachedBefore.Id,
				newMaster.Title,
				detachedBefore.StartTime,
				detachedBefore.EndTime,
				detachedBefore.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Don't forget the mat!"
			)
		);
  }

  // TODO
  // COUNT instead of UNTIL

  [SkippableFact]
  public async Task UpdateAllTheSequence_ShouldSucceed_WithRecurrencyRuleHeavyUpdate() {

    var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

    var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

    //Generate detached
		var (detachedEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), title: "Detached Title");

    // Generate other detached events
		var (detachedBefore, profileEventBefore) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(),
			updateStartTime: startTime.AddDays(14).AddHours(1),
			endTime: startTime.AddDays(14).AddHours(2)
		);

		var (detachedAfter, profileEventAfter) = await BuildDetachedEvent(startTime.AddDays(28), oldMaster.Id.ToString(),
			updateStartTime: startTime.AddDays(28).AddHours(-2),
			endTime: startTime.AddDays(28).AddHours(-1)
		);

    var updateDto = GetUpdateDto(oldMaster.Id, startTime, RecurrentUpdateType.AllTheSequence,
      recurrenceRule: "FREQ=WEEKLY;INTERVAL=2"
		);

    // ACT
    var newMaster = await _recurrentUpdateService.UpdateRecurrentEvent(updateDto, _creatorProfile);

    // ASSERT: Master
		await AssertMaster(
			newMaster.Id,
			oldMaster.Title,
			oldMaster.StartTime,
			1,
			oldMaster.RecurrenceEnd,
			"FREQ=WEEKLY;INTERVAL=2",
			"Don't forget the mat!",
			oldMasterProfileEvent,
			oldMaster.TimeZone
		);

    // ASSERT: detached has beed deleted
		await AssertDetachedInstancesAndCollection(
			newMaster.Id
		);
  }

  #endregion

}