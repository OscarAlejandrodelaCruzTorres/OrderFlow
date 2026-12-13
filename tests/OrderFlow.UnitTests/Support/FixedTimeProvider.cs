namespace OrderFlow.UnitTests.Support;

// A clock that always returns the same instant: the domain receives a TimeProvider, so tests control "now" without the
// FakeTimeProvider package. LocalTimeZone defaults to UTC so results do not depend on the machine's time zone.
public sealed class FixedTimeProvider(DateTimeOffset fixedUtcNow, TimeZoneInfo? timeZone = null) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => fixedUtcNow;

    public override TimeZoneInfo LocalTimeZone => timeZone ?? TimeZoneInfo.Utc;
}