using FirmaDocs.Application.Signing;

namespace FirmaDocs.Application.Notices;

/// <summary>
/// When a notice is sent again (ADR 0020): 8 attempts, at once and after 5 s, 5 min, 30 min, 2 h, 5 h, 10 h and 10 h,
/// about 27 hours, each wait with up to 20 % more at random, as the signing provider's retries, so the notices a
/// client's outage failed together are not retried together.
/// </summary>
public static class NoticeSchedule
{
    public const int MaxAttempts = 8;

    private static readonly TimeSpan[] Waits =
    [
        TimeSpan.FromSeconds(5),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(5),
        TimeSpan.FromHours(10),
        TimeSpan.FromHours(10),
    ];

    /// <summary>The wait after the given attempt failed, without its random part.</summary>
    public static TimeSpan BaseWait(int failedAttempt) => Waits[failedAttempt - 1];

    public static TimeSpan Wait(int failedAttempt) =>
        BaseWait(failedAttempt) * (1 + (Random.Shared.NextDouble() * ApplySignature.MaxJitter));
}
