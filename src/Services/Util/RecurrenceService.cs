using System.Globalization;
using Core.Model.Base;
using Core.Model.Events.Recurrence;
using Core.Model.Util.Extensions;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using MongoDB.Bson;

namespace Core.Services.Util;

public class RecurrenceService() {
	#region utils

	private static Ical.Net.Calendar CreateCalendar(BaseRecurrentOccurrence master) {
		var tz = master.TimeZone;

		return new Ical.Net.Calendar {
			Events =
			{
				new CalendarEvent {
					DtStart = master.StartTime.ToCalDate(tz),
					Duration = Duration.FromTimeSpanExact(master.Duration),
					RecurrenceRule = new(master.RecurrenceRule)
				}
			}
		};
	}

	// ????
	private static DateTimeOffset ToUtcDateTimeOffset(DateTime occurrenceLocal, TimeZoneInfo tz) {
		var localDt = DateTime.SpecifyKind(occurrenceLocal, DateTimeKind.Unspecified);
		return new DateTimeOffset(localDt, tz.GetUtcOffset(localDt)).ToUniversalTime();
	}

	public static IEnumerable<DateTimeOffset> GetOccurrences(
		BaseRecurrentOccurrence master,
		DateTimeOffset windowStart,
		DateTimeOffset windowEnd) {
		var tz = master.TimeZone;
		var calendar = CreateCalendar(master);

		var effectiveEnd = master.RecurrenceEnd < windowEnd ? master.RecurrenceEnd : windowEnd;

		return calendar
			.GetOccurrences(windowStart.ToCalDate(tz))
			.Where(o => o.Period.StartTime.Value <= effectiveEnd.ToLocalUnspecified(tz))
			.Select(o => ToUtcDateTimeOffset(o.Period.StartTime.Value, tz));
	}

	private static DateTimeOffset GetCorrespondingGeneratedStartTime(
		RecurrentEvent master,
		DateTimeOffset presumedStartTime) {
		var tz = master.TimeZone;
		var calendar = CreateCalendar(master);

		var occurrence = calendar
			.GetOccurrences(master.StartTime.ToCalDate(tz))
			.FirstOrDefault(o => o.Period.StartTime!.Value >= presumedStartTime.ToLocalUnspecified(tz))
			?? throw new ArgumentException("The provided InstanceEventId is not a valid occurrence of this series.");

		return ToUtcDateTimeOffset(occurrence.Period.StartTime.Value, tz);
	}

	#endregion


	#region rule
	private static bool IsValidRRule(string rule) {
		if (string.IsNullOrWhiteSpace(rule)) return false;
		try {
			var _ = new RecurrencePattern(rule);
		} catch {
			return false;
		}
		return true;
	}

	public static string GetValidRule(string rule) {
		var normalizedRule = rule.Trim();
		const string prefix = "RRULE:";

		if (normalizedRule.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			normalizedRule = normalizedRule[prefix.Length..];

		if (IsValidRRule(normalizedRule))
			return normalizedRule;

		throw new ArgumentException($"Invalid recurrence rule: '{normalizedRule}'.");
	}


	public static DateTimeOffset ExtractRecurrenceEnd(string recurrenceRule, TimeZoneInfo tz) {
		var pattern = new RecurrencePattern(recurrenceRule);

		if (pattern.Until == null)
			return new DateTime(9999, 12, 31, 23, 59, 59, DateTimeKind.Utc);

		var dt = pattern.Until.Value;

		var offset = tz.GetUtcOffset(dt);
		var dto = new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Unspecified), offset);

