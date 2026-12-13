using Core.Model.Util.Extensions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Core.Model.Base;

public abstract class BaseOccurrence : BaseDateEntity
{
	public BaseOccurrence(DateTimeOffset startTime) : base() => StartTime = startTime;

	private DateTimeOffset _startTime;
  [BsonElement("startTime")]
  public DateTimeOffset StartTime { get => _startTime; set => _startTime = value.ToUniversalTime().TruncateToSeconds(); }

  [BsonElement("isAllDay")]
  [BsonIgnoreIfDefault]
  public bool IsAllDay { get; set; } = false;

  [BsonIgnore]
  abstract public DateTimeOffset EndTime { get; set; }
  [BsonIgnore]
  abstract public TimeSpan Duration { get; set; }
}
