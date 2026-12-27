using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using GameTimeTracker.Models;

namespace GameTimeTracker;

public partial class AnnualSummaryWindow : Window
{
    private sealed class RankingRow
    {
        public int Rank { get; init; }
        public string Name { get; init; } = "";
        public string Value { get; init; } = "";
    }

    public AnnualSummaryWindow(int year, IReadOnlyCollection<SessionRecord> sessions)
    {
        InitializeComponent();
        BuildReport(year, sessions);
    }

    private void BuildReport(int year, IReadOnlyCollection<SessionRecord> sessions)
    {
        var yearStart = new DateTime(year, 1, 1);
        var yearEndExclusive = yearStart.AddYears(1);
        var today = DateTime.Today;
        var reportEnd = year == today.Year ? today.AddDays(1) : yearEndExclusive;
        TitleText.Text = $"Ton année gaming {year}";
        SubtitleText.Text = $"Du 1er janvier au {(reportEnd.AddDays(-1)):d MMMM yyyy} · Bilan calculé à partir de l'historique des sessions";

        var dailySeconds = new Dictionary<DateTime, double>();
        for (var day = yearStart; day < yearEndExclusive; day = day.AddDays(1)) dailySeconds[day] = 0;

        var gameTotals = new Dictionary<string, (string Name, double Seconds, int Sessions)>(StringComparer.OrdinalIgnoreCase);
        var includedSessions = 0;
        foreach (var session in sessions)
        {
            var start = session.StartedAt.ToLocalTime().DateTime;
            var end = session.EndedAt.ToLocalTime().DateTime;
            if (end <= start) continue;
            var clippedStart = start < yearStart ? yearStart : start;
            var clippedEnd = end > reportEnd ? reportEnd : end;
            if (clippedEnd <= clippedStart) continue;

            var secondsInYear = (clippedEnd - clippedStart).TotalSeconds;
            var key = string.IsNullOrWhiteSpace(session.GameId) ? session.GameName : session.GameId;
            if (gameTotals.TryGetValue(key, out var current))
                gameTotals[key] = (current.Name, current.Seconds + secondsInYear, current.Sessions + 1);
            else
                gameTotals[key] = (session.GameName, secondsInYear, 1);
            includedSessions++;

            var cursor = clippedStart;
            while (cursor < clippedEnd)
            {
                var day = cursor.Date;
                var nextDay = day.AddDays(1);
                var segmentEnd = clippedEnd < nextDay ? clippedEnd : nextDay;
                if (dailySeconds.ContainsKey(day)) dailySeconds[day] += (segmentEnd - cursor).TotalSeconds;
                cursor = segmentEnd;
            }
        }

        var totalSeconds = dailySeconds.Values.Sum();
        TotalTimeText.Text = FormatDuration(totalSeconds);
        SessionCountText.Text = includedSessions.ToString("N0", CultureInfo.CurrentCulture);

        TopTimeGrid.ItemsSource = gameTotals.Values.OrderByDescending(x => x.Seconds)
            .Select((x, i) => new RankingRow { Rank = i + 1, Name = x.Name, Value = FormatDuration(x.Seconds) }).ToList();
        TopSessionsGrid.ItemsSource = gameTotals.Values.OrderByDescending(x => x.Sessions).ThenByDescending(x => x.Seconds)
            .Select((x, i) => new RankingRow { Rank = i + 1, Name = x.Name, Value = x.Sessions.ToString("N0", CultureInfo.CurrentCulture) }).ToList();
        TopDaysGrid.ItemsSource = dailySeconds.Where(x => x.Value > 0).OrderByDescending(x => x.Value).Take(5)
            .Select((x, i) => new RankingRow { Rank = i + 1, Name = x.Key.ToString("dddd d MMMM", CultureInfo.GetCultureInfo("fr-FR")), Value = FormatDuration(x.Value) }).ToList();

        var longestStreak = 0;
        var currentStreak = 0;
        foreach (var day in dailySeconds.OrderBy(x => x.Key))
        {
            if (day.Value > 0) { currentStreak++; longestStreak = Math.Max(longestStreak, currentStreak); }
            else currentStreak = 0;
        }
        StreakText.Text = $"{longestStreak} jour{(longestStreak > 1 ? "s" : "")}";
        DrawDailyChart(year, dailySeconds);

        FootnoteText.Text = year == today.Year
            ? "Bilan provisoire : les jours à venir sont laissés vides. Les sessions en cours seront ajoutées après leur clôture."
            : "Bilan annuel basé sur les sessions terminées enregistrées dans GameTime Tracker.";
    }

