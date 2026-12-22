namespace BrainMemo.Discovery.Domain.Enums;

public enum DiscoveryAccessMode
{
    Public = 1,
    Private = 2,
}

public enum DiscoveryCourseStatus
{
    Updating = 1,
    Completed = 2,
    Paused = 3,
}

public enum CourseActivityType
{
    EnrollmentNew = 1,
    ReviewNew = 2,
    NominationNew = 3,
    NominationWithdrawn = 4,
}

public enum DiscoverySortOption
{
    RecentlyUpdated = 1,
    NewestLaunch = 2,
    MostReviewed = 3,
    MostNominated = 4,
    MostLearners = 5,
    MostCommented = 6,
}

public enum DiscoveryTop10Metric
{
    Learners = 1,
    Reviews = 2,
    Nominations = 3,
}

public enum DiscoveryTop10Window
{
    Week = 1,
    Month = 2,
    AllTime = 3,
}

public static class DiscoveryEnumCodec
{
    public static string ToDbValue(this DiscoveryAccessMode value) => value switch
    {
        DiscoveryAccessMode.Public => "PUBLIC",
        DiscoveryAccessMode.Private => "PRIVATE",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static bool TryParseAccessMode(string? raw, out DiscoveryAccessMode value)
    {
        if (string.Equals(raw?.Trim(), "PUBLIC", StringComparison.OrdinalIgnoreCase))
        {
            value = DiscoveryAccessMode.Public;
            return true;
        }

        if (string.Equals(raw?.Trim(), "PRIVATE", StringComparison.OrdinalIgnoreCase))
        {
            value = DiscoveryAccessMode.Private;
            return true;
        }

        value = default;
        return false;
    }

    public static string ToDbValue(this DiscoveryCourseStatus value) => value switch
    {
        DiscoveryCourseStatus.Updating => "UPDATING",
        DiscoveryCourseStatus.Completed => "COMPLETED",
        DiscoveryCourseStatus.Paused => "PAUSED",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static bool TryParseCourseStatus(string? raw, out DiscoveryCourseStatus value)
    {
        switch (raw?.Trim().ToUpperInvariant())
        {
            case "UPDATING":
                value = DiscoveryCourseStatus.Updating;
                return true;
            case "COMPLETED":
                value = DiscoveryCourseStatus.Completed;
                return true;
            case "PAUSED":
                value = DiscoveryCourseStatus.Paused;
                return true;
            default:
                value = default;
                return false;
        }
    }

    public static string ToDbValue(this CourseActivityType value) => value switch
    {
        CourseActivityType.EnrollmentNew => "ENROLLMENT_NEW",
        CourseActivityType.ReviewNew => "REVIEW_NEW",
        CourseActivityType.NominationNew => "NOMINATION_NEW",
        CourseActivityType.NominationWithdrawn => "NOMINATION_WITHDRAWN",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static CourseActivityType ParseActivityTypeFromDb(string raw) => raw switch
    {
        "ENROLLMENT_NEW" => CourseActivityType.EnrollmentNew,
        "REVIEW_NEW" => CourseActivityType.ReviewNew,
        "NOMINATION_NEW" => CourseActivityType.NominationNew,
        "NOMINATION_WITHDRAWN" => CourseActivityType.NominationWithdrawn,
        _ => throw new InvalidOperationException($"Unsupported dsc_course_activity_fact.activity_type '{raw}'."),
    };

    public static bool TryParseSortOption(string? raw, out DiscoverySortOption value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = DiscoverySortOption.RecentlyUpdated;
            return true;
        }

        switch (raw.Trim().ToUpperInvariant())
        {
            case "RECENTLY_UPDATED":
                value = DiscoverySortOption.RecentlyUpdated;
                return true;
            case "NEWEST_LAUNCH":
                value = DiscoverySortOption.NewestLaunch;
                return true;
            case "MOST_REVIEWED":
                value = DiscoverySortOption.MostReviewed;
                return true;
            case "MOST_NOMINATED":
                value = DiscoverySortOption.MostNominated;
                return true;
            case "MOST_LEARNERS":
                value = DiscoverySortOption.MostLearners;
                return true;
            case "MOST_COMMENTED":
                value = DiscoverySortOption.MostCommented;
                return true;
            default:
                value = default;
                return false;
        }
    }

    public static bool TryParseTop10Metric(string? raw, out DiscoveryTop10Metric value)
    {
        switch (raw?.Trim().ToUpperInvariant())
        {
            case "LEARNERS":
                value = DiscoveryTop10Metric.Learners;
                return true;
            case "REVIEWS":
                value = DiscoveryTop10Metric.Reviews;
                return true;
            case "NOMINATIONS":
                value = DiscoveryTop10Metric.Nominations;
                return true;
            default:
                value = default;
                return false;
        }
    }

    public static bool TryParseTop10Window(string? raw, out DiscoveryTop10Window value)
    {
        switch (raw?.Trim().ToUpperInvariant())
        {
            case "WEEK":
                value = DiscoveryTop10Window.Week;
                return true;
            case "MONTH":
                value = DiscoveryTop10Window.Month;
                return true;
            case "ALL_TIME":
                value = DiscoveryTop10Window.AllTime;
                return true;
            default:
                value = default;
                return false;
        }
    }
}
