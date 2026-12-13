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

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1)
		);

		var datePart = startTime.AddDays(21).ToString("yyyyMMddTHHmmssZ");
		var instanceId = $"{master.Id}_{datePart}";

		var updateDto = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString(),
			InstanceId = instanceId
		};

		await Assert.ThrowsAsync<ArgumentException>(() =>
			_recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile));

		var updateDto3 = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString(),
			InstanceId = instanceId,
			StartTime = startTime.AddDays(21),
			EndTime = startTime.AddDays(21).AddHours(1)
		};

		await Assert.ThrowsAsync<ArgumentException>(() =>
			_recurrentUpdateService.UpdateSingleInstance(updateDto3, _creatorProfile));

		var updateDto4 = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString().ToString(),
			InstanceId = instanceId,
			StartTime = null,
			EndTime = startTime.AddDays(21).AddHours(1)
		};

		await Assert.ThrowsAsync<ArgumentException>(() =>
			_recurrentUpdateService.UpdateSingleInstance(updateDto4, _creatorProfile));

		var updateDto5 = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString().ToString(),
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

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1)
		);

		await Assert.ThrowsAsync<ValidationException>(() => BuildDetachedEvent(startTime, ObjectId.GenerateNewId().ToString(), title: ""));
	}

	[SkippableFact]
	public async Task UpdateRecurrentEvent_ShouldThrow_WithWrongTime() {
		// ARRANGE
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1)
		);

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

	#endregion

	#region Current generated

	#region first instance

	[SkippableFact]
	public async Task CreateDetachedFirstInstance_ShouldSucceed_WithNewTitle() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var masterProfileEvent = await GetMasterProfileEvent(master.Id);

		// ACT
		var detachedEvent = await BuildDetachedEvent(startTime, master.Id.ToString(), title: "Modified Yoga Session");

		// ASSERT: The Event document
		await AssertDetached(
			detachedEvent.Id,
			"Modified Yoga Session",
			master.StartTime,
			master.EndTime,
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Don't forget the mat!",
			masterProfileEvent.Confirmed,
			masterProfileEvent.Role
		);

		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				detachedEvent.Id,
			  "Modified Yoga Session",
				master.StartTime,
				master.EndTime,
				detachedEvent.RecurrencyInstanceId!,
				"Don't forget the mat!"
			)
		);
	}

	[SkippableFact]
	public async Task CreateDetachedFirstInstance_ShouldSucceed_WithNewDescription() {
		// 1. ARRANGE: Create a Master Recurrent Event
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var masterProfileEvent = await GetMasterProfileEvent(master.Id);

		// ACT
		var detachedEvent = await BuildDetachedEvent(startTime, master.Id.ToString(), description: "Bring your own mat today!");

		await AssertDetached(
			detachedEvent.Id,
			"Weekly Yoga",
			master.StartTime,
			master.EndTime,
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Bring your own mat today!",
			masterProfileEvent.Confirmed,
			masterProfileEvent.Role
		);
	}

	[SkippableFact]
	public async Task CreateDetachedFirstInstance_ShouldSucceed_WithTimeUpdate() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var masterProfileEvent = await GetMasterProfileEvent(master.Id);

		// ACT
		var detachedEvent = await BuildDetachedEvent(startTime, master.Id.ToString(), updateStartTime: startTime.AddHours(4), endTime: startTime.AddHours(5));

		// ASSERT: The Event document
		await AssertDetached(
			detachedEvent.Id,
			"Weekly Yoga",
			startTime.AddHours(4),
			startTime.AddHours(5),
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Don't forget the mat!",
			masterProfileEvent.Confirmed,
			masterProfileEvent.Role
		);

		// ASSERT: DetachedInstances Collection
		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				detachedEvent.Id,
			  "Weekly Yoga",
				startTime.AddHours(4),
				startTime.AddHours(5),
				detachedEvent.RecurrencyInstanceId!,
				"Don't forget the mat!"
			)
		);

		var masterEventAfter = await _dbService.RetrieveAsync(
			CollectionName.RecurrentEvents,
			Builders<RecurrentEvent>.Filter.Eq(m => m.Id, new ObjectId(master.Id.ToString()))
		);
		masterEventAfter.StartTime.Should().Be(master.StartTime);
		masterEventAfter.EndTime.Should().Be(master.EndTime);
	}

	#endregion

	#region n-th instance

	[SkippableFact]
	public async Task CreateDetachedNotFirstInstance_ShouldSucceed_WithNewTitle() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var masterProfileEvent = await GetMasterProfileEvent(master.Id);

		// ACT
		var detachedEvent = await BuildDetachedEvent(startTime.AddDays(14), master.Id.ToString(), title: "Modified Yoga Session");

		// ASSERT: The Event document
		await AssertDetached(
			detachedEvent.Id,
			"Modified Yoga Session",
			master.StartTime.AddDays(14),
			master.EndTime.AddDays(14),
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Don't forget the mat!",
			masterProfileEvent.Confirmed,
			masterProfileEvent.Role
		);

		// ASSERT: DetachedInstances Collection
		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				detachedEvent.Id,
				"Modified Yoga Session",
				master.StartTime.AddDays(14),
				master.EndTime.AddDays(14),
				detachedEvent.RecurrencyInstanceId!,
				"Don't forget the mat!"
			)
		);
	}

	[SkippableFact]
	public async Task CreateDetachedNotFirstInstance_ShouldSucceed_WithNewDescription() {
		// 1. ARRANGE: Create a Master Recurrent Event
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var masterProfileEvent = await GetMasterProfileEvent(master.Id);

		var detachedEvent = await BuildDetachedEvent(startTime.AddDays(14), master.Id.ToString(), description: "Bring your own mat today!");

		await AssertDetached(
			detachedEvent.Id,
			"Weekly Yoga",
			master.StartTime.AddDays(14),
			master.EndTime.AddDays(14),
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Bring your own mat today!",
			masterProfileEvent.Confirmed,
			masterProfileEvent.Role
		);
	}

	[SkippableFact]
	public async Task CreateDetachedNotFirstInstance_ShouldSucceed_WithTimeUpdate() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var masterProfileEvent = await GetMasterProfileEvent(master.Id);

		// ACT
		var detachedEvent = await BuildDetachedEvent(startTime.AddDays(14), master.Id.ToString(), updateStartTime: startTime.AddDays(14).AddHours(4), endTime: startTime.AddDays(14).AddHours(5));

		// ASSERT: The Event document
		await AssertDetached(
			detachedEvent.Id,
			"Weekly Yoga",
			startTime.AddDays(14).AddHours(4),
			startTime.AddDays(14).AddHours(5),
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Don't forget the mat!",
			masterProfileEvent.Confirmed,
			masterProfileEvent.Role
		);

		// ASSERT: DetachedInstances Collection
		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				detachedEvent.Id,
			  "Weekly Yoga",
				startTime.AddDays(14).AddHours(4),
				startTime.AddDays(14).AddHours(5),
				detachedEvent.RecurrencyInstanceId!,
				"Don't forget the mat!"
			)
		);

		var masterEventAfter = await _dbService.RetrieveAsync(
			CollectionName.RecurrentEvents,
			Builders<RecurrentEvent>.Filter.Eq(m => m.Id, new ObjectId(master.Id.ToString()))
		);
		masterEventAfter.StartTime.Should().Be(master.StartTime);
		masterEventAfter.EndTime.Should().Be(master.EndTime);
	}

	#endregion

	#endregion

	#region Current detached

	#region first instance

	[SkippableFact]
	public async Task UpdateDetachedFirstInstance_ShouldSucceed_WithNewTitle() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var previousEvent = await BuildDetachedEvent(startTime, master.Id.ToString(), "Created Yoga Session");
		var previousProfileEvent = await GetProfileEvent(previousEvent.Id);

		var updateDto = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString().ToString(),
			InstanceId = previousEvent.Id,
			Title = "Modified Yoga Session"
		};

		// ACT
		var detachedEvent = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT: The Event document
		await AssertDetached(
			detachedEvent.Id,
			"Modified Yoga Session",
			master.StartTime,
			master.EndTime,
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Don't forget the mat!",
			previousProfileEvent.Confirmed,
			previousProfileEvent.Role
		);

		// ASSERT: DetachedInstances Collection
		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				detachedEvent.Id,
			  "Modified Yoga Session",
				master.StartTime,
				master.EndTime,
				detachedEvent.RecurrencyInstanceId!,
				"Don't forget the mat!"
			)
		);
	}

	[SkippableFact]
	public async Task UpdateDetachedFirstInstance_ShouldSucceed_WithNewDescription() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var previousEvent = await BuildDetachedEvent(startTime, master.Id.ToString(), description: "description");
		var previousProfileEvent = await GetProfileEvent(previousEvent.Id);

		var updateDto = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString().ToString(),
			InstanceId = previousEvent.Id,
			Description = "Bring your own mat today!"
		};

		// ACT
		var detachedEvent =await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT: The Event document
		await AssertDetached(
			detachedEvent.Id,
			"Weekly Yoga",
			master.StartTime,
			master.EndTime,
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Bring your own mat today!",
			previousProfileEvent.Confirmed,
			previousProfileEvent.Role
		);

		// ASSERT: DetachedInstances Collection
		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				detachedEvent.Id,
			  "Weekly Yoga",
				master.StartTime,
				master.EndTime,
				detachedEvent.RecurrencyInstanceId!,
				"Bring your own mat today!"
			)
		);
	}

	[SkippableFact]
	public async Task UpdateDetachedFirstInstance_ShouldSucceed_WithTimeUpdate() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var previousEvent = await BuildDetachedEvent(startTime, master.Id.ToString(), "Both time update");
		var previousProfileEvent = await GetProfileEvent(previousEvent.Id);

		var updateDto = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString().ToString(),
			InstanceId = previousEvent.Id,
			StartTime = startTime.AddHours(4),
			EndTime = startTime.AddHours(5)
		};

		// ACT
		var detachedEvent = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT: The Event document
		await AssertDetached(
			detachedEvent.Id,
			"Both time update",
			startTime.AddHours(4),
			startTime.AddHours(5),
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Don't forget the mat!",
			previousProfileEvent.Confirmed,
			previousProfileEvent.Role
		);

		// ASSERT: DetachedInstances Collection
		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				detachedEvent.Id,
			  "Both time update",
				startTime.AddHours(4),
				startTime.AddHours(5),
				detachedEvent.RecurrencyInstanceId!,
				"Don't forget the mat!"
			)
		);

		var masterEventAfter = await _dbService.RetrieveAsync(
			CollectionName.RecurrentEvents,
			Builders<RecurrentEvent>.Filter.Eq(m => m.Id, new ObjectId(master.Id.ToString()))
		);
		masterEventAfter.StartTime.Should().Be(master.StartTime);
		masterEventAfter.EndTime.Should().Be(master.EndTime);
	}

	#endregion

	#region n-th instance

	[SkippableFact]
	public async Task UpdateDetachedNotFirstInstance_ShouldSucceed_WithNewTitle() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var previousEvent = await BuildDetachedEvent( startTime.AddDays(14), master.Id.ToString(), title: "Created Yoga Session");
		var previousProfileEvent = await GetProfileEvent(previousEvent.Id);

		var updateDto = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString().ToString(),
			InstanceId = previousEvent.Id,
			Title = "Modified Yoga Session"
		};

		// ACT
		await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT
		await AssertDetached(
			previousEvent.Id,
			"Modified Yoga Session",
			startTime.AddDays(14),
			startTime.AddDays(14).AddHours(1),
			master.Id.ToString(),
			previousEvent.RecurrencyInstanceId!,
			"Don't forget the mat!",
			previousProfileEvent.Confirmed,
			previousProfileEvent.Role
		);

		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				previousEvent.Id,
				"Modified Yoga Session",
				startTime.AddDays(14),
				startTime.AddDays(14).AddHours(1),
				previousEvent.RecurrencyInstanceId!,
				"Don't forget the mat!"
			)
		);
	}

	[SkippableFact]
	public async Task UpdateDetachedNotFirstInstance_ShouldSucceed_WithNewDescription() {
		var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var previousEvent = await BuildDetachedEvent(startTime.AddDays(14), master.Id.ToString(), description: "Description");
		var previousProfileEvent = await GetProfileEvent(previousEvent.Id);

		var updateDto = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString().ToString(),
			InstanceId = previousEvent.Id,
			Description = "Bring your own mat today!"
		};

		// ACT
		await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		await AssertDetached(
			previousEvent.Id,
			"Weekly Yoga",
			startTime.AddDays(14),
			startTime.AddDays(14).AddHours(1),
			master.Id.ToString(),
			previousEvent.RecurrencyInstanceId!,
			"Bring your own mat today!",
			previousProfileEvent.Confirmed,
			previousProfileEvent.Role
		);

		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				previousEvent.Id,
				"Weekly Yoga",
				startTime.AddDays(14),
				startTime.AddDays(14).AddHours(1),
				previousEvent.RecurrencyInstanceId!,
				"Bring your own mat today!"
			)
		);
	}

	[SkippableFact]
	public async Task UpdateDetachedNotFirstInstance_ShouldSucceed_WithTimeUpdate() {
				var startTime = DateTimeOffset.UtcNow.AddHours(1).TruncateToSeconds();

		var master = await BuildMasterAsync(
			"Weekly Yoga",
			"FREQ=WEEKLY;INTERVAL=1",
			"UTC",
			startTime,
			startTime.AddHours(1),
			description: "Don't forget the mat!"
		);

		var previousEvent = await BuildDetachedEvent(startTime.AddDays(14), master.Id.ToString(), "Both time update");
		var previousProfileEvent = await GetProfileEvent(previousEvent.Id);

		var updateDto = new UpdateRecurrentEventRequestDto {
			UpdateType = RecurrentUpdateType.ThisInstance,
			MasterEventId = master.Id.ToString().ToString(),
			InstanceId = previousEvent.Id,
			StartTime = startTime.AddDays(14).AddHours(4),
			EndTime = startTime.AddDays(14).AddHours(5)
		};

		// ACT
		var detachedEvent = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);

		// ASSERT: The Event document
		await AssertDetached(
			detachedEvent.Id,
			"Both time update",
			startTime.AddDays(14).AddHours(4),
			startTime.AddDays(14).AddHours(5),
			master.Id.ToString(),
			detachedEvent.RecurrencyInstanceId!,
			"Don't forget the mat!",
			previousProfileEvent.Confirmed,
			previousProfileEvent.Role
		);

		// ASSERT: DetachedInstances Collection
		await AssertDetachedInstancesCollection(
			master.Id.ToString(),
			(
				detachedEvent.Id,
			  "Both time update",
				startTime.AddDays(14).AddHours(4),
				startTime.AddDays(14).AddHours(5),
				detachedEvent.RecurrencyInstanceId!,
				"Don't forget the mat!"
			)
		);

		var masterEventAfter = await _dbService.RetrieveAsync(
			CollectionName.RecurrentEvents,
			Builders<RecurrentEvent>.Filter.Eq(m => m.Id, new ObjectId(master.Id.ToString()))
		);
		masterEventAfter.StartTime.Should().Be(master.StartTime);
		masterEventAfter.EndTime.Should().Be(master.EndTime);
	}

	#endregion

	#endregion
}