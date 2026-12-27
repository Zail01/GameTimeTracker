namespace GameTimeTracker.Models;

public sealed class GameRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public long TotalSeconds { get; set; }
    public DateTimeOffset? LastPlayed { get; set; }
}
