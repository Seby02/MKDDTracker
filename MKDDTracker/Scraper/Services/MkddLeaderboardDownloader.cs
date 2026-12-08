using MKDDTracker.Scraper.Models;
using MKDDTracker.Scraper.Parsing;

namespace MKDDTracker.Scraper.Services;

public sealed class MkddLeaderboardDownloader
{
    private readonly HttpClient _httpClient;
    private readonly MkddCoursePageParser _parser = new();

    public MkddLeaderboardDownloader(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<IReadOnlyList<MkddPerformance>> DownloadAsync(
        int courseId,
        CancellationToken cancellationToken = default)
    {
        const int pageSize = 100;

        var performances = new List<MkddPerformance>();
        var seenPerformances = new HashSet<(int PlayerId, TimeSpan Time, DateOnly Date)>();

        for (int start = 1; ; start += pageSize)
        {
            string url =
                $"https://www.mariokart64.com/mkdd/coursec.php" +
                $"?cid={courseId}&start={start}";

            Console.WriteLine($"Téléchargement : {url}");

            string html = await _httpClient.GetStringAsync(
                url,
                cancellationToken);

            IReadOnlyList<MkddPerformance> page =
                _parser.Parse(html);

            if (page.Count == 0)
            {
                break;
            }

            int added = 0;
            foreach (MkddPerformance performance in page)
            {
                var key = (
                    performance.SitePlayerId,
                    performance.Time,
                    performance.RecordDate);

                if (seenPerformances.Add(key))
                {
                    performances.Add(performance);
                    added++;
                }
            }

            Console.WriteLine(
                $"Page : {page.Count} résultats, " +
                $"{added} nouveaux.");

            if (added == 0)
            {
                break;
            }

            if (page.Count < pageSize)
            {
                break;
            }

            await Task.Delay(
                TimeSpan.FromMilliseconds(500),
                cancellationToken);
        }

        return performances;
    }
}