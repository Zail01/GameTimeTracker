using System.IO;
using System.Diagnostics;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text;
using Microsoft.Win32;
using GameTimeTracker.Models;
using GameTimeTracker.Services;

namespace GameTimeTracker;

public partial class MainWindow : Window
{
    private readonly JsonStorage _storage = new();
    private ProcessMonitor? _monitor;
    private readonly ObservableCollection<GameRow> _rows = [];
    private readonly ObservableCollection<IgnoredRow> _ignoredRows = [];
    private readonly ObservableCollection<SessionRow> _sessionRows = [];
    private readonly ObservableCollection<TopGameRow> _topGameRows = [];
    private readonly DispatcherTimer _sessionDisplayTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private DateTime? _statsFrom;
    private DateTime? _statsTo;
    private bool _isInitializingStartupSetting = true;
    private const string StartupRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupRegistryValueName = "GameTimeTracker";
    private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    public MainWindow()
    {
        InitializeComponent();
        GamesGrid.ItemsSource = _rows;
        IgnoredGrid.ItemsSource = _ignoredRows;
        SessionsGrid.ItemsSource = _sessionRows;
        TopGamesGrid.ItemsSource = _topGameRows;
        _sessionDisplayTimer.Tick += (_, _) => RefreshRows();
        _sessionDisplayTimer.Start();
        var view = CollectionViewSource.GetDefaultView(_rows);
        view.SortDescriptions.Add(new SortDescription(nameof(GameRow.TotalSeconds), ListSortDirection.Descending));
        GamesGrid.Columns[1].SortDirection = ListSortDirection.Descending;
        DataPathText.Text = $"Données locales : {_storage.DataFilePath}";
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        InitializeStartupSetting();
        if (DateTime.Today.Month == 12)
        {
            AnnualRecapButton.Content = $"Voir mon récap de l'année {DateTime.Today.Year}";
            AnnualRecapButton.Visibility = Visibility.Visible;
        }
        try
        {
            _monitor = new ProcessMonitor(_storage, new GameDetector());
            _monitor.DataChanged += RefreshRows;
            await _monitor.StartAsync();
            RefreshRows();
            SetDefaultStatsPeriod();
            RefreshStats();
            StatusText.Text = "Surveillance active. Les processus détectés dans les bibliothèques de jeux sont suivis automatiquement.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Erreur au démarrage : {ex.Message}";
        }
    }

