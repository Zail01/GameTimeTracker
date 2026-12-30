using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using GameTimeTracker.Models;

namespace GameTimeTracker.Services;

public sealed class ProcessMonitor : IAsyncDisposable
{
    private readonly JsonStorage _storage;
    private readonly GameDetector _detector;
    private readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(2);
    private readonly TimeSpan _missingProcessGracePeriod = TimeSpan.FromSeconds(6);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private TrackerData _data = new();

    public event Action? DataChanged;
    public TrackerData Data => _data;

    public ProcessMonitor(JsonStorage storage, GameDetector detector)
    {
        _storage = storage;
        _detector = detector;
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        _data = await _storage.LoadAsync(cancellationToken);
        _data.Games ??= [];
        _data.ActiveSessions ??= [];
        _data.Sessions ??= [];
        _data.IgnoredProcesses ??= [];

        // Migration V10 -> V11 : les anciennes sessions ont déjà crédité leur temps
        // progressivement. On repart d'un nouveau point de départ pour éviter de
        // créditer une seconde fois la partie déjà comptabilisée.
        if (_data.SchemaVersion < 3)
        {
            var migrationTime = DateTimeOffset.Now;
            foreach (var session in _data.ActiveSessions)
            {
                session.StartedAt = migrationTime;
                session.LastSeenAt = migrationTime;
            }
        }
        _data.SchemaVersion = 4;
        await RecoverSessionsAsync(cancellationToken);
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loop = RunAsync(_cts.Token);
    }

