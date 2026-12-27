using System.Globalization;
using Core.Model.Base;
using Core.Model.Util.Extensions;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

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

	private static DateTimeOffset ToUtcDateTimeOffset(DateTime occurrenceLocal, TimeZoneInfo tz) {
		var localDt = DateTime.SpecifyKind(occurrenceLocal, DateTimeKind.Unspecified);
		return new DateTimeOffset(localDt, tz.GetUtcOffset(localDt)).ToUniversalTime();
	}

	public static IEnumerable<DateTimeOffset> GetOccurrencesStartTimes(BaseRecurrentOccurrence master, DateTimeOffset windowStart, DateTimeOffset? windowEnd = null) {
		windowEnd ??= windowStart.AddSeconds(1);
		// TODO add count
		var tz = master.TimeZone;
		var calendar = CreateCalendar(master);


		var effectiveEnd = master.RecurrenceEnd < windowEnd.Value ? master.RecurrenceEnd : windowEnd.Value;

		return calendar
			.GetOccurrences(windowStart.ToCalDate(tz))
			.Where(o => o.Period.StartTime.Value <= effectiveEnd.ToLocalUnspecified(tz))
			.Select(o => ToUtcDateTimeOffset(o.Period.StartTime.Value, tz).TruncateToSeconds());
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
	/// <summary>
	/// Verifies if a compound ID represents a valid occurrence in the master's sequence.
	/// Returns the extracted UTC date part (RecurrencyInstanceId) if valid.
	/// </summary>

	public static (string masterId, DateTimeOffset date) ValidateRecurrenceId(string oldRecurrenceId, string? masterId = null) {
		if (string.IsNullOrWhiteSpace(oldRecurrenceId))
			throw new ArgumentException("Invalid empty recurrenceInstanceId.", nameof(oldRecurrenceId));

		int lastSeparator = oldRecurrenceId.LastIndexOf('_');
		if (lastSeparator <= 0 || lastSeparator == oldRecurrenceId.Length - 1) throw new ArgumentException("Invalid recurrenceInstanceId.", nameof(oldRecurrenceId));

		string oldMasterId = oldRecurrenceId[..lastSeparator];
		if (masterId != null && oldMasterId != masterId) throw new ArgumentException("Invalid recurrenceInstanceId's masterId", nameof(oldRecurrenceId));

		string oldTimestampPart = oldRecurrenceId[(lastSeparator + 1)..];

		if (!DateTimeOffset.TryParseExact(oldTimestampPart, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset oldOccurrenceTime)) {
			throw new FormatException($"Invalid recurrence timestamp '{oldTimestampPart}'.");
		}
		return (oldMasterId, oldOccurrenceTime);
	}

	public static DateTimeOffset CheckIdIsPartOfSequence(string recurrencyId, BaseRecurrentOccurrence sequenceMaster) {
		var (masterId, date) = ValidateRecurrenceId(recurrencyId, sequenceMaster.Id.ToString());
		var occurenceExists = GetOccurrencesStartTimes(sequenceMaster, date, date.AddSeconds(1)).Any(o => o == date);

		if (!occurenceExists) throw new ArgumentException("The provided InstanceEventId is not a valid occurrence of this serie");

		return date;
	}

	public static string GetNewRecurrencyId(string oldRecurrenceId,	DateTimeOffset oldMasterStart, DateTimeOffset newMasterStart,	string? newMasterId = null) {
		var (masterId, date) = ValidateRecurrenceId(oldRecurrenceId);

		var newOccurrenceUtc = (date + (newMasterStart - oldMasterStart)).ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

		return string.IsNullOrWhiteSpace(newMasterId) ? masterId : newMasterId + "_" + newOccurrenceUtc;
	}

	/// <summary>
	/// Given an old occurrence time (from a detached instance's recurrencyId),
	/// finds the nearest occurrence in the new recurrence series and returns
	/// its formatted instance id, or null if none is found within the search window.
	/// </summary>
	public static string? FindCorrespondingInstanceId(
		BaseRecurrentOccurrence sequenceMaster,
		DateTimeOffset originalOccurrenceTime,
		int searchWindowDays = 14) {

		var windowStart = originalOccurrenceTime.AddDays(-searchWindowDays);
		var windowEnd = originalOccurrenceTime.AddDays(searchWindowDays);

		var closest = GetOccurrencesStartTimes(sequenceMaster, windowStart, windowEnd)
			.OrderBy(o => Math.Abs((o - originalOccurrenceTime).Ticks))
			.Cast<DateTimeOffset?>()
			.FirstOrDefault();

		return closest.HasValue ? closest.Value.FormatToSequenceInstanceId() : null;
	}
	#endregion

}
