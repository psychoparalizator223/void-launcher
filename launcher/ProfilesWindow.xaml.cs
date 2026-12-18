using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Diagnostics;

namespace VOID.Launcher;

public sealed class GameProfile
{
    public string Name { get; set; } = "";
    public string GameVersion { get; set; } = "1.21.1";
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public string State { get; set; } = "Saved";
    public DateTime? SnapshotAt { get; set; }
    public List<string> SnapshotFiles { get; set; } = new();
    public string GameDirectory { get; set; } = "";
}

public partial class ProfilesWindow : Window
{
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VOID", "Launcher");
    private readonly string _minecraft = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
    private string DataFile => Path.Combine(_folder, "profiles.json");
    private string LegacyModsPath => Path.Combine(_minecraft, "mods");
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
    private string ProfileRoot(GameProfile profile) => Path.Combine(_minecraft, "void-profiles", ProfileKey(profile.Name));
    private string ProfileMods(GameProfile profile) => Path.Combine(ProfileRoot(profile), "mods");
    private string SnapshotFolder(GameProfile profile) => Path.Combine(_folder, "Profiles", ProfileKey(profile.Name), "mods");

    private void EnsureProfileDirectory(GameProfile profile)
    {
        var root = ProfileRoot(profile);
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(ProfileMods(profile));
        Directory.CreateDirectory(Path.Combine(root, "config"));
        Directory.CreateDirectory(Path.Combine(root, "resourcepacks"));
        Directory.CreateDirectory(Path.Combine(root, "shaderpacks"));
        Directory.CreateDirectory(Path.Combine(root, "saves"));
        profile.GameDirectory = root;
    }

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
                    foreach (var profile in data.Profiles)
                    {
                        if (string.IsNullOrWhiteSpace(profile.GameDirectory))
                            profile.GameDirectory = ProfileRoot(profile);
                        _profiles.Add(profile);
                    }
                }
            }
        }
        catch (JsonException) { StatusText.Text = "Файл профилей повреждён. Исходный файл не изменён."; }

        if (_profiles.Count == 0 && !File.Exists(DataFile))
        {
            var initial = new GameProfile { Name = "Default" };
            EnsureProfileDirectory(initial);
            // One-time, non-destructive migration: seed the isolated Default profile from the old shared mods folder.
            if (Directory.Exists(LegacyModsPath))
                foreach (var file in ModFiles(LegacyModsPath))
                    File.Copy(file, Path.Combine(ProfileMods(initial), Path.GetFileName(file)), false);
            _profiles.Add(initial);
            SaveProfiles();
        }
        foreach (var profile in _profiles) EnsureProfileDirectory(profile);
        if (!_profiles.Any(p => p.Name.Equals(_active, StringComparison.OrdinalIgnoreCase)))
            _active = _profiles.FirstOrDefault()?.Name ?? "Default";
        MarkActive();
    }

    private static string[] ModFiles(string folder) =>
        Directory.Exists(folder) ? Directory.GetFiles(folder).Where(p =>
            p.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase)).ToArray() : Array.Empty<string>();

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        var name = ProfileNameBox.Text.Trim();
        if (name.Length is < 2 or > 32 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        { StatusText.Text = "Имя должно содержать от 2 до 32 допустимых символов."; return; }
        if (_profiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        { StatusText.Text = "Профиль с таким именем уже существует."; return; }
        if (!VoidAuthService.Instance.IsPremium && _profiles.Count >= 1)
        { StatusText.Text = "В Free доступен один игровой профиль. Войди в Premium-аккаунт, чтобы создавать дополнительные профили."; return; }
        var profile = new GameProfile { Name = name };
        EnsureProfileDirectory(profile);
        _profiles.Add(profile);
        ProfileNameBox.Clear();
        SaveProfiles();
        StatusText.Text = $"Создан изолированный профиль «{name}». Его папки mods и config отделены от остальных.";
    }

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Сначала выбери профиль."; return; }
        EnsureProfileDirectory(profile);
        var files = ModFiles(ProfileMods(profile));
        var destination = SnapshotFolder(profile);
        if (Directory.Exists(destination)) Directory.Delete(destination, true);
        Directory.CreateDirectory(destination);
        foreach (var file in files) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), false);
        profile.SnapshotFiles = files.Select(Path.GetFileName).ToList()!;
        profile.SnapshotAt = DateTime.UtcNow;
        SaveProfiles();
        StatusText.Text = $"Снимок сохранён: {files.Length} файлов из изолированной папки профиля.";
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Выбери профиль."; return; }
        if (profile.SnapshotAt is null) { StatusText.Text = "У профиля нет снимка. Сначала нажми CAPTURE MODS."; return; }
        var source = SnapshotFolder(profile);
        if (!Directory.Exists(source) || profile.SnapshotFiles.Any(name => !File.Exists(Path.Combine(source, name))))
        { StatusText.Text = "Снимок неполный или повреждён. Применение отменено."; return; }
        if (MessageBox.Show("Содержимое папки mods выбранного изолированного профиля будет заменено снимком. Перед этим создаётся резервная копия. Продолжить?",
            "VOID · Apply profile", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        EnsureProfileDirectory(profile);
        var mods = ProfileMods(profile);
        var rollback = Path.Combine(_folder, "Backups", ProfileKey(profile.Name), DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        try
        {
            Directory.CreateDirectory(rollback);
            foreach (var file in ModFiles(mods))
                File.Copy(file, Path.Combine(rollback, Path.GetFileName(file)), false);
            try
            {
                foreach (var file in ModFiles(mods)) File.Delete(file);
                foreach (var name in profile.SnapshotFiles)
                    File.Copy(Path.Combine(source, name), Path.Combine(mods, name), false);
            }
            catch
            {
                foreach (var file in ModFiles(mods)) File.Delete(file);
                foreach (var file in Directory.GetFiles(rollback))
                    File.Copy(file, Path.Combine(mods, Path.GetFileName(file)), true);
                throw;
            }
            _active = profile.Name;
            MarkActive();
            SaveProfiles();
            StatusText.Text = $"Профиль применён в отдельную папку. Backup: {Path.GetFileName(rollback)}.";
        }
        catch (Exception ex) { StatusText.Text = $"Не удалось применить профиль: {ex.Message}. Backup сохранён в %AppData%\\VOID\\Launcher\\Backups."; }
    }

    private void InstallFabric_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile)
        {
            StatusText.Text = "Сначала выбери профиль для установки Fabric.";
            return;
        }

        var installer = new FabricInstallerWindow(profile, (_, _) =>
        {
            SaveProfiles();
            StatusText.Text = $"Fabric установлен для Minecraft {profile.GameVersion}. Теперь нажми ADD TO MINECRAFT.";
        }) { Owner = this };
        installer.ShowDialog();
        ProfilesGrid.Items.Refresh();
    }

    private void Register_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Сначала выбери профиль."; return; }
        var versions = Path.Combine(_minecraft, "versions");
        var fabricFolder = Directory.Exists(versions)
            ? Directory.GetDirectories(versions, $"fabric-loader-*-{profile.GameVersion}")
                .OrderByDescending(Directory.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
        if (fabricFolder is null)
        {
            StatusText.Text = $"Fabric для Minecraft {profile.GameVersion} не найден. Установи Fabric через официальный установщик.";
            return;
        }

        var launcherProfiles = Path.Combine(_minecraft, "launcher_profiles.json");
        if (!File.Exists(launcherProfiles))
        {
            StatusText.Text = "Не найден launcher_profiles.json. Один раз запусти официальный Minecraft Launcher и повтори.";
            return;
        }

        try
        {
            EnsureProfileDirectory(profile);
            var root = JsonNode.Parse(File.ReadAllText(launcherProfiles)) as JsonObject;
            if (root is null) throw new InvalidDataException("Некорректный JSON launcher_profiles.json.");
            if (root["profiles"] is not JsonObject profiles)
            {
                profiles = new JsonObject();
                root["profiles"] = profiles;
            }

            var versionId = Path.GetFileName(fabricFolder);
            var id = "void-" + ProfileKey(profile.Name).ToLowerInvariant();
            var backup = launcherProfiles + ".void-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Copy(launcherProfiles, backup, false);

            profiles[id] = new JsonObject
            {
                ["name"] = "VOID - " + profile.Name,
                ["type"] = "custom",
                ["created"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
                ["lastUsed"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
                ["lastVersionId"] = versionId,
                ["gameDir"] = ProfileRoot(profile),
                ["javaArgs"] = "-Xmx2G",
                ["icon"] = "Furnace"
            };

            var temp = launcherProfiles + ".void.tmp";
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, launcherProfiles, true);
            StatusText.Text = $"Установка «VOID - {profile.Name}» добавлена в официальный лаунчер. Backup: {Path.GetFileName(backup)}. Выбери её в списке установок.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось зарегистрировать установку: " + ex.Message;
        }
    }

    private void OpenDirectory_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Выбери профиль."; return; }
        EnsureProfileDirectory(profile);
        Process.Start(new ProcessStartInfo("explorer.exe", ProfileRoot(profile)) { UseShellExecute = true });
        StatusText.Text = "Открыта отдельная игровая папка профиля.";
    }

    private void Activate_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Выбери профиль."; return; }
        _active = profile.Name; MarkActive(); SaveProfiles();
        StatusText.Text = $"Выбран профиль: {profile.Name}. Его папка: {ProfileRoot(profile)}. Это пока не запускает игру с этим каталогом.";
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Выбери профиль."; return; }
        if (profile.Name.Equals(_active, StringComparison.OrdinalIgnoreCase)) { StatusText.Text = "Нельзя удалить активный профиль."; return; }
        if (MessageBox.Show($"Удалить профиль «{profile.Name}», его снимок и отдельную игровую папку? Резервные копии не затрагиваются.",
            "VOID Profiles", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _profiles.Remove(profile);
        var snapshot = Path.Combine(_folder, "Profiles", ProfileKey(profile.Name));
        if (Directory.Exists(snapshot)) Directory.Delete(snapshot, true);
        var game = ProfileRoot(profile);
        if (Directory.Exists(game)) Directory.Delete(game, true);
        SaveProfiles();
        StatusText.Text = "Профиль удалён. Резервные копии сохранены.";
    }

    private void MarkActive()
    {
        foreach (var profile in _profiles)
            profile.State = profile.Name.Equals(_active, StringComparison.OrdinalIgnoreCase) ? "Selected" : "Saved";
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