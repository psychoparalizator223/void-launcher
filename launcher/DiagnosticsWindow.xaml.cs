using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;

namespace VOID.Launcher;

public sealed class DiagnosticIssue
{
    public string Level { get; set; } = "INFO";
    public string Subject { get; set; } = "";
    public string Message { get; set; } = "";
}

public partial class DiagnosticsWindow : Window
{
    private readonly string _modsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", "mods");
    private readonly ObservableCollection<DiagnosticIssue> _issues = new();

    public DiagnosticsWindow()
    {
        InitializeComponent();
        IssuesGrid.ItemsSource = _issues;
        Scan();
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => Scan();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Scan()
    {
        _issues.Clear();
        Directory.CreateDirectory(_modsPath);
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = Directory.EnumerateFiles(_modsPath, "*.jar").ToArray();
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            try
            {
                using var archive = ZipFile.OpenRead(file);
                var entry = archive.GetEntry("fabric.mod.json");
                if (entry is null)
                {
                    _issues.Add(new() { Level = "WARNING", Subject = name, Message = "Не найден fabric.mod.json — возможно, это не Fabric-мод." });
                    continue;
                }

                using var stream = entry.Open();
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;
                var id = root.TryGetProperty("id", out var idNode) ? idNode.GetString() : null;
                if (string.IsNullOrWhiteSpace(id))
                {
                    _issues.Add(new() { Level = "ERROR", Subject = name, Message = "В metadata отсутствует корректный mod id." });
                    continue;
                }

                if (ids.TryGetValue(id, out var previous))
                    _issues.Add(new() { Level = "ERROR", Subject = id, Message = $"Повторяющийся mod id: {previous} и {name}." });
                else
                    ids[id] = name;

                if (root.TryGetProperty("depends", out var depends) && depends.ValueKind == JsonValueKind.Object)
                {
                    foreach (var dependency in depends.EnumerateObject())
                    {
                        if (dependency.NameEquals("minecraft") || dependency.NameEquals("java")) continue;
                        if (!ids.ContainsKey(dependency.Name) && !files.Any(f => Path.GetFileName(f).Contains(dependency.Name, StringComparison.OrdinalIgnoreCase)))
                            _issues.Add(new() { Level = "WARNING", Subject = id, Message = $"Зависимость '{dependency.Name}' не обнаружена среди установленных модов (проверь вручную)." });
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or UnauthorizedAccessException)
            {
                _issues.Add(new() { Level = "ERROR", Subject = name, Message = "JAR повреждён или metadata не читается: " + ex.Message });
            }
        }

        if (_issues.Count == 0)
            _issues.Add(new() { Level = "OK", Subject = "VOID", Message = "Явных проблем в проверенных JAR не найдено." });
        var errors = _issues.Count(x => x.Level == "ERROR");
        var warnings = _issues.Count(x => x.Level == "WARNING");
        SummaryText.Text = $"{files.Length} JAR SCANNED  /  {errors} ERRORS  /  {warnings} WARNINGS";
        PathText.Text = _modsPath;
    }
}