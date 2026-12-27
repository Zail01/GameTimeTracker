using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

internal static class Program
{
    private const string Repository = "Zail01/GameTimeTracker";
    private const string AppFileName = "GameTimeTracker.exe";
    private const string LauncherArgument = "--from-launcher";
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(3);

    [STAThread]
    private static async Task<int> Main(string[] args)
    {
        var installDirectory = AppContext.BaseDirectory;
        var appPath = Path.Combine(installDirectory, AppFileName);
        if (!File.Exists(appPath)) return 0;

        using var mutex = new Mutex(initiallyOwned: true, name: "Local\\GameTimeTracker.Launcher", createdNew: out var ownsMutex);
        if (!ownsMutex) return 0;

        try
        {
            var parentPid = ReadParentPid(args);
            if (parentPid > 0) await WaitForParentExitAsync(parentPid);

            // Do not touch the executable while another instance is still using it.
            if (IsApplicationRunning(appPath)) return 0;

            await CheckAndApplyUpdateAsync(installDirectory, appPath);
        }
        catch (Exception ex)
        {
            Log($"Updater error: {ex}");
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = appPath,
                Arguments = LauncherArgument,
                WorkingDirectory = installDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log($"Unable to start application: {ex}");
            return 1;
        }

        return 0;
    }

    private static async Task CheckAndApplyUpdateAsync(string installDirectory, string appPath)
    {
        var versionPath = Path.Combine(installDirectory, "version.txt");
        var currentVersion = ReadCurrentVersion(versionPath);
        using var client = CreateHttpClient();
        using var response = await client.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
        if (response.StatusCode == HttpStatusCode.NotFound) return;
        response.EnsureSuccessStatusCode();

        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var root = json.RootElement;
        if (!root.TryGetProperty("tag_name", out var tagElement)) return;
        var tag = tagElement.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(tag)) return;
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latestVersion)) return;
        if (latestVersion <= currentVersion) return;

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return;

        var zipUrl = FindAssetUrl(assets, "GameTimeTracker-update.zip");
        var hashUrl = FindAssetUrl(assets, "GameTimeTracker-update.sha256");
        if (zipUrl is null || hashUrl is null)
        {
            Log($"Release {tag} has no updater assets; starting current version.");
            return;
        }

        using var downloadClient = CreateHttpClient(DownloadTimeout);
        var tempRoot = Path.Combine(Path.GetTempPath(), "GameTimeTrackerUpdater", latestVersion.ToString());
        if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        Directory.CreateDirectory(tempRoot);
        var zipPath = Path.Combine(tempRoot, "update.zip");
        var hashPath = Path.Combine(tempRoot, "update.sha256");

        Log($"Downloading update {tag}.");
        await DownloadToFileAsync(downloadClient, zipUrl, zipPath);
        await DownloadToFileAsync(downloadClient, hashUrl, hashPath);
        await VerifySha256Async(zipPath, hashPath);

        var stageDirectory = Path.Combine(tempRoot, "stage");
        Directory.CreateDirectory(stageDirectory);
        ExtractValidatedUpdate(zipPath, stageDirectory);
        var stagedApp = Path.Combine(stageDirectory, AppFileName);
        var stagedVersion = Path.Combine(stageDirectory, "version.txt");
        if (!File.Exists(stagedApp) || !File.Exists(stagedVersion))
            throw new InvalidDataException("The update archive is missing the application or version file.");

        InstallUpdate(installDirectory, appPath, versionPath, stagedApp, stagedVersion, tempRoot);
        Log($"Successfully installed update {tag}.");
    }

    private static HttpClient CreateHttpClient(TimeSpan? timeout = null)
    {
        var client = new HttpClient { Timeout = timeout ?? ApiTimeout };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GameTimeTracker", "14.0.1"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static string? FindAssetUrl(JsonElement assets, string assetName)
    {
        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("name", out var name) || name.GetString() != assetName) continue;
            if (asset.TryGetProperty("browser_download_url", out var url)) return url.GetString();
        }
        return null;
    }

    private static async Task DownloadToFileAsync(HttpClient client, string url, string destination)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync();
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        await input.CopyToAsync(output);
        await output.FlushAsync();
    }

    private static async Task VerifySha256Async(string zipPath, string hashPath)
    {
        var expectedText = (await File.ReadAllTextAsync(hashPath)).Trim();
        var expectedHash = expectedText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(expectedHash) || expectedHash.Length != 64)
            throw new InvalidDataException("The SHA-256 file is malformed.");

        await using var stream = File.OpenRead(zipPath);
        var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
        if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(expectedHash), Convert.FromHexString(actualHash)))
            throw new InvalidDataException("The downloaded update failed its SHA-256 check.");
    }

    private static void ExtractValidatedUpdate(string zipPath, string destination)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.Contains('/') || entry.FullName.Contains('\\'))
                throw new InvalidDataException("Unexpected folder in update package.");
            if (entry.Name is not (AppFileName or "version.txt"))
                throw new InvalidDataException($"Unexpected file in update package: {entry.Name}");
            var target = Path.Combine(destination, entry.Name);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static void InstallUpdate(string installDirectory, string appPath, string versionPath,
        string stagedApp, string stagedVersion, string backupDirectory)
    {
        var backupApp = Path.Combine(backupDirectory, "previous-GameTimeTracker.exe");
        var backupVersion = Path.Combine(backupDirectory, "previous-version.txt");
        var newApp = appPath + ".new";
        var newVersion = versionPath + ".new";
        var hadPreviousApp = File.Exists(appPath);
        var hadPreviousVersion = File.Exists(versionPath);

        try
        {
            if (hadPreviousApp) File.Copy(appPath, backupApp, overwrite: true);
            if (hadPreviousVersion) File.Copy(versionPath, backupVersion, overwrite: true);

            File.Copy(stagedApp, newApp, overwrite: true);
            File.Move(newApp, appPath, overwrite: true);
            File.Copy(stagedVersion, newVersion, overwrite: true);
            File.Move(newVersion, versionPath, overwrite: true);
        }
        catch
        {
            TryDelete(newApp);
            TryDelete(newVersion);
            if (hadPreviousApp && File.Exists(backupApp)) File.Copy(backupApp, appPath, overwrite: true);
            if (hadPreviousVersion && File.Exists(backupVersion)) File.Copy(backupVersion, versionPath, overwrite: true);
            throw;
        }
    }

    private static Version ReadCurrentVersion(string versionPath)
    {
        try
        {
            var value = File.ReadAllText(versionPath).Trim();
            if (Version.TryParse(value, out var version)) return version;
        }
        catch { }
        return new Version(0, 0);
    }

    private static int ReadParentPid(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--parent-pid", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(args[i + 1], out var pid)) return pid;
        }
        return 0;
    }

    private static async Task WaitForParentExitAsync(int parentPid)
    {
        try
        {
            using var parent = Process.GetProcessById(parentPid);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await parent.WaitForExitAsync(timeout.Token);
        }
        catch (ArgumentException) { }
        catch (OperationCanceledException) { Log("Timed out waiting for the app process to exit."); }
        catch { }
    }

    private static bool IsApplicationRunning(string appPath)
    {
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(appPath)))
        {
            using (process)
            {
                try
                {
                    var runningPath = process.MainModule?.FileName;
                    if (string.Equals(runningPath, appPath, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch
                {
                    // Conservatively skip updates if an application with this name is inaccessible.
                    return true;
                }
            }
        }
        return false;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void Log(string message)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameTimeTracker");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, "updater.log"), $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}");
        }
        catch { }
    }
}
