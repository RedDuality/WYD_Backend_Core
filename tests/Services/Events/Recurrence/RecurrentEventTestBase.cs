using System.ComponentModel.DataAnnotations;
using Core.Components.Database;
using Core.DTO.EventAPI;
using Core.Model.Events;
using Core.Model.Events.Recurrence;
using Core.Model.Profiles;
using Core.Services.Events.Recurrence;
using Core.Services.Profiles;
using Core.Tests.Setup;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace Core.Tests.Services.Events.Recurrence;

public abstract class RecurrentEventTestBase {

  protected readonly ProfileService _profileService;
  protected readonly RecurrentEventService _recurrentEventService;
  protected readonly RecurrentEventUpdateService _recurrentUpdateService;
  protected readonly MongoDbService _dbService;
  protected readonly Profile _creatorProfile;

  protected readonly IClientSessionHandle _session;


  protected RecurrentEventTestBase(MongoDbFixture fixture){
    Skip.If(fixture.InitializationFailed, fixture.InitializationError);

    _dbService = fixture.DbService!;

    var scope = fixture.ServiceProvider!.CreateScope();

    _profileService = scope.ServiceProvider.GetRequiredService<ProfileService>();
    _recurrentEventService = scope.ServiceProvider.GetRequiredService<RecurrentEventService>();
    _recurrentUpdateService = scope.ServiceProvider.GetRequiredService<RecurrentEventUpdateService>();

    _session = fixture.StartSessionAsync().GetAwaiter().GetResult();

    string uniqueTag = $"jdoe_{Guid.NewGuid().ToString()[..8]}";
    _creatorProfile = _profileService.CreateAsync(uniqueTag, "John Doe", _session).GetAwaiter().GetResult();
  }

	#region utils
	protected async Task<ProfileRecurrentEvent> GetMasterProfileEvent(ObjectId masterId) {
		return await _dbService.RetrieveAsync(
			CollectionName.ProfileRecurrentEvents,
			Builders<ProfileRecurrentEvent>.Filter.And(
				Builders<ProfileRecurrentEvent>.Filter.Eq(pe => pe.EventId, masterId),
				Builders<ProfileRecurrentEvent>.Filter.Eq(pe => pe.ProfileId, _creatorProfile.Id)
			)
		);
	}

	protected async Task<List<ProfileEvent>> GetMultipleProfileEvents(string eventId) {
		return await _dbService.RetrieveMultipleAsync(
			CollectionName.ProfileEvents,
			Builders<ProfileEvent>.Filter.And(
				Builders<ProfileEvent>.Filter.Eq(pe => pe.EventId, new ObjectId(eventId)),
				Builders<ProfileEvent>.Filter.Eq(pe => pe.ProfileId, _creatorProfile.Id)
			)
		);
	}

	protected async Task<ProfileEvent> GetProfileEvent(string eventId) {
		var profileEvents = await GetMultipleProfileEvents(eventId);
		return profileEvents.First();
	}

	protected async Task<List<EventProfile>> GetMultipleEventProfiles(string eventId) {
		return await _dbService.RetrieveMultipleAsync(
			CollectionName.EventProfiles,
			Builders<EventProfile>.Filter.And(
				Builders<EventProfile>.Filter.Eq(pe => pe.EventId, new ObjectId(eventId)),
				Builders<EventProfile>.Filter.Eq(pe => pe.ProfileId, _creatorProfile.Id)
			)
		);
	}

	protected async Task<EventProfile> GetEventProfile(string eventId) {
		var profileEvents = await GetMultipleEventProfiles(eventId);
		return profileEvents.First();
	}

	#endregion

  #region build
  protected async Task<(RecurrentEvent, ProfileRecurrentEvent)> BuildMasterAsync(
		string title = "Weekly Yoga",
		string rrule = "FREQ=WEEKLY;INTERVAL=1",
		string timeZone = "UTC",
		DateTimeOffset? start = null,
		DateTimeOffset? end = null,
    string? description = "Don't forget the mat!"
    ) {

    var s = start ?? new DateTimeOffset(2025, 6, 1, 9, 0, 0, TimeSpan.Zero);
    var e = end ?? s.AddHours(1);

    var requestDto = new CreateRecurrentEventRequestDto {
      Title = title,
      RecurrenceRule = rrule,
      TimeZone = timeZone,
      StartTime = s,
      EndTime = e,
      CacheIntervalStart = s,
      CacheIntervalEnd = s.AddMonths(1),
      Description = description
    };

    var responseDto = await _recurrentEventService.CreateRecurrentEventAsync(requestDto, _creatorProfile);

    var masterEvent = await _dbService.RetrieveByIdAsync<RecurrentEvent>(CollectionName.RecurrentEvents, responseDto.Id);
		var profileRecurrentEvent = await GetMasterProfileEvent(masterEvent.Id);
		return (masterEvent, profileRecurrentEvent);
  }