		return dto.ToUniversalTime();
	}

	/// <summary>
	/// Returns a new recurrence rule string that is identical to <paramref name="recurrenceRule"/>
	/// except that any existing UNTIL/COUNT clause is replaced by an UNTIL set to one second
	/// before <paramref name="cutoff"/>. The cutoff occurrence itself therefore belongs to the
	/// new master, not to the old one.
	/// </summary>
	public static string TruncateRuleUntil(string recurrenceRule, DateTimeOffset cutoff) {
		var untilStr = cutoff.ToUniversalTime().ToString("yyyyMMddTHHmmssZ");

		var parts = recurrenceRule
			.Split(';')
			.Where(p => !p.StartsWith("UNTIL=", StringComparison.OrdinalIgnoreCase)
							 && !p.StartsWith("COUNT=", StringComparison.OrdinalIgnoreCase))
			.ToList();

		parts.Add($"UNTIL={untilStr}");

		return string.Join(";", parts);
	}

	#endregion

	#region recurrencyId

	public static string FormatInstanceId(DateTimeOffset occurrence)
		=> occurrence.ToUniversalTime().TruncateToSeconds().ToString("yyyyMMddTHHmmssZ");


	public static bool CheckRecurrencyIdIsValid(ObjectId masterId, string recurrenceRule, string recurrencyId) {
		// TODO
		return false;
	}

	/// <summary>
	/// Verifies if a compound ID represents a valid occurrence in the master's sequence.
	/// Returns the extracted date part (RecurrencyInstanceId) if valid.
	/// </summary>
	public static DateTimeOffset CheckRecurrencyId(RecurrentEvent master, string compoundId) {
		DateTimeOffset declaredDate;

		try {
			var parts = compoundId.Split('_');
			if (parts.Length < 2) throw new Exception();

			declaredDate = DateTimeOffset.ParseExact(parts.Last(), "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).TruncateToSeconds();

			// Check if this specific occurrence exists in the rule
			// We use a 1-second window to check for the exact start time
			var occurenceExists = GetOccurrences(master, declaredDate, declaredDate.AddSeconds(1)).Any(o => o.Equals(declaredDate));

			if (!occurenceExists) throw new Exception();
		} catch {
			throw new ArgumentException("The provided InstanceEventId is not a valid occurrence of this series.");
		}
		return declaredDate;
	}


	public static DateTimeOffset ValidateRecurrencyId(RecurrentEvent master, string compoundId) {
		const string errorMessage = "The provided InstanceEventId is not a valid occurrence of this series.";

		var parts = compoundId.Split('_');

		if (parts.Length < 2)
			throw new ArgumentException(errorMessage);

		DateTimeOffset presumedStartTime;

		try {
			presumedStartTime = DateTimeOffset.ParseExact(parts.Last(), "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
		} catch (FormatException ex) {
			throw new ArgumentException(errorMessage, nameof(compoundId), ex);
		}

		var occurrenceDate = GetCorrespondingGeneratedStartTime(master, presumedStartTime);

		if (occurrenceDate != presumedStartTime)
			throw new ArgumentException(errorMessage);

		return presumedStartTime;
	}

	/// <summary>
	/// Given an old occurrence time (from a detached instance's recurrencyId),
	/// finds the nearest occurrence in the new recurrence series and returns
	/// its formatted instance id, or null if none is found within the search window.
	/// </summary>
	public static string? FindCorrespondingInstanceId(
		string newRecurrenceRule,
		DateTimeOffset newSeriesStart,
		DateTimeOffset? newRecurrenceEnd,
		TimeZoneInfo tz,
		Duration singleEventDuration,
		DateTimeOffset originalOccurrenceTime,
		int searchWindowDays = 14) {

		var windowStart = originalOccurrenceTime.AddDays(-searchWindowDays);
		var windowEnd = originalOccurrenceTime.AddDays(searchWindowDays);

		var closest = GetOccurrences(
				newRecurrenceRule, newSeriesStart, newRecurrenceEnd,
				tz, singleEventDuration, windowStart, windowEnd)
			.OrderBy(o => Math.Abs((o - originalOccurrenceTime).Ticks))
			.Cast<DateTimeOffset?>()
			.FirstOrDefault();

		return closest.HasValue ? FormatInstanceId(closest.Value) : null;
	}
	#endregion

}
