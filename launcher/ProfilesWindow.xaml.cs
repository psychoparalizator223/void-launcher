using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace VOID.Launcher;

public sealed class GameProfile
{
    public string Name { get; set; } = "";
    public string GameVersion { get; set; } = "1.21.1";
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public string State { get; set; } = "Saved";
    public DateTime? SnapshotAt { get; set; }
    public List<string> SnapshotFiles { get; set; } = new();
}

public partial class ProfilesWindow : Window
{
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VOID", "Launcher");
    private readonly string _minecraft = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
    private string DataFile => Path.Combine(_folder, "profiles.json");
    private string ModsPath => Path.Combine(_minecraft, "mods");
    private readonly ObservableCollection<GameProfile> _profiles = new();
    private string _active = "Default";

    public ProfilesWindow()
    {
        InitializeComponent();
        ProfilesGrid.ItemsSource = _profiles;
        LoadProfiles();
    }

    private static JsonSerializerOptions JsonOptions => new() { WriteIndented = true };
    private static string ProfileKey(string name) => Convert.ToHexString(Encoding.UTF8.GetBytes(name));
    private string SnapshotFolder(GameProfile profile) => Path.Combine(_folder, "Profiles", ProfileKey(profile.Name), "mods");

    private void LoadProfiles()
    {
        Directory.CreateDirectory(_folder);
        try
        {
            if (File.Exists(DataFile))
            {
                var data = JsonSerializer.Deserialize<ProfileStore>(File.ReadAllText(DataFile));
                if (data is not null)
                {
                    _active = data.ActiveProfile;
                    foreach (var profile in data.Profiles) _profiles.Add(profile);
                }
            }
        }
        catch (JsonException)
        {
            StatusText.Text = "Файл профилей повреждён. Исходный файл не изменён.";
        }
        if (_profiles.Count == 0 && !File.Exists(DataFile))
        {
            _profiles.Add(new GameProfile { Name = "Default", State = "Active" });
            SaveProfiles();
        }
        if (!_profiles.Any(p => p.Name.Equals(_active, StringComparison.OrdinalIgnoreCase)))
            _active = _profiles.FirstOrDefault()?.Name ?? "Default";
        MarkActive();
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        var name = ProfileNameBox.Text.Trim();
        if (name.Length is < 2 or > 32 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            StatusText.Text = "Имя должно содержать от 2 до 32 допустимых символов.";
            return;
        }
        if (_profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText.Text = "Профиль с таким именем уже существует.";
            return;
        }
        _profiles.Add(new GameProfile { Name = name });
        ProfileNameBox.Clear();
        SaveProfiles();
        StatusText.Text = $"Профиль «{name}» создан. Теперь сохрани в него набор модов.";
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Сначала выбери профиль."; return; }
        if (!Directory.Exists(ModsPath)) { StatusText.Text = "Папка mods пока не существует."; return; }

        var files = Directory.GetFiles(ModsPath)
            .Where(p => p.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                        p.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var destination = SnapshotFolder(profile);
        Directory.CreateDirectory(destination);
        foreach (var file in files)
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);

        profile.SnapshotFiles = files.Select(Path.GetFileName).ToList()!;
        profile.SnapshotAt = DateTime.UtcNow;
        SaveProfiles();
        StatusText.Text = $"Снимок сохранён: {files.Length} файлов модов.";
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Выбери профиль."; return; }
        if (profile.SnapshotAt is null || profile.SnapshotFiles.Count == 0)
        {
            StatusText.Text = "У профиля нет снимка модов. Сначала нажми CAPTURE MODS.";
            return;
        }

        var source = SnapshotFolder(profile);
        if (!Directory.Exists(source) || profile.SnapshotFiles.Any(name => !File.Exists(Path.Combine(source, name))))
        {
            StatusText.Text = "Снимок неполный или повреждён. Применение отменено.";
            return;
        }

        if (MessageBox.Show(
            "Текущие моды будут сохранены в резервную копию. Активные моды, отсутствующие в выбранном профиле, будут отключены, а файлы снимка восстановлены. Продолжить?",
            "VOID · Apply profile", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        try
        {
            Directory.CreateDirectory(ModsPath);
            var rollback = Path.Combine(_folder, "Backups", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(rollback);
            var current = Directory.GetFiles(ModsPath)
                .Where(p => p.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                            p.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase)).ToArray();

            foreach (var file in current)
                File.Copy(file, Path.Combine(rollback, Path.GetFileName(file)), true);

            var desired = new HashSet<string>(profile.SnapshotFiles, StringComparer.OrdinalIgnoreCase);
            foreach (var file in current.Where(p => p.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)))
            {
                var name = Path.GetFileName(file);
                if (!desired.Contains(name))
                {
                    var disabled = file + ".disabled";
                    if (!File.Exists(disabled)) File.Move(file, disabled);
                }
            }

            try
            {
                foreach (var name in profile.SnapshotFiles)
                    File.Copy(Path.Combine(source, name), Path.Combine(ModsPath, name), true);
            }
            catch
            {
                // Best-effort rollback: restore the pre-apply state from the backup.
                foreach (var file in Directory.GetFiles(ModsPath)
                    .Where(p => p.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                                p.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase)))
                    File.Delete(file);
                foreach (var file in Directory.GetFiles(rollback))
                    File.Copy(file, Path.Combine(ModsPath, Path.GetFileName(file)), true);
                throw;
            }

            _active = profile.Name;
            MarkActive();
            SaveProfiles();
            StatusText.Text = $"Профиль применён. Резервная копия: {Path.GetFileName(rollback)}.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось применить профиль: {ex.Message}. Проверь резервную копию в %AppData%\\VOID\\Launcher\\Backups.";
        }
    }

    private void Activate_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Выбери профиль."; return; }
        _active = profile.Name;
        MarkActive();
        SaveProfiles();
        StatusText.Text = $"Активный профиль: {profile.Name}. Для переключения модов используй APPLY PROFILE.";
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Выбери профиль."; return; }
        if (profile.Name.Equals(_active, StringComparison.OrdinalIgnoreCase)) { StatusText.Text = "Нельзя удалить активный профиль."; return; }
        if (MessageBox.Show($"Удалить профиль «{profile.Name}» и его снимок? Резервные копии не затрагиваются.", "VOID Profiles", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _profiles.Remove(profile);
        var snapshot = Path.Combine(_folder, "Profiles", ProfileKey(profile.Name));
        if (Directory.Exists(snapshot)) Directory.Delete(snapshot, true);
        SaveProfiles();
        StatusText.Text = "Профиль и его снимок удалены.";
    }

    private void MarkActive()
    {
        foreach (var profile in _profiles)
            profile.State = profile.Name.Equals(_active, StringComparison.OrdinalIgnoreCase) ? "Active" : "Saved";
        ProfilesGrid.Items.Refresh();
        CountText.Text = $"{_profiles.Count} PROFILES";
    }

    private void SaveProfiles()
    {
        Directory.CreateDirectory(_folder);
        var temp = DataFile + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new ProfileStore { ActiveProfile = _active, Profiles = _profiles.ToList() }, JsonOptions));
        File.Move(temp, DataFile, true);
        MarkActive();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private sealed class ProfileStore
    {
        public string ActiveProfile { get; set; } = "Default";
        public List<GameProfile> Profiles { get; set; } = new();
    }
}