  protected async Task<(RetrieveEventResponseDto, ProfileEvent)> BuildDetachedEvent(
    DateTimeOffset time,
    string masterId,
    string? title = null,
    string? description = null,
    DateTimeOffset? updateStartTime = null,
    DateTimeOffset? endTime = null,
		string? recurrenceRule = null) {

    var datePart = time.ToString("yyyyMMddTHHmmssZ");
    var instanceId = $"{masterId}_{datePart}";

    var updateDto = new UpdateRecurrentEventRequestDto {
      UpdateType = RecurrentUpdateType.ThisInstance,
      MasterEventId = masterId,
      InstanceId = instanceId,
      Title = title,
      Description = description,
      StartTime = updateStartTime,
      EndTime = endTime,
			RecurrenceRule = recurrenceRule
    };
		//simulates ApiController behaviour
		Validator.ValidateObject(updateDto, new ValidationContext(updateDto), validateAllProperties: true);

    var detached = await _recurrentUpdateService.UpdateSingleInstance(updateDto, _creatorProfile);
		var profileEvent = await GetProfileEvent(detached.Id);
    return (detached, profileEvent);
  }

  protected static UpdateRecurrentEventRequestDto GetUpdateDto(
    ObjectId masterId,
    DateTimeOffset correspondingInstanceStartTime,
    RecurrentUpdateType recurrentUpdateType,
    string? title = null,
    string? description = null,
    DateTimeOffset? updateStartTime = null,
    DateTimeOffset? endTime = null,
    string? recurrenceRule = null
  ){
    var datePart = correspondingInstanceStartTime.ToString("yyyyMMddTHHmmssZ");
    var instanceId = $"{masterId}_{datePart}";

    var updateDto = new UpdateRecurrentEventRequestDto {
      UpdateType = recurrentUpdateType,
      MasterEventId = masterId.ToString(),
      InstanceId = instanceId,
      Title = title,
      Description = description,
      StartTime = updateStartTime,
      EndTime = endTime,
      RecurrenceRule = recurrenceRule
    };
		//simulates ApiController behaviour
		Validator.ValidateObject(updateDto, new ValidationContext(updateDto), validateAllProperties: true);
    return updateDto;
  }

	  protected static UpdateRecurrentEventRequestDto GetUpdateDto(
    ObjectId masterId,
		string eventId,
    RecurrentUpdateType recurrentUpdateType,
    string? title = null,
    string? description = null,
    DateTimeOffset? updateStartTime = null,
    DateTimeOffset? endTime = null,
    string? recurrenceRule = null
  ){

    var updateDto = new UpdateRecurrentEventRequestDto {
      UpdateType = recurrentUpdateType,
      MasterEventId = masterId.ToString(),
      InstanceId = eventId,
      Title = title,
      Description = description,
      StartTime = updateStartTime,
      EndTime = endTime,
      RecurrenceRule = recurrenceRule
    };

		//simulates ApiController behaviour
		Validator.ValidateObject(updateDto, new ValidationContext(updateDto), validateAllProperties: true);
    return updateDto;
  }

  #endregion

