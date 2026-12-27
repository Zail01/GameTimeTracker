using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameTimeTracker.Services;

/// <summary>
/// Detects games installed in known library locations. Steam libraries are read
/// from libraryfolders.vdf; Ubisoft Connect installation folders are read from
/// the Windows registry.
/// </summary>
public sealed class GameDetector
{
    private readonly string[] _knownRoots;

    public GameDetector()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        AddRoot(roots, Path.Combine(programFilesX86, "Steam", "steamapps", "common"));
        AddRoot(roots, Path.Combine(programFiles, "Steam", "steamapps", "common"));
        AddRoot(roots, Path.Combine(programFiles, "Epic Games"));
        AddRoot(roots, Path.Combine(programFilesX86, "GOG Galaxy", "Games"));
        AddRoot(roots, Path.Combine(programFiles, "GOG Galaxy", "Games"));
        AddRoot(roots, Path.Combine(userProfile, "XboxGames"));

        DiscoverSteamLibraries(roots, programFiles, programFilesX86);
        DiscoverUbisoftGames(roots);
        _knownRoots = roots.ToArray();
    }

    private static void AddRoot(HashSet<string> roots, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var fullPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
            if (!Directory.Exists(fullPath)) return;
            roots.Add(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar);
        }
        catch { /* Invalid, inaccessible, or unsupported install path. */ }
    }

    private static void DiscoverSteamLibraries(HashSet<string> roots, string programFiles, string programFilesX86)
    {
        var steamCandidates = new[]
        {
            Path.Combine(programFilesX86, "Steam"),
            Path.Combine(programFiles, "Steam"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Steam")
        };

        foreach (var steamRoot in steamCandidates)
        {
            var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;

            try
            {
                var content = File.ReadAllText(vdf);
                foreach (Match match in Regex.Matches(content, "\\\"path\\\"\\s+\\\"([^\\\"]+)\\\"", RegexOptions.IgnoreCase))
                {
                    var libraryPath = match.Groups[1].Value.Replace("\\\\", "\\");
                    AddRoot(roots, Path.Combine(libraryPath, "steamapps", "common"));
                }
            }
            catch { /* Ignore unreadable or malformed Steam library configuration. */ }
        }
    }

    private static void DiscoverUbisoftGames(HashSet<string> roots)
    {
        // Ubisoft Connect records each installed game under this registry key.
        // InstallDir commonly points directly to the game's installation folder.
        var registryPaths = new[]
        {
            @"SOFTWARE\Ubisoft\Launcher\Installs",
            @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs"
        };

        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                foreach (var registryPath in registryPaths)
                {
                    try
                    {
                        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                        using var installsKey = baseKey.OpenSubKey(registryPath);
                        if (installsKey is null) continue;

                        foreach (var gameKeyName in installsKey.GetSubKeyNames())
                        {
                            try
                            {
                                using var gameKey = installsKey.OpenSubKey(gameKeyName);
                                var installDir = gameKey?.GetValue("InstallDir") as string;
                                AddRoot(roots, installDir);
                            }
                            catch { /* Ignore an individual unreadable game entry. */ }
                        }
                    }
                    catch { /* Registry key may not exist in this hive/view. */ }
                }
            }
        }
    }

    public bool TryIdentify(string executablePath, out string displayName)
    {
        displayName = "";
        if (string.IsNullOrWhiteSpace(executablePath)) return false;

        string fullPath;
        try { fullPath = Path.GetFullPath(executablePath); }
        catch { return false; }

        var isKnownGame = _knownRoots.Any(root =>
            fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase));

        if (!isKnownGame) return false;
        displayName = Path.GetFileNameWithoutExtension(fullPath);
        return true;
    }
}
