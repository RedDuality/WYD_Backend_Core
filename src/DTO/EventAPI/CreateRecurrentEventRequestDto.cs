using System.ComponentModel.DataAnnotations;
using Core.Model.Util.Extensions;

namespace Core.DTO.EventAPI;

public class CreateRecurrentEventRequestDto : IValidatableObject {
	[Required]
  required public string Title { get; set; }
  public string? Description { get; set; }
  [Required]
	required public DateTimeOffset StartTime { get; set => field = value.ToUniversalTime().TruncateToSeconds(); }
  [Required]
	required public DateTimeOffset EndTime { get; set => field = value.ToUniversalTime().TruncateToSeconds(); }

  public bool IsAllDay { get; set; } = false;

	[Required]
  public required string RecurrenceRule { get; set; }
  [Required]
	public required string TimeZone { get; set; }
	[Required]
  public required DateTimeOffset CacheIntervalStart { get; set => field = value.ToUniversalTime().TruncateToSeconds(); }
  [Required]
	public required DateTimeOffset CacheIntervalEnd { get; set => field = value.ToUniversalTime().TruncateToSeconds(); }

  // Parameterless constructor for deserialization
  public CreateRecurrentEventRequestDto() { }

  public TimeZoneInfo GetTimeZoneInfo() {
    try {
      return TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
    }
    catch {
      throw new ArgumentException("Selected timezone is not valid");
    }
  }

	public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) {
		if (EndTime <= StartTime) {
			yield return new ValidationResult("End time must be after start time", [nameof(StartTime), nameof(EndTime)]);
			yield break;
		}

		if (EndTime < StartTime.AddMinutes(5)) {
			yield return new ValidationResult("Event must be at least 5 minutes long", [nameof(StartTime), nameof(EndTime)]);
		}
	}

}