  #region assert
  protected async Task AssertMaster(
    string masterId,
    string title,
    DateTimeOffset startTime,
    double endTimeHoursOffset,
    DateTimeOffset recurrenceEnd,
    string recurrenceRule,
    string description,
    ProfileRecurrentEvent oldProfileEvent,
    TimeZoneInfo? timezone,
    ObjectId? previousMasterId = null) {

    var masterEvent = await _dbService.RetrieveByIdAsync<RecurrentEvent>(CollectionName.RecurrentEvents, masterId);

    masterEvent.Should().NotBeNull();
    masterEvent.Title.Should().Be(title);
    masterEvent.StartTime.Should().Be(startTime);
    masterEvent.EndTime.Should().Be(startTime.AddHours(endTimeHoursOffset));

    masterEvent.RecurrenceEnd.Should().Be(recurrenceEnd);
    masterEvent.TimeZone.Should().Be(timezone ?? TimeZoneInfo.Utc);
    masterEvent.RecurrenceRule.Should().Be(recurrenceRule);
    if(previousMasterId.HasValue) {
      masterEvent.Id.Should().NotBe(previousMasterId.Value);
    }


    var oldDetails = await _dbService.RetrieveAsync(
      CollectionName.EventDetails,
      Builders<EventDetails>.Filter.Eq("eventId", masterEvent.Id)
    );
    oldDetails.Should().NotBeNull();
    oldDetails.Description.Should().Be(description);

    var eventProfile = await _dbService.RetrieveMultipleAsync(
      CollectionName.RecurrentEventProfiles,
      Builders<RecurrentEventProfile>.Filter.And(
        Builders<RecurrentEventProfile>.Filter.Eq(ep => ep.EventId, masterEvent.Id),
        Builders<RecurrentEventProfile>.Filter.Eq(ep => ep.ProfileId, _creatorProfile.Id)
      )
    );
    eventProfile.Should().NotBeNull();
    eventProfile.Count.Should().Be(1);

    var profileEvent = await _dbService.RetrieveAsync(
      CollectionName.ProfileRecurrentEvents,
      Builders<ProfileRecurrentEvent>.Filter.And(
        Builders<ProfileRecurrentEvent>.Filter.Eq(pe => pe.EventId, new ObjectId(masterId)),
        Builders<ProfileRecurrentEvent>.Filter.Eq(pe => pe.ProfileId, _creatorProfile.Id)
      )
    );

    profileEvent.Should().NotBeNull();
    profileEvent.Confirmed.Should().Be(oldProfileEvent.Confirmed);
    profileEvent.RecurrenceStart.Should().Be(masterEvent.StartTime);
    profileEvent.RecurrenceEnd.Should().Be(masterEvent.RecurrenceEnd);
    profileEvent.Role.Should().Be(oldProfileEvent.Role);
  }

  protected async Task AssertDetachedInstancesAndCollection(
    string masterId,
    params (
      string eventId,
      string title,
      DateTimeOffset startTime,
      DateTimeOffset endTime,
      string recurrencyInstanceId,
			bool confirmed,
			EventRole role,
      string? description
      )[] expectedInstances
  ) {
    var detachedList = await _dbService.RetrieveAsync(
      CollectionName.DetachedInstances,
      Builders<DetachedInstances>.Filter.Eq(di => di.MasterId, new ObjectId(masterId))
    );
    detachedList.Should().NotBeNull();

    var detachedEvents = await _dbService.RetrieveMultipleByIdAsync<Event>(
      CollectionName.Events,
      detachedList.Instances.Select(i => i.EventId).ToHashSet()
    );

    detachedEvents.Count.Should().Be(expectedInstances.Length);

    foreach(var (eventId, title, startTime, endTime, recurrencyInstanceId, confirmed, role, description) in expectedInstances) {
      var dbEvents = detachedEvents.Where( e => e.Id == new ObjectId(eventId));
			dbEvents.Count().Should().Be(1);

			var dbEvent = dbEvents.First();
      dbEvent.Title.Should().Be(title);
      dbEvent.StartTime.Should().Be(startTime);
      dbEvent.EndTime.Should().Be(endTime);
      dbEvent.MasterEventId.Should().Be(new ObjectId(masterId));
      dbEvent.RecurrencyInstanceId.Should().Be(recurrencyInstanceId);
      dbEvent.DetachedInstance.Should().Be(true);

      if(description != null){
        var detachedDetails = await _dbService.RetrieveAsync(
          CollectionName.EventDetails,
          Builders<EventDetails>.Filter.Eq("eventId", dbEvent.Id)
        );
				detachedDetails.Should().NotBeNull();
        detachedDetails.Description.Should().Be(description);
      }

			var detachedEventProfile = await GetMultipleEventProfiles(eventId);
			detachedEventProfile.Should().NotBeNull();
			detachedEventProfile.Count.Should().Be(1);

			var detachedPE = await GetMultipleProfileEvents(eventId);
			detachedPE.Count.Should().Be(1);
			detachedPE.First().Confirmed.Should().Be(confirmed);
			detachedPE.First().EventStartTime.Should().Be(dbEvent.StartTime);
			detachedPE.First().EventEndTime.Should().Be(dbEvent.EndTime);
			detachedPE.First().Role.Should().Be(role);

      detachedList.Instances.Should().ContainSingle(i => i.RecurrencyId == recurrencyInstanceId);
      detachedList.Instances.Should().ContainSingle(i => i.EventId == dbEvent.Id);
      var detachedInstance = detachedList.Instances.First(instance => instance.EventId == dbEvent.Id);
      detachedInstance.EventId.Should().Be(new ObjectId(eventId));
      detachedInstance.RecurrencyId.Should().Be(recurrencyInstanceId);
      detachedInstance.StartTime.Should().Be(startTime);
    }
  }

  #endregion

}