    private async Task RunAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(_pollInterval);
        do
        {
            // Le scan peut être coûteux (énumération de nombreux processus,
            // accès aux chemins protégés). Il ne doit jamais bloquer le thread WPF.
            await Task.Run(() => ScanAsync(token), token);
        } while (await timer.WaitForNextTickAsync(token));
    }

    private async Task ScanAsync(CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try
        {
            var alive = new Dictionary<int, ProcessInfo>();
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var path = GetExecutablePath(process);
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    var fullPath = Path.GetFullPath(path);
                    if (IsIgnored(fullPath)) continue;

                    // A manually registered executable is tracked even when it is
                    // outside Steam/Epic/GOG/Ubisoft known installation folders.
                    var registeredGame = _data.Games.FirstOrDefault(g =>
                        string.Equals(NormalizePath(g.ExecutablePath), NormalizePath(fullPath),
                            StringComparison.OrdinalIgnoreCase));
                    var detectedName = registeredGame?.Name ?? "";
                    if (registeredGame is null && !_detector.TryIdentify(fullPath, out detectedName))
                        continue;

                    DateTimeOffset processStartedAt;
                    try { processStartedAt = new DateTimeOffset(process.StartTime.ToUniversalTime()); }
                    catch { processStartedAt = DateTimeOffset.MinValue; }
                    alive[process.Id] = new ProcessInfo(fullPath, detectedName, processStartedAt);
                }
                catch { /* Accès refusé ou processus terminé pendant l'énumération. */ }
                finally { process.Dispose(); }
            }

            var now = DateTimeOffset.Now;

            // Le cumul n'est jamais modifié pendant la session. On conserve uniquement
            // les dates de début et de dernière observation, puis on consolide à la clôture.
            foreach (var session in _data.ActiveSessions.ToList())
            {
                var stillSameProcess = alive.TryGetValue(session.ProcessId, out var info)
                    && string.Equals(info!.Path, session.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                    && (session.ProcessStartedAt == DateTimeOffset.MinValue
                        || info.StartedAt == DateTimeOffset.MinValue
                        || Math.Abs((info.StartedAt - session.ProcessStartedAt).TotalSeconds) < 2);

                if (!stillSameProcess)
                {
                    // Un scan peut manquer temporairement un processus (accès refusé,
                    // fermeture pendant l'énumération, charge système). On conserve la
                    // session pendant une fenêtre de 6 secondes et on ne clôture qu'après
                    // confirmation de l'absence. Si le même processus revient, le temps
                    // écoulé depuis le dernier scan valide sera récupéré.
                    session.MissingSince ??= now;
                    if (now - session.MissingSince.Value >= _missingProcessGracePeriod)
                    {
                        // MissingSince est la première observation de l'absence après
                        // disparition. On l'utilise comme estimation de l'heure de fin.
                        FinalizeSession(session, session.MissingSince.Value);
                        _data.ActiveSessions.Remove(session);
                    }
                    continue;
                }

                session.MissingSince = null;
                session.LastSeenAt = now;
            }

            foreach (var item in alive)
            {
                var alreadyTracked = _data.ActiveSessions.Any(s => s.ProcessId == item.Key
                    && string.Equals(s.ExecutablePath, item.Value.Path, StringComparison.OrdinalIgnoreCase));
                if (alreadyTracked) continue;

                var game = _data.Games.FirstOrDefault(g =>
                    string.Equals(NormalizePath(g.ExecutablePath), NormalizePath(item.Value.Path),
                        StringComparison.OrdinalIgnoreCase));
                if (game is null)
                {
                    game = new GameRecord { Name = item.Value.DetectedName, ExecutablePath = item.Value.Path };
                    _data.Games.Add(game);
                }

                _data.ActiveSessions.Add(new ActiveSession
                {
                    ProcessId = item.Key,
                    ExecutablePath = item.Value.Path,
                    GameId = game.Id,
                    StartedAt = item.Value.StartedAt == DateTimeOffset.MinValue
                        ? now : item.Value.StartedAt,
                    LastSeenAt = now,
                    ProcessStartedAt = item.Value.StartedAt
                });
                game.LastPlayed = now;
            }

            await _storage.SaveAsync(_data, token);
            DataChanged?.Invoke();
        }
        finally { _gate.Release(); }
    }

    private bool IsIgnored(string path) => _data.IgnoredProcesses.Any(x =>
        string.Equals(NormalizePath(x.ExecutablePath), NormalizePath(path), StringComparison.OrdinalIgnoreCase));

    private static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch { return path.Trim(); }
    }

    private void FinalizeSession(ActiveSession session, DateTimeOffset end, string endReason = "Processus fermé")
    {
        // Une session est comptabilisée une seule fois, à sa clôture.
        if (end < session.StartedAt) end = session.StartedAt;
        var game = _data.Games.FirstOrDefault(g => g.Id == session.GameId);
        if (game is null) return;

        var duration = Math.Max(0, (long)Math.Floor((end - session.StartedAt).TotalSeconds));
        game.TotalSeconds += duration;
        game.LastPlayed = session.StartedAt;
        _data.Sessions.Add(new SessionRecord
        {
            GameId = game.Id,
            GameName = game.Name,
            ExecutablePath = game.ExecutablePath,
            StartedAt = session.StartedAt,
            EndedAt = end,
            DurationSeconds = duration,
            EndReason = endReason
        });
    }

    private async Task RecoverSessionsAsync(CancellationToken token)
    {
        var now = DateTimeOffset.Now;
        foreach (var session in _data.ActiveSessions.ToList())
        {
            var stillRunning = false;
            try
            {
                using var process = Process.GetProcessById(session.ProcessId);
                var path = GetExecutablePath(process);
                var start = new DateTimeOffset(process.StartTime.ToUniversalTime());
                stillRunning = string.Equals(path, session.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                    && (session.ProcessStartedAt == DateTimeOffset.MinValue
                        || Math.Abs((start - session.ProcessStartedAt).TotalSeconds) < 2);
            }
            catch { }

            if (stillRunning)
            {
                // Le jeu est toujours ouvert : on conserve le début d'origine et on
                // reprend simplement la surveillance. Aucun temps n'est ajouté ici.
                session.LastSeenAt = now;
                session.MissingSince = null;
            }
            else
            {
                // Si le jeu s'est fermé pendant que le tracker était arrêté, son heure
                // exacte est inconnue. On utilise la dernière observation sauvegardée
                // pour éviter de compter du temps pendant lequel le jeu était fermé.
                FinalizeSession(session, session.LastSeenAt, "Tracker arrêté pendant la session");
                _data.ActiveSessions.Remove(session);
            }
        }
        await _storage.SaveAsync(_data, token);
    }

    public async Task<bool> AddGameAsync(string name, string executablePath)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(executablePath))
            return false;

        string fullPath;
        try { fullPath = Path.GetFullPath(executablePath); }
        catch { return false; }
        if (!File.Exists(fullPath)) return false;

        await _gate.WaitAsync();
        try
        {
            if (IsIgnored(fullPath)) return false;
            if (_data.Games.Any(g =>
                string.Equals(NormalizePath(g.ExecutablePath), NormalizePath(fullPath),
                    StringComparison.OrdinalIgnoreCase)))
                return false;

            _data.Games.Add(new GameRecord
            {
                Name = name.Trim(),
                ExecutablePath = fullPath,
                TotalSeconds = 0
            });
            await _storage.SaveAsync(_data);
        }
        finally { _gate.Release(); }

        DataChanged?.Invoke();
        return true;
    }

    public async Task RenameGameAsync(string gameId, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        await _gate.WaitAsync();
        try
        {
            var game = _data.Games.FirstOrDefault(g => g.Id == gameId);
            if (game is null) return;
            game.Name = newName.Trim();
            await _storage.SaveAsync(_data);
        }
        finally { _gate.Release(); }
        DataChanged?.Invoke();
    }

    public async Task IgnoreGameAsync(string gameId)
    {
        await _gate.WaitAsync();
        try
        {
            var game = _data.Games.FirstOrDefault(g => g.Id == gameId);
            if (game is null) return;
            var now = DateTimeOffset.Now;
            foreach (var session in _data.ActiveSessions.Where(s => s.GameId == gameId).ToList())
            {
                FinalizeSession(session, now, "Jeu ignoré");
                _data.ActiveSessions.Remove(session);
            }
            if (!IsIgnored(game.ExecutablePath))
                _data.IgnoredProcesses.Add(new IgnoredProcess
                {
                    ExecutablePath = game.ExecutablePath,
                    ExecutableName = Path.GetFileName(game.ExecutablePath),
                    IgnoredAt = now
                });
            _data.Games.Remove(game);
            await _storage.SaveAsync(_data);
        }
        finally { _gate.Release(); }
        DataChanged?.Invoke();
    }

    public async Task DeleteGameAsync(string gameId)
    {
        await _gate.WaitAsync();
        try
        {
            var game = _data.Games.FirstOrDefault(g => g.Id == gameId);
            if (game is null) return;
            foreach (var session in _data.ActiveSessions.Where(s => s.GameId == gameId).ToList())
                _data.ActiveSessions.Remove(session);
            _data.Games.Remove(game);
            await _storage.SaveAsync(_data);
        }
        finally { _gate.Release(); }
        DataChanged?.Invoke();
    }

    public async Task RestoreIgnoredAsync(string executablePath)
    {
        await _gate.WaitAsync();
        try
        {
            _data.IgnoredProcesses.RemoveAll(x =>
                string.Equals(NormalizePath(x.ExecutablePath), NormalizePath(executablePath), StringComparison.OrdinalIgnoreCase));
            await _storage.SaveAsync(_data);
        }
        finally { _gate.Release(); }
        DataChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (_cts is not null)
        {
            _cts.Cancel();
            try { if (_loop is not null) await _loop; } catch (OperationCanceledException) { }
            _cts.Dispose();
        }
        _gate.Dispose();
    }

    // MainModule peut échouer selon les droits ou l'architecture du processus.
    // QueryFullProcessImageName est une API Windows plus adaptée à ce cas.
    private static string? GetExecutablePath(Process process)
    {
        try
        {
            var path = process.MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(path)) return path;
        }
        catch { /* On tente l'API Windows en solution de repli. */ }

        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = OpenProcess(0x1000, false, process.Id); // PROCESS_QUERY_LIMITED_INFORMATION
            if (handle == IntPtr.Zero) return null;

            var buffer = new StringBuilder(32768);
            var size = (uint)buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size)
                ? buffer.ToString()
                : null;
        }
        catch { return null; }
        finally
        {
            if (handle != IntPtr.Zero) CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(
        IntPtr hProcess, uint flags, StringBuilder exeName, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private sealed record ProcessInfo(string Path, string DetectedName, DateTimeOffset StartedAt);
}
