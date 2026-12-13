using Core.Model.Util.Extensions;
using Core.Services.Util;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Core.Model.Base;

public class BaseRecurrentOccurrence : BaseOccurrence
{

	[BsonIgnore]
	public override DateTimeOffset EndTime
	{
		get => (StartTime + Duration).TruncateToSeconds();
		set { Duration = value - StartTime; }
	}

	private TimeSpan _duration;
	[BsonElement("duration")]
	public override TimeSpan Duration
	{
		get => _duration;
		set
		{
			var floored = TimeSpan.FromSeconds(Math.Floor(value.TotalSeconds));

			_duration = floored;
		}
	}

	// --- Recurrence ---

	[BsonElement("recurrenceEnd")]
	public DateTimeOffset RecurrenceEnd { get; set; }

	[BsonElement("timeZone")]
	[BsonIgnoreIfNull]
	public TimeZoneInfo TimeZone { get; set; }

	[BsonElement("recurrenceRule")]
	public string RecurrenceRule { get; set; }

	// --- Methods ---

	public BaseRecurrentOccurrence(
		DateTimeOffset startTime,
		TimeSpan duration,
		TimeZoneInfo timeZone,
		string recurrenceRule
	) : base(startTime)
	{
		var validRule = RecurrenceService.GetValidRule(recurrenceRule);

		var recurrenceEnd = RecurrenceService.ExtractRecurrenceEnd(validRule, timeZone);

		TimeZone = timeZone;
		RecurrenceRule = validRule;
		RecurrenceEnd = recurrenceEnd;
		Duration = duration;
	}

	public BaseRecurrentOccurrence(
		DateTimeOffset startTime,
		DateTimeOffset endTime,
		TimeZoneInfo timeZone,
		string recurrenceRule
	) : base(startTime)
	{
		var validRule = RecurrenceService.GetValidRule(recurrenceRule);

		var recurrenceEnd = RecurrenceService.ExtractRecurrenceEnd(validRule, timeZone);

		TimeZone = timeZone;
		RecurrenceRule = validRule;
		RecurrenceEnd = recurrenceEnd;
		EndTime = endTime;
	}
}