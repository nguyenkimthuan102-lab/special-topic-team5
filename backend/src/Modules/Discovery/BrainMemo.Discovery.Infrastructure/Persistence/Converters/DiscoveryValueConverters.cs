using BrainMemo.Discovery.Domain.Enums;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BrainMemo.Discovery.Infrastructure.Persistence.Converters;

internal sealed class BigEndianGuidBytesConverter()
    : ValueConverter<Guid, byte[]>(
        guid => guid.ToByteArray(true),
        bytes => new Guid(bytes, true));

internal sealed class NullableBigEndianGuidBytesConverter()
    : ValueConverter<Guid?, byte[]?>(
        guid => guid.HasValue ? guid.Value.ToByteArray(true) : null,
        bytes => bytes == null ? null : new Guid(bytes, true));

internal sealed class DiscoveryAccessModeConverter()
    : ValueConverter<DiscoveryAccessMode, string>(
        value => value.ToDbValue(),
        raw => ParseAccessMode(raw))
{
    private static DiscoveryAccessMode ParseAccessMode(string raw) =>
        DiscoveryEnumCodec.TryParseAccessMode(raw, out DiscoveryAccessMode parsed)
            ? parsed
            : throw new InvalidOperationException($"Unsupported dsc_course_entry.access_mode '{raw}'.");
}

internal sealed class DiscoveryCourseStatusConverter()
    : ValueConverter<DiscoveryCourseStatus, string>(
        value => value.ToDbValue(),
        raw => ParseCourseStatus(raw))
{
    private static DiscoveryCourseStatus ParseCourseStatus(string raw) =>
        DiscoveryEnumCodec.TryParseCourseStatus(raw, out DiscoveryCourseStatus parsed)
            ? parsed
            : throw new InvalidOperationException($"Unsupported dsc_course_entry.course_status '{raw}'.");
}

internal sealed class CourseActivityTypeConverter()
    : ValueConverter<CourseActivityType, string>(
        value => value.ToDbValue(),
        raw => DiscoveryEnumCodec.ParseActivityTypeFromDb(raw));
