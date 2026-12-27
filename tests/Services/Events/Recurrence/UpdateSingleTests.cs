using Core.DTO.EventAPI;
using Core.Components.Database;
using Xunit;
using FluentAssertions;
using Core.Tests.Setup;
using MongoDB.Bson;
using MongoDB.Driver;
using Core.Model.Events.Recurrence;
using Core.Model.Util.Extensions;
using System.ComponentModel.DataAnnotations;

namespace Core.Tests.Services.Events.Recurrence;

[Collection("DatabaseTests")]
public class UpdateSingleTests(MongoDbFixture fixture) : RecurrentEventTestBase(fixture) {

	#region exceptions

	[SkippableFact]
	public async Task UpdateSingleInstance_ShouldThrow_WhenUpdateTypeIsInvalid() {
		// ARRANGE
		var request = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.AllTheSequence, // Wrong type for this method
			InstanceId = "any_id",
			MasterEventId = ObjectId.GenerateNewId().ToString()
		};

		// ACT & ASSERT
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
				_recurrentUpdateService.UpdateSingleInstance(request, _creatorProfile));

		// ARRANGE
		var request1 = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisAndAllFollowing, // Wrong type for this method
			InstanceId = "any_id",
			MasterEventId = ObjectId.GenerateNewId().ToString()
		};

		// ACT & ASSERT
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			_recurrentUpdateService.UpdateSingleInstance(request1, _creatorProfile));
	}

	[SkippableFact]
	public async Task UpdateSingleInstance_ShouldThrow_WhenRecurrenceRuleIsProvided() {
		await Assert.ThrowsAsync<ValidationException>(() => BuildDetachedEvent(DateTimeOffset.UtcNow, ObjectId.GenerateNewId().ToString(), recurrenceRule: "FREQ=DAILY"));
	}

	[SkippableFact]
	public async Task UpdateSingleInstance_ShouldThrow_NoUpdatesWereMade() {
		// ARRANGE
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		var datePart = startTime.AddDays(21).ToString("yyyyMMddTHHmmssZ");
		var instanceId = $"{oldMaster.Id}_{datePart}";

		var updateDto = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = oldMaster.Id.ToString(),
			InstanceId = instanceId
		};

		await Assert.ThrowsAsync<ArgumentException>(() =>
			_recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile));

		var updateDto3 = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = oldMaster.Id.ToString(),
			InstanceId = instanceId,
			StartTime = startTime.AddDays(21),
			EndTime = startTime.AddDays(21).AddHours(1)
		};

		await Assert.ThrowsAsync<ArgumentException>(() =>
			_recurrentUpdateService.UpdateSingleInstance(updateDto3, _creatorProfile));

		var updateDto4 = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = oldMaster.Id.ToString().ToString(),
			InstanceId = instanceId,
			StartTime = null,
			EndTime = startTime.AddDays(21).AddHours(1)
		};

		await Assert.ThrowsAsync<ArgumentException>(() =>
			_recurrentUpdateService.UpdateSingleInstance(updateDto4, _creatorProfile));

		var updateDto5 = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = oldMaster.Id.ToString().ToString(),
			InstanceId = instanceId,
			StartTime = startTime.AddDays(21),
			EndTime = null
		};

		await Assert.ThrowsAsync<ArgumentException>(() =>
			_recurrentUpdateService.UpdateSingleInstance(updateDto5, _creatorProfile));
	}

	[SkippableFact]
	public async Task UpdateSingleInstance_ShouldThrow_EmptyTitle() {
		// ARRANGE
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		await Assert.ThrowsAsync<ValidationException>(() => BuildDetachedEvent(startTime, ObjectId.GenerateNewId().ToString(), title: ""));
	}

	[SkippableFact]
	public async Task UpdateRecurrentEvent_ShouldThrow_WithWrongTime() {
		// ARRANGE
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		// only start
		await Assert.ThrowsAsync<ValidationException>(() => BuildDetachedEvent(startTime, ObjectId.GenerateNewId().ToString(), updateStartTime: startTime.AddHours(4)));

		//only end
		await Assert.ThrowsAsync<ValidationException>(() => BuildDetachedEvent(startTime, ObjectId.GenerateNewId().ToString(), endTime: startTime.AddHours(3)));

		//end is before start
		await Assert.ThrowsAsync<ValidationException>(() => BuildDetachedEvent(startTime, ObjectId.GenerateNewId().ToString(), updateStartTime: startTime, endTime: startTime.AddHours(-2)));

		// end is equal start
		await Assert.ThrowsAsync<ValidationException>(() => BuildDetachedEvent(startTime, ObjectId.GenerateNewId().ToString(), updateStartTime: startTime, endTime: startTime));

		//start is within less than 5 mins to end
		await Assert.ThrowsAsync<ValidationException>(() => BuildDetachedEvent(startTime, ObjectId.GenerateNewId().ToString(), updateStartTime: startTime.AddHours(5), endTime: startTime.AddHours(5).AddMinutes(4)));
	}

	[SkippableFact]
	public async Task UpdateDetachedFirstInstance_ShouldThrow_WithOldInstanceId() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), "Created Yoga Session");

		var updateDto = GetUpdateDto(oldMaster.Id, startTime, RecurrentUpdateType.ThisInstance,
      title: "Modified Yoga Session"
    );

		// ACT
		await Assert.ThrowsAsync<ArgumentException>(() => _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile));
	}

	#endregion

	#region Current generated

	#region first instance

	[SkippableFact]
	public async Task CreateDetachedFirstInstance_ShouldSucceed_WithNewTitle() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		// ACT
		var (detachedEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), title: "Modified Yoga Session");

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
			  "Modified Yoga Session",
				oldMaster.StartTime,
				oldMaster.EndTime,
				detachedEvent.RecurrencyInstanceId!,
				profileEvent.Confirmed,
				profileEvent.Role,
				"Don't forget the mat!"
			)
		);
	}

	[SkippableFact]
	public async Task CreateDetachedFirstInstance_ShouldSucceed_WithNewDescription() {
		// 1. ARRANGE: Create a Master Recurrent Event
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		// ACT
		var (detachedEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), description: "Bring your own mat today!");

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
			  "Weekly Yoga",
				oldMaster.StartTime,
				oldMaster.EndTime,
				detachedEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Bring your own mat today!"
			)
		);
	}

	[SkippableFact]
	public async Task CreateDetachedFirstInstance_ShouldSucceed_WithTimeUpdate() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		// ACT
		var (detachedEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), updateStartTime: startTime.AddHours(4), endTime: startTime.AddHours(5));

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id.ToString(),
			  "Weekly Yoga",
				startTime.AddHours(4),
				startTime.AddHours(5),
				detachedEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Don't forget the mat!"
			)
		);

		var masterEventAfter = await _dbService.RetrieveAsync(
			CollectionName.RecurrentEvents,
			Builders<RecurrentEvent>.Filter.Eq(m => m.Id, new ObjectId(oldMaster.Id.ToString()))
		);
		masterEventAfter.StartTime.Should().Be(oldMaster.StartTime);
		masterEventAfter.EndTime.Should().Be(oldMaster.EndTime);
	}

	#endregion

	#region n-th instance

	[SkippableFact]
	public async Task CreateDetachedNotFirstInstance_ShouldSucceed_WithNewTitle() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		// ACT
		var (detachedEvent, profileEvent) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), title: "Modified Yoga Session");

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
				"Modified Yoga Session",
				oldMaster.StartTime.AddDays(14),
				oldMaster.EndTime.AddDays(14),
				detachedEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Don't forget the mat!"
			)
		);
	}

	[SkippableFact]
	public async Task CreateDetachedNotFirstInstance_ShouldSucceed_WithNewDescription() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		// ACT
		var (detachedEvent, profileEvent) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), description: "Bring your own mat today!");

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
				"Weekly Yoga",
				oldMaster.StartTime.AddDays(14),
				oldMaster.EndTime.AddDays(14),
				detachedEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Bring your own mat today!"
			)
		);
	}

	[SkippableFact]
	public async Task CreateDetachedNotFirstInstance_ShouldSucceed_WithTimeUpdate() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		// ACT
		var (detachedEvent, profileEvent) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), updateStartTime: startTime.AddDays(14).AddHours(4), endTime: startTime.AddDays(14).AddHours(5));

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
				"Weekly Yoga",
				oldMaster.StartTime.AddDays(14).AddHours(4),
				oldMaster.EndTime.AddDays(14).AddHours(4),
				detachedEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Don't forget the mat!"
			)
		);

		var masterEventAfter = await _dbService.RetrieveAsync(
			CollectionName.RecurrentEvents,
			Builders<RecurrentEvent>.Filter.Eq(m => m.Id, new ObjectId(oldMaster.Id.ToString()))
		);
		masterEventAfter.StartTime.Should().Be(oldMaster.StartTime);
		masterEventAfter.EndTime.Should().Be(oldMaster.EndTime);
	}

	#endregion

	#endregion

	#region Current detached

	#region first instance

	[SkippableFact]
	public async Task UpdateDetachedFirstInstance_ShouldSucceed_WithNewTitle() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		var (previousEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), "Created Yoga Session");

		var updateDto = GetUpdateDto(oldMaster.Id, previousEvent.Id, RecurrentUpdateType.ThisInstance,
      title: "Modified Yoga Session"
    );

		// ACT
		var detachedEvent = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
			  "Modified Yoga Session",
				oldMaster.StartTime,
				oldMaster.EndTime,
				detachedEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Don't forget the mat!"
			)
		);
	}

	[SkippableFact]
	public async Task UpdateDetachedFirstInstance_ShouldSucceed_WithNewDescription() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		var (previousEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), "Created Yoga Session");

		var updateDto = GetUpdateDto(oldMaster.Id, previousEvent.Id, RecurrentUpdateType.ThisInstance,
      description: "Bring your own mat today!"
    );

		// ACT
		var detachedEvent = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
			  "Created Yoga Session",
				oldMaster.StartTime,
				oldMaster.EndTime,
				detachedEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Bring your own mat today!"
			)
		);
	}

	[SkippableFact]
	public async Task UpdateDetachedFirstInstance_ShouldSucceed_WithTimeUpdate() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		var (previousEvent, profileEvent) = await BuildDetachedEvent(startTime, oldMaster.Id.ToString(), "Both time update");

		var updateDto = GetUpdateDto(oldMaster.Id, previousEvent.Id, RecurrentUpdateType.ThisInstance,
			updateStartTime: startTime.AddHours(4),
			endTime: startTime.AddHours(5)
    );

		// ACT
		var detachedEvent = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
			  "Both time update",
				startTime.AddHours(4),
				startTime.AddHours(5),
				detachedEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Don't forget the mat!"
			)
		);

		var masterEventAfter = await _dbService.RetrieveAsync(
			CollectionName.RecurrentEvents,
			Builders<RecurrentEvent>.Filter.Eq(m => m.Id, new ObjectId(oldMaster.Id.ToString()))
		);
		masterEventAfter.StartTime.Should().Be(oldMaster.StartTime);
		masterEventAfter.EndTime.Should().Be(oldMaster.EndTime);
	}

	#endregion

	#region n-th instance

	[SkippableFact]
	public async Task UpdateDetachedNotFirstInstance_ShouldSucceed_WithNewTitle() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		var(previousEvent, profileEvent) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), "Created Yoga Session");

		var updateDto = GetUpdateDto(oldMaster.Id, previousEvent.Id, RecurrentUpdateType.ThisInstance,
      title: "Modified Yoga Session"
    );

		// ACT
		var detachedEvent = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
				"Modified Yoga Session",
				startTime.AddDays(14),
				startTime.AddDays(14).AddHours(1),
				previousEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Don't forget the mat!"
			)
		);
	}

	[SkippableFact]
	public async Task UpdateDetachedNotFirstInstance_ShouldSucceed_WithNewDescription() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		var(previousEvent, profileEvent) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), "Created Yoga Session");

		var updateDto = GetUpdateDto(oldMaster.Id, previousEvent.Id, RecurrentUpdateType.ThisInstance,
      description: "Bring your own mat today!"
    );

		// ACT
		var detachedEvent = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
				"Created Yoga Session",
				startTime.AddDays(14),
				startTime.AddDays(14).AddHours(1),
				previousEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Bring your own mat today!"
			)
		);
	}

	[SkippableFact]
	public async Task UpdateDetachedNotFirstInstance_ShouldSucceed_WithTimeUpdate() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var (oldMaster, oldMasterProfileEvent) = await BuildMasterAsync(start: startTime, end: startTime.AddHours(1));

		var(previousEvent, profileEvent) = await BuildDetachedEvent(startTime.AddDays(14), oldMaster.Id.ToString(), "Created Yoga Session");

		var updateDto = GetUpdateDto(oldMaster.Id, previousEvent.Id, RecurrentUpdateType.ThisInstance,
      updateStartTime: startTime.AddDays(14).AddHours(4),
			endTime: startTime.AddDays(14).AddHours(5)
    );

		// ACT
		var detachedEvent = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT
		await AssertDetachedInstancesAndCollection(
			oldMaster.Id.ToString(),
			(
				detachedEvent.Id,
			  "Created Yoga Session",
				startTime.AddDays(14).AddHours(4),
				startTime.AddDays(14).AddHours(5),
				previousEvent.RecurrencyInstanceId!,
				oldMasterProfileEvent.Confirmed,
				oldMasterProfileEvent.Role,
				"Don't forget the mat!"
			)
		);

		var masterEventAfter = await _dbService.RetrieveAsync(
			CollectionName.RecurrentEvents,
			Builders<RecurrentEvent>.Filter.Eq(m => m.Id, new ObjectId(oldMaster.Id.ToString()))
		);
		masterEventAfter.StartTime.Should().Be(oldMaster.StartTime);
		masterEventAfter.EndTime.Should().Be(oldMaster.EndTime);
	}
	#endregion

	#endregion
}