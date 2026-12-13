using System.ComponentModel.DataAnnotations;
using Core.DTO.CommunityAPI;
using Core.Model.Util.Extensions;

namespace Core.DTO.EventAPI;

public record CreateEventRequestDto : IValidatableObject {
	[Required]
	required public string Title { get; set; }
	public string? Description { get; set; }
	[Required]
	required public DateTimeOffset StartTime { get; set { field = value.ToUniversalTime().TruncateToSeconds(); } }
	[Required]
	required public DateTimeOffset EndTime { get; set => field = value.ToUniversalTime().TruncateToSeconds(); }

	public bool IsAllDay { get; set; } = false;

	public ShareEventRequestDto? ShareDto { get; set; }

	// Parameterless constructor for deserialization
	public CreateEventRequestDto() { }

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
