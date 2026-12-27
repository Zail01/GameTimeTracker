namespace GameTimeTracker.Models;

public sealed class IgnoredProcess
{
    public string ExecutablePath { get; set; } = "";
    public string ExecutableName { get; set; } = "";
    public DateTimeOffset IgnoredAt { get; set; } = DateTimeOffset.Now;
}
