using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;

namespace VOID.Launcher;

public sealed class ModItem
{
    public string FileName { get; set; } = "";
    public string ModId { get; set; } = "Unknown";
    public string Version { get; set; } = "—";
    public string Status { get; set; } = "Enabled";
    public string FullPath { get; set; } = "";
    public bool IsEnabled => Status == "Enabled";
}

public partial class ModManagerWindow : Window
{
    private readonly string _modsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", "mods");
    private readonly ObservableCollection<ModItem> _items = new();

    public ModManagerWindow()
    {
        InitializeComponent();
        ModsGrid.ItemsSource = _items;
        LoadMods();
    }

    private void LoadMods()
    {
        _items.Clear();
        Directory.CreateDirectory(_modsPath);
        foreach (var file in Directory.EnumerateFiles(_modsPath).Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase)).OrderBy(Path.GetFileName))
        {
            var enabled = file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
            var item = ReadMetadata(file, enabled);
            _items.Add(item);
        }
        var active = _items.Count(x => x.IsEnabled);
        SummaryText.Text = $"{active} ENABLED  /  {_items.Count - active} DISABLED  /  {_items.Count} TOTAL";
        StatusText.Text = $"Local folder: {_modsPath}";
    }

    private static ModItem ReadMetadata(string path, bool enabled)
    {
        var item = new ModItem { FullPath = path, FileName = Path.GetFileName(path), Status = enabled ? "Enabled" : "Disabled" };
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry("fabric.mod.json");
            if (entry is null) return item;
            using var stream = entry.Open();
            using var doc = JsonDocument.Parse(stream);
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var id)) item.ModId = id.GetString() ?? "Unknown";
            if (root.TryGetProperty("version", out var version)) item.Version = version.ValueKind == JsonValueKind.String ? version.GetString() ?? "—" : version.ToString();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or UnauthorizedAccessException)
        {
            item.ModId = "Invalid JAR";
            item.Version = "Unreadable";
        }
        return item;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => LoadMods();

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import Fabric mod", Filter = "Mod files (*.jar)|*.jar", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        var imported = 0;
        foreach (var source in dialog.FileNames)
        {
            try
            {
                using (ZipFile.OpenRead(source)) { }
                var destination = Path.Combine(_modsPath, Path.GetFileName(source));
                if (File.Exists(destination) || File.Exists(destination + ".disabled"))
                {
                    StatusText.Text = $"Skipped existing file: {Path.GetFileName(source)}";
                    continue;
                }
                File.Copy(source, destination);
                imported++;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show($"Не удалось импортировать {Path.GetFileName(source)}:\n{ex.Message}", "VOID Import", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        LoadMods();
        StatusText.Text = $"Imported {imported} file(s).";
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (ModsGrid.SelectedItem is not ModItem selected) { StatusText.Text = "Сначала выбери мод в списке."; return; }
        try
        {
            var destination = selected.IsEnabled ? selected.FullPath + ".disabled" : selected.FullPath[..^".disabled".Length];
            if (File.Exists(destination)) { StatusText.Text = "Файл назначения уже существует — изменение отменено."; return; }
            File.Move(selected.FullPath, destination);
            LoadMods();
            StatusText.Text = $"Updated: {selected.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "VOID Mod Manager", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_modsPath);
        Process.Start(new ProcessStartInfo("explorer.exe", _modsPath) { UseShellExecute = true });
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}