    private void AnnualRecap_Click(object sender, RoutedEventArgs e)
    {
        if (_monitor is null) return;
        var year = DateTime.Today.Year;
        var recap = new AnnualSummaryWindow(year, _monitor.Data.Sessions ?? []) { Owner = this };
        recap.ShowDialog();
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var version = GetApplicationVersion();
        MessageBox.Show(this,
            $"GameTime Tracker\nVersion {version}\n\nSuivi local du temps de jeu.",
            "À propos de GameTime Tracker", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void InitializeStartupSetting()
    {
        try
        {
            var executablePath = GetCurrentExecutablePath();
            using var key = Registry.CurrentUser.OpenSubKey(StartupRegistrySubKey, writable: false);
            var configuredCommand = key?.GetValue(StartupRegistryValueName) as string;
            var isConfigured = !string.IsNullOrWhiteSpace(configuredCommand);

            // Si l'application a été déplacée, conserve l'option et corrige simplement le chemin.
            if (isConfigured)
            {
                if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
                    throw new InvalidOperationException("Impossible de déterminer le chemin actuel de l'application.");

                var configuredPath = ExtractConfiguredExecutablePath(configuredCommand!);
                if (!string.Equals(configuredPath, executablePath, StringComparison.OrdinalIgnoreCase))
                {
                    using var writableKey = Registry.CurrentUser.CreateSubKey(StartupRegistrySubKey, writable: true);
                    if (writableKey is null)
                        throw new InvalidOperationException("Impossible d'accéder au registre Windows.");

                    writableKey.SetValue(StartupRegistryValueName, $"\"{executablePath}\"", RegistryValueKind.String);
                }
            }

            StartupCheckBox.IsChecked = isConfigured;
        }
        catch
        {
            StartupCheckBox.IsChecked = false;
            StartupCheckBox.IsEnabled = false;
            StartupCheckBox.ToolTip = "Impossible de lire le paramètre de démarrage Windows.";
        }
        finally
        {
            _isInitializingStartupSetting = false;
        }
    }

    private void StartupCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializingStartupSetting) return;

        try
        {
            if (StartupCheckBox.IsChecked == true)
            {
                var executablePath = GetCurrentExecutablePath();
                if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
                    throw new InvalidOperationException("Impossible de déterminer le chemin de l'application.");

                using var key = Registry.CurrentUser.CreateSubKey(StartupRegistrySubKey, writable: true);
                if (key is null) throw new InvalidOperationException("Impossible d'accéder au registre Windows.");
                key.SetValue(StartupRegistryValueName, $"\"{executablePath}\"", RegistryValueKind.String);
            }
            else
            {
                using var key = Registry.CurrentUser.OpenSubKey(StartupRegistrySubKey, writable: true);
                key?.DeleteValue(StartupRegistryValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Impossible de modifier le démarrage automatique : {ex.Message}",
                "GameTime Tracker", MessageBoxButton.OK, MessageBoxImage.Warning);
            _isInitializingStartupSetting = true;
            InitializeStartupSetting();
        }
    }

    private static string? GetCurrentExecutablePath()
    {
        try
        {
            return Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractConfiguredExecutablePath(string command)
    {
        var trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
        {
            var closingQuote = trimmed.IndexOf('"', 1);
            return closingQuote > 1 ? trimmed[1..closingQuote] : trimmed.Trim('"');
        }

        return trimmed;
    }

    private static string GetApplicationVersion()
    {
        try
        {
            var versionFile = System.IO.Path.Combine(AppContext.BaseDirectory, "version.txt");
            if (File.Exists(versionFile))
            {
                var versionFromFile = File.ReadAllText(versionFile).Trim().TrimStart('v', 'V');
                if (!string.IsNullOrWhiteSpace(versionFromFile))
                    return $"v{versionFromFile}";
            }
        }
        catch
        {
            // Fall back to the version embedded in the application assembly.
        }

        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        return version is null ? "inconnue" : $"v{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
    }

    private void RefreshRows()
    {
        Dispatcher.Invoke(() =>
        {
            if (_monitor is null) return;
            _rows.Clear();

            // N’afficher que les jeux ayant eu une session qui chevauche la journée locale,
            // y compris les sessions encore actives ou commencées la veille après minuit.
            var today = DateTime.Today;
            var dayStart = new DateTimeOffset(today, TimeZoneInfo.Local.GetUtcOffset(today));
            var tomorrow = today.AddDays(1);
            var dayEnd = new DateTimeOffset(tomorrow, TimeZoneInfo.Local.GetUtcOffset(tomorrow));
            // Calcule le temps réellement joué aujourd'hui, en découpant les sessions
            // qui traversent minuit. Les sessions actives sont comptées jusqu'à maintenant.
            var todaySecondsByGame = new Dictionary<string, long>(StringComparer.Ordinal);

            foreach (var session in _monitor.Data.Sessions ?? [])
            {
                var clippedStart = session.StartedAt > dayStart ? session.StartedAt : dayStart;
                var clippedEnd = session.EndedAt < dayEnd ? session.EndedAt : dayEnd;
                if (clippedEnd <= clippedStart) continue;
                AddTodaySeconds(todaySecondsByGame, session.GameId,
                    (long)Math.Floor((clippedEnd - clippedStart).TotalSeconds));
            }

            var now = DateTimeOffset.Now;
            foreach (var session in _monitor.Data.ActiveSessions ?? [])
            {
                var clippedStart = session.StartedAt > dayStart ? session.StartedAt : dayStart;
                var clippedEnd = now < dayEnd ? now : dayEnd;
                if (clippedEnd <= clippedStart) continue;
                AddTodaySeconds(todaySecondsByGame, session.GameId,
                    (long)Math.Floor((clippedEnd - clippedStart).TotalSeconds));
            }

            foreach (var game in _monitor.Data.Games
                         .Where(game => todaySecondsByGame.ContainsKey(game.Id))
                         .OrderByDescending(game => todaySecondsByGame[game.Id]))
                _rows.Add(new GameRow(game, todaySecondsByGame[game.Id]));

            _ignoredRows.Clear();
            foreach (var ignored in _monitor.Data.IgnoredProcesses.OrderBy(x => x.ExecutableName))
                _ignoredRows.Add(new IgnoredRow(ignored));
            RefreshStatus();
            IgnoredTab.Header = $"Processus ignorés ({_ignoredRows.Count})";
            RefreshStats();
        });
    }

    private static void AddTodaySeconds(Dictionary<string, long> totals, string gameId, long seconds)
    {
        if (seconds <= 0) return;
        totals[gameId] = totals.GetValueOrDefault(gameId) + seconds;
    }

    private void RefreshStatus()
    {
        if (_monitor is null || StatusText is null) return;
        var activeSessions = _monitor.Data.ActiveSessions
            .OrderBy(session => session.StartedAt)
            .Select(session =>
            {
                var name = _monitor.Data.Games.FirstOrDefault(game => game.Id == session.GameId)?.Name
                    ?? System.IO.Path.GetFileNameWithoutExtension(session.ExecutablePath);
                var minutes = Math.Max(0, (long)Math.Floor((DateTimeOffset.Now - session.StartedAt).TotalMinutes));
                return $"{name} ({minutes} min)";
            })
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToList();

        StatusText.Text = activeSessions.Count == 0
            ? $"Surveillance active. Aucun jeu suivi actuellement. {_rows.Count} jeu(x) dans la bibliothèque."
            : activeSessions.Count == 1
                ? $"Surveillance active. Jeu en cours : {activeSessions[0]}."
                : $"Surveillance active. Jeux en cours : {string.Join(", ", activeSessions)}.";
    }

    private void SetDefaultStatsPeriod()
    {
        var today = DateTime.Today;
        _statsFrom = new DateTime(today.Year, today.Month, 1);
        _statsTo = today;
        FromDatePicker.SelectedDate = _statsFrom;
        ToDatePicker.SelectedDate = _statsTo;
    }

    private void PeriodSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || PeriodSelector.SelectedIndex < 0) return;
        var today = DateTime.Today;
        switch (PeriodSelector.SelectedIndex)
        {
            case 0:
                _statsFrom = new DateTime(today.Year, today.Month, 1);
                _statsTo = today;
                break;
            case 1:
                _statsFrom = new DateTime(today.Year, 1, 1);
                _statsTo = today;
                break;
            case 2:
                _statsFrom = null;
                _statsTo = null;
                break;
            case 3:
                FromDatePicker.IsEnabled = true;
                ToDatePicker.IsEnabled = true;
                return;
        }
        FromDatePicker.IsEnabled = false;
        ToDatePicker.IsEnabled = false;
        FromDatePicker.SelectedDate = _statsFrom;
        ToDatePicker.SelectedDate = _statsTo;
        RefreshStats();
    }

    private void ApplyStatsFilter_Click(object sender, RoutedEventArgs e)
    {
        _statsFrom = FromDatePicker.SelectedDate?.Date;
        _statsTo = ToDatePicker.SelectedDate?.Date;
        if (_statsFrom.HasValue && _statsTo.HasValue && _statsFrom > _statsTo)
        {
            MessageBox.Show(this, "La date de début doit être antérieure ou égale à la date de fin.",
                "Période invalide", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        RefreshStats();
    }

    private void RefreshStats()
    {
        if (_monitor is null || SessionsGrid is null) return;
        var sessions = _monitor.Data.Sessions ?? [];
        var filtered = sessions.Where(session =>
        {
            var localStart = session.StartedAt.ToLocalTime().Date;
            return (!_statsFrom.HasValue || localStart >= _statsFrom.Value.Date)
                && (!_statsTo.HasValue || localStart <= _statsTo.Value.Date);
        }).OrderByDescending(session => session.StartedAt).ToList();

        var totalSeconds = filtered.Sum(session => Math.Max(0, session.DurationSeconds));
        StatsTotalText.Text = FormatDuration(totalSeconds);
        StatsCountText.Text = filtered.Count.ToString(CultureInfo.CurrentCulture);
        StatsAverageText.Text = filtered.Count == 0 ? "0 min" : FormatDuration(totalSeconds / filtered.Count);
        StatsGamesText.Text = filtered.Select(session => session.GameId).Distinct(StringComparer.OrdinalIgnoreCase).Count()
            .ToString(CultureInfo.CurrentCulture);

        _topGameRows.Clear();
        foreach (var group in filtered.GroupBy(session => session.GameId, StringComparer.OrdinalIgnoreCase)
                     .Select(group => new TopGameRow(
                         group.OrderByDescending(x => x.StartedAt).First().GameName,
                         group.Sum(x => x.DurationSeconds), group.Count()))
                     .OrderByDescending(x => x.TotalSeconds))
            _topGameRows.Add(group);

        RefreshPieChart(filtered);

        _sessionRows.Clear();
        foreach (var session in filtered)
            _sessionRows.Add(new SessionRow(session));
    }

    private void RefreshPieChart(IReadOnlyCollection<SessionRecord> sessions)
    {
        PieChartCanvas.Children.Clear();
        var palette = new[] { "#38BDF8", "#A78BFA", "#34D399", "#FBBF24", "#F472B6", "#FB7185", "#2DD4BF", "#A3E635", "#818CF8", "#F97316" };
        var groups = sessions
            .GroupBy(session => session.GameId, StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Name = group.OrderByDescending(item => item.StartedAt).First().GameName,
                Seconds = group.Sum(item => Math.Max(0, item.DurationSeconds))
            })
            .Where(item => item.Seconds > 0)
            .OrderByDescending(item => item.Seconds)
            .ToList();
        var total = groups.Sum(item => item.Seconds);
        var legend = new List<PieLegendRow>();
        for (var i = 0; i < groups.Count; i++)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(palette[i % palette.Length]));
            brush.Freeze();
            var percent = total == 0 ? 0 : groups[i].Seconds * 100d / total;
            legend.Add(new PieLegendRow(brush, $"{groups[i].Name}  {percent:0.#} %"));
        }
        PieLegendItems.ItemsSource = legend;

        if (total <= 0)
        {
            PieChartCanvas.Children.Add(new TextBlock
            {
                Text = "Aucune donnée",
                Foreground = new SolidColorBrush(Color.FromRgb(160, 174, 192)),
                FontSize = 10,
                Width = 118,
                TextAlignment = TextAlignment.Center
            });
            return;
        }

        const double center = 59;
        const double radius = 55;
        if (groups.Count == 1)
        {
            var brush = (SolidColorBrush)legend[0].Brush;
            PieChartCanvas.Children.Add(new Ellipse { Width = radius * 2, Height = radius * 2, Fill = brush });
            Canvas.SetLeft(PieChartCanvas.Children[^1], center - radius);
            Canvas.SetTop(PieChartCanvas.Children[^1], center - radius);
            return;
        }

        var startAngle = -90d;
        for (var i = 0; i < groups.Count; i++)
        {
            var sweep = groups[i].Seconds * 360d / total;
            if (sweep <= 0) continue;
            var start = PointOnCircle(center, center, radius, startAngle);
            var end = PointOnCircle(center, center, radius, startAngle + sweep);
            var figure = new PathFigure { StartPoint = new Point(center, center), IsClosed = true };
            figure.Segments.Add(new LineSegment(start, true));
            figure.Segments.Add(new ArcSegment(end, new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise, true));
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            PieChartCanvas.Children.Add(new System.Windows.Shapes.Path
            {
                Data = geometry,
                Fill = legend[i].Brush,
                Stroke = new SolidColorBrush(Color.FromRgb(36, 41, 56)),
                StrokeThickness = 1
            });
            startAngle += sweep;
        }
    }

