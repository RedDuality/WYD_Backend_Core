using Core.Model.Util.Extensions;
using System.Globalization;
using Core.Model.Events;
using Core.Model.Events.Recurrence;
using System.ComponentModel.DataAnnotations;

namespace Core.DTO.EventAPI;

public enum RecurrentUpdateType {
  ThisInstance,
  AllTheSequence,
  ThisAndAllFollowing
}

public class UpdateRecurrentEventRequestDto : IValidatableObject{
	[Required]
  public required RecurrentUpdateType UpdateType { get; set; }
	[Required]
  public required string InstanceId { get; set; } // recurrencyId if generated, eventId if detached
  [Required]
	public required string MasterEventId { get; set; }
  public string? Title { get; set; }
  public string? Description { get; set; }
  public string? RecurrenceRule { get; set; }
  public DateTimeOffset? StartTime { get; set => field = value?.ToUniversalTime().TruncateToSeconds();}
  public DateTimeOffset? EndTime { get; set => field = value?.ToUniversalTime().TruncateToSeconds(); }

  // Parameterless constructor for deserialization
  public UpdateRecurrentEventRequestDto() { }

  public bool IsGeneratedInstance() {
    return InstanceId.Contains(MasterEventId + "_");
  }

  public bool IsDetachedInstance () {
    return !IsGeneratedInstance();
  }

  #region validate
	//automatically called on instantiation
	public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) {
		if(Title == null && Description == null && RecurrenceRule == null && !StartTime.HasValue && !EndTime.HasValue){
			yield return new ValidationResult("No updates were made");
			yield break;
		}

    if(Title == "") {
			yield return new ValidationResult("Title cannot be empty", [nameof(Title)]);
			yield break;
		}

		if (UpdateType == RecurrentUpdateType.ThisInstance && RecurrenceRule != null && RecurrenceRule.Length > 0){
			yield return new ValidationResult("Cannot edit the recurrency rule for a single instance", [nameof(RecurrenceRule)]);
			yield break;
		}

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
  #endregion
}
