namespace GameTimeTracker.Models;

public sealed class ActiveSession
{
    public int ProcessId { get; set; }
    public string ExecutablePath { get; set; } = "";
    public string GameId { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset ProcessStartedAt { get; set; }
    public DateTimeOffset? MissingSince { get; set; }
}