    private void DrawDailyChart(int year, IReadOnlyDictionary<DateTime, double> dailySeconds)
    {
        DailyChartCanvas.Children.Clear();
        const double left = 34;
        const double top = 14;
        const double chartHeight = 190;
        const double barWidth = 2.05;
        const double gap = 0.78;
        var days = dailySeconds.OrderBy(x => x.Key).ToList();
        var maxHours = days.Count == 0 ? 0 : days.Max(x => x.Value) / 3600d;
        if (maxHours <= 0) maxHours = 1;
        var scaleMax = Math.Ceiling(maxHours);
        var plotWidth = days.Count * (barWidth + gap);
        DailyChartCanvas.Width = Math.Max(1080, left + plotWidth + 12);

        for (var line = 0; line <= 4; line++)
        {
            var y = top + chartHeight - (chartHeight * line / 4d);
            var grid = new Line { X1 = left, X2 = left + plotWidth, Y1 = y, Y2 = y, Stroke = new SolidColorBrush(Color.FromRgb(58, 67, 85)), StrokeThickness = 1 };
            DailyChartCanvas.Children.Add(grid);
            var label = new TextBlock { Text = (scaleMax * line / 4d).ToString("0.#", CultureInfo.CurrentCulture), Foreground = new SolidColorBrush(Color.FromRgb(160, 174, 192)), FontSize = 10, Width = 28, TextAlignment = TextAlignment.Right };
            Canvas.SetLeft(label, 1); Canvas.SetTop(label, y - 8); DailyChartCanvas.Children.Add(label);
        }

        for (var i = 0; i < days.Count; i++)
        {
            var day = days[i];
            var hours = day.Value / 3600d;
            var height = hours <= 0 ? 0 : Math.Max(1, chartHeight * hours / scaleMax);
            if (height > 0)
            {
                var bar = new Rectangle
                {
                    Width = barWidth,
                    Height = height,
                    Fill = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                    ToolTip = $"{day.Key:dddd d MMMM yyyy}\n{FormatDuration(day.Value)}"
                };
                Canvas.SetLeft(bar, left + i * (barWidth + gap));
                Canvas.SetTop(bar, top + chartHeight - height);
                DailyChartCanvas.Children.Add(bar);
            }

            if (day.Key.Day == 1)
            {
                var month = new TextBlock { Text = day.Key.ToString("MMM", CultureInfo.GetCultureInfo("fr-FR")), Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)), FontSize = 10 };
                Canvas.SetLeft(month, left + i * (barWidth + gap));
                Canvas.SetTop(month, top + chartHeight + 8);
                DailyChartCanvas.Children.Add(month);
            }
        }
        ChartScaleText.Text = $"Échelle verticale : heures jouées par jour · Maximum observé : {maxHours:0.##} h · {DateTime.IsLeapYear(year) switch { true => "366 jours", false => "365 jours" }}";
    }

    private static string FormatDuration(double seconds)
    {
        var totalMinutes = (long)Math.Round(Math.Max(0, seconds) / 60d, MidpointRounding.AwayFromZero);
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        return hours > 0 ? $"{hours} h {minutes:D2} min" : $"{minutes} min";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
