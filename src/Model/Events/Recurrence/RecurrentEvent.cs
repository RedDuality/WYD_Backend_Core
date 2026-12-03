using Core.Model.Base;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Core.Model.Events.Recurrence;

public class RecurrentEvent(
	string title,
	DateTimeOffset startTime,
	TimeSpan duration,
	TimeZoneInfo timeZone,
	string recurrenceRule
	) : BaseRecurrentOccurrence(startTime, duration, timeZone, recurrenceRule) {
	// --- Wyd related fields ---

	[BsonElement("title")]
	public string Title { get; set; } = title;

	// --- imported values ---

	[BsonElement("accountUid")]
	[BsonIgnoreIfNull]
	public string? ImportedAccountUid { get; set; }

	[BsonElement("importedId")]
	[BsonIgnoreIfNull]
	public string? ExternalEventId { get; set; }
}