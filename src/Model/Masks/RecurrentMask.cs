using Core.Model.Base;
using Core.Model.Events.Recurrence;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Core.Model.Masks;

public class RecurrentMask : BaseRecurrentOccurrence {
	[BsonElement("profileId")]
	public ObjectId ProfileId;

	[BsonElement("title")]
	[BsonIgnoreIfNull]
	public string? Title;

	[BsonElement("eventId")]
	[BsonIgnoreIfNull]
	public ObjectId? EventId;

	public RecurrentMask(
		ObjectId profileId,
		DateTimeOffset startTime,
		TimeSpan duration,
		string? title,
		TimeZoneInfo timezone,
		string recurrenceRule) : base(startTime, duration, timezone, recurrenceRule) {
		ProfileId = profileId;
		Title = title;
	}

	public RecurrentMask(
		ObjectId profileId,
		DateTimeOffset startTime,
		DateTimeOffset endTime,
		string? title,
		TimeZoneInfo timezone,
		string recurrenceRule) : base(startTime, endTime, timezone, recurrenceRule) {
		ProfileId = profileId;
		Title = title;
	}

	public RecurrentMask(ObjectId profileId, RecurrentEvent ev, string? title = null) : base(ev.StartTime, ev.EndTime, ev.TimeZone, ev.RecurrenceRule) {
		ProfileId = profileId;
		EventId = ev.Id;
		Title = title ?? ev.Title;
	}

}

