using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameTimeTracker.Models;

namespace GameTimeTracker.Services;

public sealed class JsonStorage
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GameTimeTracker");

    public string DataFilePath => Path.Combine(DataDirectory, "gametime.json");

    public async Task<TrackerData> LoadAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(DataDirectory);
        if (!File.Exists(DataFilePath)) return new TrackerData();

        await using var stream = File.OpenRead(DataFilePath);
        return await JsonSerializer.DeserializeAsync<TrackerData>(stream, Options, cancellationToken)
               ?? new TrackerData();
    }

    public async Task SaveAsync(TrackerData data, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(DataDirectory);
        var tempPath = DataFilePath + ".tmp";
        await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(stream, data, Options, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        // Replace atomically where possible, so a crash cannot leave half-written JSON.
        if (File.Exists(DataFilePath))
        {
            var backupPath = DataFilePath + ".bak";
            File.Replace(tempPath, DataFilePath, backupPath, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tempPath, DataFilePath);
        }
    }
}
