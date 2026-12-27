namespace GameTimeTracker.Models;

public sealed class TrackerData
{
    public int SchemaVersion { get; set; } = 4;
    public List<GameRecord> Games { get; set; } = [];
    public List<ActiveSession> ActiveSessions { get; set; } = [];
    public List<SessionRecord> Sessions { get; set; } = [];
    public List<IgnoredProcess> IgnoredProcesses { get; set; } = [];
}
