using Ical.Net.DataTypes;

namespace Core.Model.Util.Extensions;

public static class DateTimeOffsetExtension {
  extension(DateTimeOffset value) {
    public DateTimeOffset TruncateToSeconds() {
      return value.AddTicks(-(value.Ticks % TimeSpan.TicksPerSecond));
    }

		public CalDateTime ToCalDate(TimeZoneInfo tz) {
			return new(TimeZoneInfo.ConvertTime(value, tz).DateTime, tz.Id);
		}

		// ????
		public DateTime ToLocalUnspecified(TimeZoneInfo tz) {
			return DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(value, tz).DateTime, DateTimeKind.Unspecified);
  	}

		public string FormatToSequenceInstanceId() {
			return value.ToUniversalTime().TruncateToSeconds().ToString("yyyyMMddTHHmmssZ");
		}

		public bool IsSameDay(DateTimeOffset dto, TimeZoneInfo timeZone)
    {
      return TimeZoneInfo.ConvertTime(value, timeZone).Date == TimeZoneInfo.ConvertTime(dto, timeZone).Date;
    }
	}
}