    private static Point PointOnCircle(double cx, double cy, double radius, double angleDegrees)
    {
        var radians = angleDegrees * Math.PI / 180d;
        return new Point(cx + radius * Math.Cos(radians), cy + radius * Math.Sin(radians));
    }

    private void ExportSessions_Click(object sender, RoutedEventArgs e)
    {
        if (_monitor is null) return;
        var sessions = _monitor.Data.Sessions.Where(session =>
        {
            var localStart = session.StartedAt.ToLocalTime().Date;
            return (!_statsFrom.HasValue || localStart >= _statsFrom.Value.Date)
                && (!_statsTo.HasValue || localStart <= _statsTo.Value.Date);
        }).OrderBy(session => session.StartedAt).ToList();

        var dialog = new SaveFileDialog
        {
            Title = "Exporter l'historique des sessions",
            Filter = "Fichier CSV (*.csv)|*.csv",
            FileName = $"GameTimeTracker-sessions-{DateTime.Today:yyyy-MM-dd}.csv"
        };
        if (dialog.ShowDialog(this) != true) return;

        static string Csv(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
        var builder = new StringBuilder();
        builder.AppendLine("Jeu;Début;Fin;Durée (secondes);Durée;Motif de clôture");
        foreach (var session in sessions)
        {
            builder.Append(Csv(session.GameName)).Append(';')
                .Append(Csv(session.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"))).Append(';')
                .Append(Csv(session.EndedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"))).Append(';')
                .Append(session.DurationSeconds).Append(';')
                .Append(Csv(FormatDuration(session.DurationSeconds))).Append(';')
                .AppendLine(Csv(session.EndReason));
        }
        File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(true));
        MessageBox.Show(this, $"{sessions.Count} session(s) exportée(s).", "Export terminé",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static string FormatDuration(long seconds)
    {
        var duration = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours} h {duration.Minutes:D2} min"
            : $"{(int)duration.TotalMinutes} min";
    }

    private async void AddGame_Click(object sender, RoutedEventArgs e)
    {
        if (_monitor is null) return;

        var dialog = new AddGameDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;

        var added = await _monitor.AddGameAsync(dialog.GameName, dialog.ExecutablePath);
        if (added)
        {
            MessageBox.Show(this,
                "Le jeu a été ajouté. S'il est déjà lancé, il sera pris en compte au prochain cycle de surveillance.",
                "GameTime Tracker", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            MessageBox.Show(this,
                "Impossible d'ajouter ce jeu. Vérifie que le fichier existe, qu'il n'est pas déjà présent et qu'il n'est pas dans les processus ignorés. Pour un processus ignoré, réautorise-le d'abord dans l'onglet correspondant.",
                "Ajout impossible", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_monitor is null || sender is not Button { Tag: string id }) return;
        var game = _monitor.Data.Games.FirstOrDefault(g => g.Id == id);
        if (game is null) return;
        var dialog = new RenameDialog(game.Name) { Owner = this };
        if (dialog.ShowDialog() == true)
            await _monitor.RenameGameAsync(id, dialog.GameName);
    }

    private async void Ignore_Click(object sender, RoutedEventArgs e)
    {
        if (_monitor is null || sender is not Button { Tag: string id }) return;
        var game = _monitor.Data.Games.FirstOrDefault(g => g.Id == id);
        if (game is null) return;
        var result = MessageBox.Show(this,
            $"Ignorer définitivement cet exécutable ?\n\n{game.ExecutablePath}\n\nIl disparaîtra de la liste et ne sera plus suivi. Tu pourras le réautoriser dans l'onglet « Processus ignorés ». ",
            "Ignorer ce processus", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes) await _monitor.IgnoreGameAsync(id);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_monitor is null || sender is not Button { Tag: string id }) return;
        var game = _monitor.Data.Games.FirstOrDefault(g => g.Id == id);
        if (game is null) return;
        var result = MessageBox.Show(this,
            $"Supprimer les statistiques de {game.Name} ?\n\nAttention : si le processus est toujours détecté, il pourra être ajouté à nouveau.",
            "Supprimer les statistiques", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result == MessageBoxResult.Yes) await _monitor.DeleteGameAsync(id);
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_monitor is null || sender is not Button { Tag: string path }) return;
        await _monitor.RestoreIgnoredAsync(path);
    }

    private async void OnClosed(object? sender, EventArgs e)
    {
        _sessionDisplayTimer.Stop();
        if (_monitor is not null) await _monitor.DisposeAsync();
    }

    private sealed class PieLegendRow
    {
        public Brush Brush { get; }
        public string Label { get; }
        public PieLegendRow(Brush brush, string label) { Brush = brush; Label = label; }
    }

    private sealed class SessionRow
    {
        public string GameName { get; }
        public string DateText { get; }
        public string StartText { get; }
        public string EndText { get; }
        public string FormattedDuration { get; }
        public string EndReason { get; }
        public SessionRow(SessionRecord session)
        {
            var start = session.StartedAt.ToLocalTime();
            var end = session.EndedAt.ToLocalTime();
            GameName = session.GameName;
            DateText = start.ToString("dd/MM/yyyy");
            StartText = start.ToString("HH:mm");
            EndText = end.ToString("HH:mm");
            FormattedDuration = FormatDuration(session.DurationSeconds);
            EndReason = session.EndReason;
        }
    }

    private sealed class TopGameRow
    {
        public string GameName { get; }
        public long TotalSeconds { get; }
        public int SessionCount { get; }
        public string FormattedDuration => FormatDuration(TotalSeconds);
        public TopGameRow(string gameName, long totalSeconds, int sessionCount)
        {
            GameName = gameName;
            TotalSeconds = totalSeconds;
            SessionCount = sessionCount;
        }
    }

    private sealed class GameRow
    {
        public string Id { get; }
        public string Name { get; }
        public ImageSource? Icon { get; }
        public string FormattedTime { get; }
        public string LastPlayed { get; }
        public long TotalSeconds { get; }
        public long LastPlayedSortKey { get; }

        public GameRow(GameRecord game, long todaySeconds)
        {
            Id = game.Id;
            Name = game.Name;
            Icon = ExtractExecutableIcon(game.ExecutablePath);
            TotalSeconds = todaySeconds;
            LastPlayedSortKey = game.LastPlayed?.UtcTicks ?? 0;
            var duration = TimeSpan.FromSeconds(todaySeconds);
            FormattedTime = $"{(int)duration.TotalHours} h {duration.Minutes:D2} min";
            LastPlayed = game.LastPlayed?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "Jamais";
        }
    }

    private static ImageSource? ExtractExecutableIcon(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return null;
        lock (IconCache)
        {
            if (IconCache.TryGetValue(executablePath, out var cached)) return cached;
        }
        if (!System.IO.File.Exists(executablePath)) return null;

        IntPtr iconHandle = IntPtr.Zero;
        try
        {
            var info = new SHFILEINFO();
            var result = SHGetFileInfo(executablePath, 0, ref info,
                (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_SMALLICON);
            iconHandle = info.hIcon;
            if (result == IntPtr.Zero || iconHandle == IntPtr.Zero) return null;

            var source = Imaging.CreateBitmapSourceFromHIcon(
                iconHandle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
            source.Freeze();
            lock (IconCache) IconCache[executablePath] = source;
            return source;
        }
        catch
        {
            lock (IconCache) IconCache[executablePath] = null;
            return null;
        }
        finally
        {
            if (iconHandle != IntPtr.Zero) DestroyIcon(iconHandle);
        }
    }

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_SMALLICON = 0x000000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
        ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private sealed class IgnoredRow
    {
        public string ExecutableName { get; }
        public string ExecutablePath { get; }
        public IgnoredRow(IgnoredProcess item)
        {
            ExecutableName = item.ExecutableName;
            ExecutablePath = item.ExecutablePath;
        }
    }
}
