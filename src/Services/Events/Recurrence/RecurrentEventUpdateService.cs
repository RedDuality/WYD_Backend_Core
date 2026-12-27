using MongoDB.Bson;
using MongoDB.Driver;
using Ical.Net.DataTypes;

using Core.Components.Database;
using Core.DTO.EventAPI;
using Core.Model.Profiles;
using Core.Model.Events;
using Core.Model.Events.Recurrence;
using Core.Components.MessageQueue;
using Core.Model.QueueMessages;
using Core.Services.Util;
using Core.Services.Events.Instances;
using Core.Model.Util.Extensions;
using System.Globalization;

namespace Core.Services.Events.Recurrence;

public class RecurrentEventUpdateService(
	MongoDbService dbService,
	EventService eventService,
	RecurrentEventService recurrentEventService,
	EventDetailsService eventDetailsService,
	IMessageQueueService messageService
) {
	private readonly CollectionName recurrentEventCollection = CollectionName.RecurrentEvents;
	private readonly CollectionName detachedInstancesCollection = CollectionName.DetachedInstances;

	#region single
	public async Task<RetrieveEventResponseDto> UpdateSingleInstance(UpdateRecurrentEventRequestDto updateDto, Profile profile) {
		if (updateDto.UpdateType != RecurrentUpdateType.ThisInstance) throw new InvalidOperationException("Mismatch between the request and the update type");
		return updateDto.IsGeneratedInstance() ? await CreateDetachedInstance(updateDto, profile) : await UpdateDetachedInstance(updateDto, profile);
	}

	private static bool NoUpdatesWereMade(UpdateRecurrentEventRequestDto updateDto, RecurrentEvent master, EventDetails masterDetails) {
		var generatedStartTime = DateTimeOffset.ParseExact(updateDto.InstanceId[(updateDto.InstanceId.LastIndexOf('_') + 1)..], "yyyyMMdd'T'HHmmssZ", CultureInfo.InvariantCulture).TruncateToSeconds();

		return
		 (updateDto.Title == null || updateDto.Title == master.Title) &&
		 (updateDto.Description == null || updateDto.Description == masterDetails.Description) &&
		 (updateDto.RecurrenceRule == null || updateDto.RecurrenceRule == master.RecurrenceRule) &&
		 (updateDto.StartTime == null || updateDto.StartTime.Value == generatedStartTime
																	|| updateDto.EndTime.Value == generatedStartTime.Add(master.Duration));
	}

	private static void ValidateForSingleUpdate(UpdateRecurrentEventRequestDto updateDto, RecurrentEvent master, EventDetails masterDetails, DetachedInstances? detachedInstances) {
		if (updateDto.IsGeneratedInstance() && detachedInstances != null && detachedInstances.Instances.Any(i => i.RecurrencyId == updateDto.InstanceId))
			throw new ArgumentException("There already exists a detached instance for this slot");

		if (updateDto.IsDetachedInstance() && (detachedInstances == null || !detachedInstances.Instances.Any(i => i.EventId.ToString() == updateDto.InstanceId)) )
			throw new ArgumentException("This detached instance was not found for the given master");

		if (updateDto.StartTime != null && !updateDto.StartTime.Value.IsSameDay(master.StartTime, master.TimeZone) && updateDto.StartTime.Value < master.StartTime)
			throw new ArgumentException("Cannot create an event before the start of the sequence");

		// will not create a new one if no updates were made
		if (updateDto.IsGeneratedInstance() && NoUpdatesWereMade(updateDto, master, masterDetails))
			throw new ArgumentException("No updates were made");
	}

	private static Event GenerateNewDetachedEvent(RecurrentEvent master, UpdateRecurrentEventRequestDto updateDto) {
		var startTimeFromInstanceId = RecurrenceService.CheckIdIsPartOfSequence(updateDto.InstanceId, master);
		var startTime = updateDto.StartTime ?? startTimeFromInstanceId;

		return new Event(updateDto.Title ?? master.Title, startTime, updateDto.EndTime ?? startTime.Add(master.Duration)) { RecurrencyInstanceId = updateDto.InstanceId, MasterEventId = master.Id, DetachedInstance = true };
	}

	private async Task AddToDetachedInstancesAsync(Event newDetachedEvent, DetachedInstances? detachedInstances, UpdateRecurrentEventRequestDto updateDto, IClientSessionHandle session) {
		var singleDetachedInstance = new DetachedInstance(newDetachedEvent);

		if (detachedInstances == null) {
			var instances = new DetachedInstances(new ObjectId(updateDto.MasterEventId), [singleDetachedInstance]);
			await dbService.CreateOneAsync(detachedInstancesCollection, instances, session: session);
		} else {
			var update = Builders<DetachedInstances>.Update.AddToSet(x => x.Instances, singleDetachedInstance);
			await dbService.UpdateOneByIdAsync(detachedInstancesCollection, detachedInstances.Id, update, session: session);
		}
	}

	private async Task<RetrieveEventResponseDto> CreateDetachedInstance(UpdateRecurrentEventRequestDto updateDto, Profile profile) {
		var master = await dbService.RetrieveByIdAsync<RecurrentEvent>(recurrentEventCollection, updateDto.MasterEventId);
		var masterDetails = await eventDetailsService.RetrieveByEventId(master.Id.ToString());
		var detachedInstances = await dbService.RetrieveOrNullAsync(detachedInstancesCollection, Builders<DetachedInstances>.Filter.Eq(list => list.MasterId, master.Id));

		ValidateForSingleUpdate(updateDto, master, masterDetails, detachedInstances);

		var newInstance = GenerateNewDetachedEvent(master, updateDto);

		var (newEvent, details, profileEvent) = await dbService.ExecuteInTransaction(async (session) => {
			var result = await eventService.CreateEvent(newInstance, profile, [], updateDto.Description ?? masterDetails.Description, session);

			await AddToDetachedInstancesAsync(result.newEvent, detachedInstances, updateDto, session);

			return result;
		});

		return new RetrieveEventResponseDto(newEvent, details: details, profileEvents: [profileEvent]);
	}

	private async Task UpdateDetachedInstancesList(UpdateRecurrentEventRequestDto updateDto, DetachedInstances detachedInstances, IClientSessionHandle session) {
		var filter = Builders<DetachedInstances>.Filter.And(
			Builders<DetachedInstances>.Filter.Eq(di => di.MasterId, new ObjectId(updateDto.MasterEventId)),
			Builders<DetachedInstances>.Filter.Eq(di => di.Id, detachedInstances.Id),
			Builders<DetachedInstances>.Filter.ElemMatch(di => di.Instances, i => i.EventId == new ObjectId(updateDto.InstanceId))
		);
		var update = Builders<DetachedInstances>.Update.Set("instances.$.startTime", updateDto.StartTime);

		await dbService.UpdateOneAsync(detachedInstancesCollection, filter, update, session);
	}

	private async Task<RetrieveEventResponseDto> UpdateDetachedInstance(UpdateRecurrentEventRequestDto updateDto, Profile profile) {
		var master = await dbService.RetrieveByIdAsync<RecurrentEvent>(recurrentEventCollection, updateDto.MasterEventId);
		var masterDetails = await eventDetailsService.RetrieveByEventId(master.Id.ToString());
		var detachedInstances = await dbService.RetrieveOrNullAsync(detachedInstancesCollection, Builders<DetachedInstances>.Filter.Eq(list => list.MasterId, master.Id));

		ValidateForSingleUpdate(updateDto, master, masterDetails, detachedInstances);

		var singleUpdateDto = new UpdateEventRequestDto() { EventId = updateDto.InstanceId, Title = updateDto.Title, Description = updateDto.Description, StartTime = updateDto.StartTime, EndTime = updateDto.EndTime };

		var (ev, details) = await dbService.ExecuteInTransaction(async (session) => {
			var result = await eventService.UpdateEvent(singleUpdateDto, session);

			if (updateDto.StartTime != null)
				await UpdateDetachedInstancesList(updateDto, detachedInstances!, session);

			return result;
		});

		return new RetrieveEventResponseDto(ev, details: details);
	}
	#endregion

	#region sequence
	public async Task<RetrieveRecurrentEventResponseDto> UpdateRecurrentEvent(UpdateRecurrentEventRequestDto updateDto, Profile profile) {
		return updateDto.UpdateType switch {
			RecurrentUpdateType.AllTheSequence => await UpdateAllTheSequence(updateDto, profile),
			RecurrentUpdateType.ThisAndAllFollowing => await UpdateThisAndAllFollowing(updateDto, profile),
			_ => throw new InvalidOperationException("Mismatch between the request and the update type"),
		};
	}

	#region allsequence
	private async Task ValidateForAllTheSequenceUpdate(UpdateRecurrentEventRequestDto updateDto, RecurrentEvent master, DetachedInstances? detachedInstances) {
		var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow.TruncateToSeconds(), master.TimeZone).Date;

		if (updateDto.IsDetachedInstance() && (detachedInstances == null || !detachedInstances.Instances.Any(i => i.EventId == new ObjectId(updateDto.InstanceId))))
			throw new ArgumentException("This detached instance was not found for the given master");

		if (updateDto.StartTime is { } startTime) {

			if (master.StartTime.Date < today)
				throw new ArgumentException("Cannot update dates of past events");

			// startTime in the same day
			if (updateDto.IsGeneratedInstance()) {
				var startTimeFromInstanceId = RecurrenceService.CheckIdIsPartOfSequence(updateDto.InstanceId, master);
				if (!startTimeFromInstanceId.IsSameDay(startTime, master.TimeZone))
					throw new ArgumentException("If you need to change days, please update the frequency accordingly");
			} else {
				var detachedEvent = await dbService.RetrieveByIdAsync<Event>(CollectionName.Events, updateDto.InstanceId);
				if (!detachedEvent.StartTime.IsSameDay(startTime, master.TimeZone))
					throw new ArgumentException("If you need to change days, please update the frequency accordingly");
			}
		}


	}

	private static List<UpdateDefinition<RecurrentEvent>> GetMasterUpdates(UpdateRecurrentEventRequestDto updateDto, RecurrentEvent master) {
		var updates = new List<UpdateDefinition<RecurrentEvent>>();

		if (updateDto.Title != null)
			updates.Add(Builders<RecurrentEvent>.Update.Set(e => e.Title, updateDto.Title));

		if (updateDto.StartTime is { } startTime) {
			var newMasterStartTime = new DateTimeOffset(master.StartTime.Date + startTime.TimeOfDay, TimeSpan.Zero);

			updates.Add(Builders<RecurrentEvent>.Update.Set(e => e.StartTime, newMasterStartTime));
			updates.Add(Builders<RecurrentEvent>.Update.Set(e => e.Duration, updateDto.EndTime - startTime));
		}

		if (updateDto.RecurrenceRule != null)
			updates.Add(Builders<RecurrentEvent>.Update.Set(e => e.RecurrenceRule, RecurrenceService.GetValidRule(updateDto.RecurrenceRule)));

		return updates;
	}

	private static UpdateEventRequestDto GetEventUpdateDto(UpdateRecurrentEventRequestDto updateDto, DetachedInstance detachedInstance, RecurrentEvent newMaster, DateTimeOffset oldMasterStartTime) {
		DateTimeOffset? startTime = updateDto.StartTime != null ? new DateTimeOffset(detachedInstance.StartTime.Date + updateDto.StartTime.Value.TimeOfDay, TimeSpan.Zero) : null;
		DateTimeOffset? endTime = startTime?.Add(updateDto.EndTime!.Value - updateDto.StartTime!.Value);

		return new UpdateEventRequestDto() {
			EventId = detachedInstance.EventId.ToString(),
			Title = updateDto.Title,
			Description = updateDto.Description,
			StartTime = startTime,
			EndTime = endTime,
			RecurrencyInstanceId = RecurrenceService.GetNewRecurrencyId(detachedInstance.RecurrencyId, oldMasterStartTime, newMaster.StartTime)
		};
	}

	private async Task<RetrieveRecurrentEventResponseDto> UpdateAllTheSequence(UpdateRecurrentEventRequestDto updateDto, Profile profile) {
		var oldMaster = await dbService.RetrieveByIdAsync<RecurrentEvent>(recurrentEventCollection, updateDto.MasterEventId);
		var detachedInstances = await dbService.RetrieveOrNullAsync(detachedInstancesCollection, Builders<DetachedInstances>.Filter.Eq(list => list.MasterId, new ObjectId(updateDto.MasterEventId)));

		await ValidateForAllTheSequenceUpdate(updateDto, oldMaster, detachedInstances);

		var updatesOnMaster = GetMasterUpdates(updateDto, oldMaster);

		var (updatedMaster, details) = await dbService.ExecuteInTransaction(async (session) => {
			EventDetails? masterDetails = null;
			RecurrentEvent? newMaster = oldMaster;

			// master
			if (updatesOnMaster.Count >= 0) {
				newMaster = await dbService.FindOneByIdAndUpdateAsync(recurrentEventCollection, new ObjectId(updateDto.MasterEventId), Builders<RecurrentEvent>.Update.Combine(updatesOnMaster), session);

				var propagationMessage = new QueueMessage<RecurrentEventPayload>(MessageType.eventUpdate, new(newMaster, EventUpdateType.update));
				await messageService.SendPropagationMessageAsync(propagationMessage); //masks and profileEvents
			}

			if (updateDto.Description != null)
				masterDetails = await eventDetailsService.Update(new ObjectId(updateDto.MasterEventId), updateDto.Description, session);

			// detached instances
			if (detachedInstances != null) {
				foreach (var detachedInstance in detachedInstances!.Instances) {
					var singleUpdateDto = GetEventUpdateDto(updateDto, detachedInstance, newMaster, oldMaster.StartTime);

					var result = await eventService.UpdateEvent(singleUpdateDto, session);

					if (updateDto.StartTime != null)
						await UpdateDetachedInstancesList(updateDto, detachedInstances, session);
				}
			}

			return(newMaster, masterDetails);
		});
		return new RetrieveRecurrentEventResponseDto(updatedMaster, details: details);
	}

	#endregion

	#region thisandfollowing
	private async Task<RetrieveRecurrentEventResponseDto> UpdateThisAndAllFollowing(UpdateRecurrentEventRequestDto updateDto, Profile profile) {
		var oldMaster = await dbService.RetrieveByIdAsync<RecurrentEvent>(recurrentEventCollection, updateDto.MasterEventId);
		var stopTime = await GetStopTime(updateDto, oldMaster);

		RetrieveRecurrentEventResponseDto eventDto = await dbService.ExecuteInTransaction(async (session) => {
			await StopPreviousMaster(stopTime, updateDto, oldMaster, session);

			var (newMaster, eventDetails, profileRecurrentEvent) = await CreateNewMaster(stopTime, updateDto, profile, oldMaster, session);

			await UpdateDetachedInstances(oldMaster, newMaster, stopTime, updateDto, session);

			return new RetrieveRecurrentEventResponseDto(
				newMaster,
				eventDetails,
				profileEventDtos: [
					new RetrieveProfileEventResponseDto
					{
						ProfileId = profileRecurrentEvent.ProfileId.ToString(),
						Role = profileRecurrentEvent.Role,
						Confirmed = profileRecurrentEvent.Confirmed,
						Trusted = false
					}
				]
			);
		});
		return eventDto;
	}

	private async Task<DateTimeOffset> GetStopTime(UpdateRecurrentEventRequestDto updateDto, RecurrentEvent oldMaster) {
		if (updateDto.StartTime != null)
			return updateDto.StartTime.Value.ToUniversalTime().AddSeconds(-2);
		if (updateDto.IsGeneratedInstance())
			return RecurrenceService.CheckIdIsPartOfSequence(updateDto.InstanceId, oldMaster).AddSeconds(-2);
		// detached
		var det = await dbService.RetrieveByIdAsync<Event>(CollectionName.Events, updateDto.InstanceId);
		return det.StartTime.AddSeconds(-2);
	}

	private async Task StopPreviousMaster(DateTimeOffset stopTime, UpdateRecurrentEventRequestDto updateDto, RecurrentEvent oldMaster, IClientSessionHandle session) {
		var newRecurrenceEnd = stopTime;
		var truncatedRule = RecurrenceService.TruncateRuleUntil(oldMaster.RecurrenceRule, stopTime);
		var oldMasterUpdates = new List<UpdateDefinition<RecurrentEvent>> {
			Builders<RecurrentEvent>.Update.Set(m => m.RecurrenceRule, truncatedRule),
			Builders<RecurrentEvent>.Update.Set(m => m.RecurrenceEnd, newRecurrenceEnd)
		};

		await dbService.UpdateOneByIdAsync(recurrentEventCollection, oldMaster.Id, Builders<RecurrentEvent>.Update.Combine(oldMasterUpdates), session);
	}

	private async Task<(RecurrentEvent, EventDetails, ProfileRecurrentEvent)> CreateNewMaster(DateTimeOffset stopTime, UpdateRecurrentEventRequestDto updateDto, Profile profile, RecurrentEvent oldMaster, IClientSessionHandle session) {
		var description = updateDto.Description ?? (await dbService.RetrieveAsync(
			 CollectionName.EventDetails,
			 Builders<EventDetails>.Filter.Eq(d => d.EventId, oldMaster.Id)))
	 .Description;


		var newRecurrenceRule = BuildNewMasterRule(updateDto.RecurrenceRule, oldMaster, stopTime);

		var newStartTime = updateDto.StartTime ?? stopTime.AddSeconds(2);
		var newEndTime = updateDto.EndTime ?? newStartTime.Add(oldMaster.Duration);

		var newMaster = new RecurrentEvent(
				updateDto.Title ?? oldMaster.Title,
				newStartTime,
				newEndTime,
				oldMaster.TimeZone,
				newRecurrenceRule);
		return await recurrentEventService.CreateRecurrentEvent(newMaster, profile, [], description, session);
	}

	private static string BuildNewMasterRule(string? overrideRule, RecurrentEvent oldMaster, DateTimeOffset splitOccurrenceTime) {
		if (overrideRule != null)
			return overrideRule;

		var oldRule = oldMaster.RecurrenceRule;
		var parts = oldRule.Split(';');
		var countPart = parts.FirstOrDefault(p => p.StartsWith("COUNT=", StringComparison.OrdinalIgnoreCase));

		// No COUNT clause → UNTIL or infinite; the rule is correct as-is for the new series.
		if (countPart == null)
			return oldRule;

		var totalCount = int.Parse(countPart["COUNT=".Length..]);
		var eventDuration = Duration.FromTimeSpanExact(oldMaster.Duration);

		// Count occurrences that stay with the OLD master (strictly before the split).
		var occurrencesBefore = RecurrenceService.GetOccurrencesStartTimes(
			oldMaster,
			windowStart: oldMaster.StartTime,
			windowEnd: splitOccurrenceTime.AddTicks(-1) // exclusive of the split occurrence
		).Count();

		var remainingCount = Math.Max(1, totalCount - occurrencesBefore);

		return string.Join(";", parts
				.Where(p => !p.StartsWith("COUNT=", StringComparison.OrdinalIgnoreCase))
				.Append($"COUNT={remainingCount}"));
	}

	private async Task UpdateDetachedInstances(RecurrentEvent oldMaster, RecurrentEvent newMaster, DateTimeOffset stopTime, UpdateRecurrentEventRequestDto updateDto, IClientSessionHandle session) {
		var oldDetachedInstances = await dbService.RetrieveOrNullAsync(detachedInstancesCollection, Builders<DetachedInstances>.Filter.Eq(di => di.MasterId, oldMaster.Id));
		var allOldInstances = oldDetachedInstances?.Instances ?? [];

		// update old
		if (oldDetachedInstances != null) {
			var stayWithOldMaster = allOldInstances.Where(i => i.StartTime <= stopTime).ToHashSet();

			var detachedInstancesFilter = Builders<DetachedInstances>.Filter.And(
					Builders<DetachedInstances>.Filter.Eq(di => di.MasterId, oldMaster.Id),
					Builders<DetachedInstances>.Filter.Eq(di => di.Id, oldDetachedInstances.Id)
			);
			await dbService.UpdateOneAsync(detachedInstancesCollection, detachedInstancesFilter, Builders<DetachedInstances>.Update.Set(x => x.Instances, stayWithOldMaster), session);
		}

		var migrateToNewMaster = allOldInstances.Where(i => i.StartTime > stopTime).ToHashSet();
		if (migrateToNewMaster.Count > 0) {
			var remappedInstances = new HashSet<DetachedInstance>();

			//change masterId and RecurrencyId to all detached events
			foreach (var instance in migrateToNewMaster) {
				var newRecurrencyId = await UpdateMasterIdAndRecurrencyId(instance, oldMaster, newMaster, updateDto, session);
				remappedInstances.Add(new DetachedInstance(instance.EventId, newRecurrencyId, instance.StartTime));
			}

			var instances = new DetachedInstances(new ObjectId(updateDto.MasterEventId), remappedInstances);
			await dbService.CreateOneAsync(detachedInstancesCollection, instances, session: null);
		}
	}

	private async Task<string> UpdateMasterIdAndRecurrencyId(DetachedInstance detachedInstance, RecurrentEvent oldMaster, RecurrentEvent newMaster, UpdateRecurrentEventRequestDto updateDto, IClientSessionHandle session) {
		var singleEventDuration = new Duration((int)(newMaster.EndTime - newMaster.StartTime).TotalMinutes);

		var originalOccurrenceStartTime = RecurrenceService.CheckIdIsPartOfSequence(detachedInstance.RecurrencyId, oldMaster);

		string newRecurrencyId = RecurrenceService.FindCorrespondingInstanceId(
			newMaster,
			originalOccurrenceStartTime)
		?? detachedInstance.RecurrencyId;

		List<UpdateDefinition<Event>> detachedUpdates = [
			Builders<Event>.Update.Set(e => e.RecurrencyInstanceId, newRecurrencyId),
			Builders<Event>.Update.Set(e => e.MasterEventId, newMaster.Id)
		];

		// update current instance if detached
		// TODO profileEvents?
		if (updateDto.InstanceId.Equals(detachedInstance.EventId)) {
			detachedUpdates.AddRange(GetInstanceUpdates(updateDto));

			// details
			await dbService.UpdateOneAsync(CollectionName.EventDetails, Builders<EventDetails>.Filter.Eq(d => d.EventId, detachedInstance.EventId), Builders<EventDetails>.Update.Set(d => d.Description, updateDto.Description ?? ""), session);
		}

		// TODO check Mask? notifications?

		await dbService.UpdateOneByIdAsync(CollectionName.Events, detachedInstance.EventId, Builders<Event>.Update.Combine(detachedUpdates), session);
		return newRecurrencyId;
	}

	private static List<UpdateDefinition<Event>> GetInstanceUpdates(UpdateRecurrentEventRequestDto updateDto) {
		var updates = new List<UpdateDefinition<Event>>();

		if (updateDto.Title != null)
			updates.Add(Builders<Event>.Update.Set(e => e.Title, updateDto.Title));

		if (updateDto.StartTime != null)
			updates.Add(Builders<Event>.Update.Set(e => e.StartTime, updateDto.StartTime));

		if (updateDto.EndTime != null)
			updates.Add(Builders<Event>.Update.Set(e => e.EndTime, updateDto.EndTime));

		return updates;
	}
	#endregion

	#endregion
}