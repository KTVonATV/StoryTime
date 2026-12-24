namespace StoryTime.Domain.Enums;

/// <summary>
/// How precisely a life date is known. Time is first-class in the Life Graph.
/// </summary>
public enum TemporalPrecision
{
    ExactDay = 0,
    Month = 1,
    Year = 2,
    Decade = 3,
    Approximate = 4,
    Unknown = 5
}
