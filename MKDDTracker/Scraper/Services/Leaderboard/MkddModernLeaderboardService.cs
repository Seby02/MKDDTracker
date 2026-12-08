using Microsoft.EntityFrameworkCore;
using MKDDTracker.Scraper.Data.Database;

namespace MKDDTracker.Scraper.Services.Leaderboard;

public sealed class MkddModernLeaderboardService
{
    private readonly IDbContextFactory<MkddDbContext> _dbFactory;

    public MkddModernLeaderboardService(
        IDbContextFactory<MkddDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<IReadOnlyList<string>> GetCoursesAsync(
        CancellationToken cancellationToken = default)
    {
        await using var db =
            await _dbFactory.CreateDbContextAsync(cancellationToken);

        return await db.Courses
            .AsNoTracking()
            .OrderBy(course => course.Name)
            .Select(course => course.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<MkddModernLeaderboardPage> GetPageAsync(
        string courseName,
        string timeType,
        string? playerSearch,
        int pageNumber,
        int pageSize = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(courseName);

        if (timeType is not ("ThreeLap" or "Flap"))
        {
            throw new ArgumentException(
                "Type de chrono invalide.",
                nameof(timeType));
        }

        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 100);

        await using var db =
            await _dbFactory.CreateDbContextAsync(cancellationToken);

        var query = db.LeaderboardPerformances
            .AsNoTracking()
            .Where(performance =>
                performance.Course.Name == courseName &&
                performance.TimeType == timeType);        

        if (!string.IsNullOrWhiteSpace(playerSearch))
        {
            string search = playerSearch.Trim();

            query = query.Where(performance =>
                EF.Functions.Like(
                    performance.Player.Name,
                    $"%{search}%"));
        }

        int totalCount =
            await query.CountAsync(cancellationToken);

        var entries = await query
            .OrderBy(performance => performance.Rank)
            .ThenBy(performance => performance.Player.Name)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(performance =>
                new MkddModernLeaderboardEntry(
                    performance.Rank,
                    performance.Player.Name,
                    performance.Player.Country,
                    performance.Time,
                    performance.Standard,
                    performance.RecordDate,
                    performance.VideoUrl))
            .ToListAsync(cancellationToken);

        return new MkddModernLeaderboardPage(
            entries,
            totalCount,
            pageNumber,
            pageSize);
    }
}

public sealed record MkddModernLeaderboardEntry(
    int Rank,
    string PlayerName,
    string? Country,
    TimeSpan Time,
    string Standard,
    DateOnly RecordDate,
    string? VideoUrl);

public sealed record MkddModernLeaderboardPage(
    IReadOnlyList<MkddModernLeaderboardEntry> Entries,
    int TotalCount,
    int PageNumber,
    int PageSize)
{
    public int TotalPages =>
        (int)Math.Ceiling(TotalCount / (double)PageSize);
}