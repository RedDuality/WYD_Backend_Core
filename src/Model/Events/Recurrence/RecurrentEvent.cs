using Core.Model.Base;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Core.Model.Events.Recurrence;

public class RecurrentEvent : BaseRecurrentOccurrence{
	// --- Wyd related fields ---

	[BsonElement("title")]
	public string Title { get; set; }

	// --- imported values ---

	[BsonElement("accountUid")]
	[BsonIgnoreIfNull]
	public string? ImportedAccountUid { get; set; }

	[BsonElement("importedId")]
	[BsonIgnoreIfNull]
	public string? ExternalEventId { get; set; }

	public RecurrentEvent(
		string title,
		DateTimeOffset startTime,
		TimeSpan duration,
		TimeZoneInfo timeZone,
		string recurrenceRule) : base(startTime, duration, timeZone, recurrenceRule) {
		Title = title;
	}

	public RecurrentEvent(
		string title,
		DateTimeOffset startTime,
		DateTimeOffset endTime,
		TimeZoneInfo timeZone,
		string recurrenceRule) : base(startTime, endTime, timeZone, recurrenceRule) {
		Title = title;
	}
}