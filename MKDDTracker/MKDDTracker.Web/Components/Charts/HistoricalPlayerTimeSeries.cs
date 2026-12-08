using MKDDTracker.Scraper.Models.Evolution;

namespace MKDDTracker.Web.Components.Charts;

public sealed record HistoricalPlayerTimeSeries(
    int PlayerId,
    string PlayerName,
    IReadOnlyList<MkddHistoricalPlayerTimelinePoint> Points);