using StoryTime.Domain.Enums;

namespace StoryTime.Domain.ValueObjects;

/// <summary>
/// First-class temporal value supporting uncertain and evolving life dates.
/// </summary>
public sealed class LifeDate : IEquatable<LifeDate>
{
    public DateOnly? Start { get; private set; }
    public DateOnly? End { get; private set; }
    public TemporalPrecision Precision { get; private set; }
    public string? Label { get; private set; }

    private LifeDate() { }

    public LifeDate(DateOnly? start, DateOnly? end, TemporalPrecision precision, string? label = null)
    {
        if (start.HasValue && end.HasValue && end < start)
            throw new ArgumentException("End date cannot precede start date.");

        Start = start;
        End = end;
        Precision = precision;
        Label = label;
    }

    public static LifeDate Exact(DateOnly day) =>
        new(day, day, TemporalPrecision.ExactDay);

    public static LifeDate Year(int year) =>
        new(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), TemporalPrecision.Year, year.ToString());

    public static LifeDate Decade(int decadeStart) =>
        new(new DateOnly(decadeStart, 1, 1), new DateOnly(decadeStart + 9, 12, 31), TemporalPrecision.Decade, $"{decadeStart}s");

    public static LifeDate Approximate(string label) =>
        new(null, null, TemporalPrecision.Approximate, label);

    public static LifeDate Unknown() =>
        new(null, null, TemporalPrecision.Unknown);

    public bool Equals(LifeDate? other) =>
        other is not null &&
        Start == other.Start &&
        End == other.End &&
        Precision == other.Precision &&
        Label == other.Label;

    public override bool Equals(object? obj) => Equals(obj as LifeDate);
    public override int GetHashCode() => HashCode.Combine(Start, End, Precision, Label);
    public override string ToString() => Label ?? Start?.ToString("yyyy-MM-dd") ?? Precision.ToString();
}
