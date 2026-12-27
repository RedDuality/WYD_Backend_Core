using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Core.Model.Util.Extensions;

namespace Core.DTO.EventAPI;

public class UpdateEventRequestDto : IValidatableObject {
	[Required]
	public required string EventId { get; set; }
	public string? Title { get; set; }
	public string? Description { get; set; }
	public DateTimeOffset? StartTime { get; set => field = value?.ToUniversalTime().TruncateToSeconds(); }
	public DateTimeOffset? EndTime { get; set => field = value?.ToUniversalTime().TruncateToSeconds(); }
	[JsonIgnore]
	public string? RecurrencyInstanceId { get; set; }

	// Parameterless constructor for deserialization
	public UpdateEventRequestDto() { }

	public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) {
		if (!StartTime.HasValue && !EndTime.HasValue)
			yield break;

		if ((StartTime.HasValue && !EndTime.HasValue) || (!StartTime.HasValue && EndTime.HasValue)) {
			yield return new ValidationResult("Both dates must be set", [nameof(EndTime), nameof(StartTime)]);
			yield break;
		}

		if (EndTime!.Value <= StartTime!.Value) {
			yield return new ValidationResult("End time must be after start time", [nameof(EndTime), nameof(StartTime)]);
			yield break;
		}

		if (EndTime!.Value < StartTime.Value.AddMinutes(5)) {
			yield return new ValidationResult("Event must be at least 5 minutes long", [nameof(EndTime)]);
		}
	}

}
