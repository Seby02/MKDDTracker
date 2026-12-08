namespace MKDDTracker.Scraper.Data.Entities;

public sealed class MkddLeaderboardPerformance
{
    public int Id { get; set; }

    public int PlayerId { get; set; }

    public MkddPlayer Player { get; set; } = null!;

    public int CourseId { get; set; }

    public MkddCourse Course { get; set; } = null!;

    public required string TimeType { get; set; }

    public int Rank { get; set; }

    public TimeSpan Time { get; set; }

    public required string Standard { get; set; }

    public DateOnly RecordDate { get; set; }

    public string? VideoUrl { get; set; }

    public int? Frequency { get; set; }

    public DateTimeOffset ImportedAt { get; set; }
}
