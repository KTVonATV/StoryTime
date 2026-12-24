namespace StoryTime.Domain.Enums;

/// <summary>
/// Four-layer truth pipeline: extracted claims stay separate from Life Graph until promoted.
/// </summary>
public enum ClaimReviewStatus
{
    Shadow = 0,
    Proposed = 1,
    Reviewed = 2,
    Promoted = 3,
    Rejected = 4
}

/// <summary>
/// Three-pass interview model: seed identity, spine chronology, then scene depth.
/// </summary>
public enum InterviewPass
{
    Seed = 0,
    Spine = 1,
    Scenes = 2
}
