using BrainMemo.Discovery.Domain.Enums;

namespace BrainMemo.Discovery.Infrastructure.Persistence;

internal static class DiscoveryTimeWindow
{
    public static DateTimeOffset? GetWindowStartUtc(DiscoveryTop10Window window, DateTimeOffset utcNow)
    {
        DateTime dateUtc = utcNow.UtcDateTime.Date;
        return window switch
        {
            DiscoveryTop10Window.Week => ComputeIsoWeekStartUtc(dateUtc),
            DiscoveryTop10Window.Month => new DateTimeOffset(dateUtc.Year, dateUtc.Month, 1, 0, 0, 0, TimeSpan.Zero),
            DiscoveryTop10Window.AllTime => null,
            _ => throw new ArgumentOutOfRangeException(nameof(window), window, null),
        };
    }

    private static DateTimeOffset ComputeIsoWeekStartUtc(DateTime dateUtc)
    {
        // ISO week starts on Monday 00:00:00 UTC.
        int daysSinceMonday = ((int)dateUtc.DayOfWeek + 6) % 7;
        return new DateTimeOffset(dateUtc.AddDays(-daysSinceMonday), TimeSpan.Zero);
    }
}
