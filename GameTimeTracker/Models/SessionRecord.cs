namespace GameTimeTracker.Models;

/// <summary>Historique immuable d'une session de jeu terminée.</summary>
public sealed class SessionRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string GameId { get; set; } = "";
    public string GameName { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public long DurationSeconds { get; set; }
    public string EndReason { get; set; } = "Processus fermé";
}
