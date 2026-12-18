using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace VOID.Launcher;

public sealed class GameProfile
{
    public string Name { get; set; } = "";
    public string GameVersion { get; set; } = "1.21.1";
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public string State { get; set; } = "Saved";
}

public partial class ProfilesWindow : Window
{
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VOID", "Launcher");
    private string DataFile => Path.Combine(_folder, "profiles.json");
    private readonly ObservableCollection<GameProfile> _profiles = new();
    private string _active = "Default";

    public ProfilesWindow()
    {
        InitializeComponent();
        ProfilesGrid.ItemsSource = _profiles;
        LoadProfiles();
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
                    foreach (var profile in data.Profiles) _profiles.Add(profile);
                }
            }
        }
        catch (JsonException)
        {
            StatusText.Text = "Файл профилей повреждён. Создай новый профиль — исходный файл сохранён.";
        }
        if (_profiles.Count == 0 && !File.Exists(DataFile))
        {
            _profiles.Add(new GameProfile { Name = "Default", State = "Active" });
            SaveProfiles();
        }
        MarkActive();
        CountText.Text = $"{_profiles.Count} PROFILES";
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
        StatusText.Text = $"Профиль «{name}» сохранён.";
    }

    private void Activate_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Выбери профиль."; return; }
        _active = profile.Name;
        MarkActive();
        SaveProfiles();
        StatusText.Text = $"Активный профиль: {profile.Name}. (Сохранённый профиль; переключение папок модов пока не выполняется.)";
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ProfilesGrid.SelectedItem is not GameProfile profile) { StatusText.Text = "Выбери профиль."; return; }
        if (profile.Name.Equals(_active, StringComparison.OrdinalIgnoreCase)) { StatusText.Text = "Нельзя удалить активный профиль."; return; }
        if (MessageBox.Show($"Удалить сохранённый профиль «{profile.Name}»?", "VOID Profiles", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _profiles.Remove(profile);
        SaveProfiles();
        StatusText.Text = "Профиль удалён.";
    }

    private void MarkActive()
    {
        foreach (var profile in _profiles) profile.State = profile.Name.Equals(_active, StringComparison.OrdinalIgnoreCase) ? "Active" : "Saved";
        ProfilesGrid.Items.Refresh();
        CountText.Text = $"{_profiles.Count} PROFILES";
    }

    private void SaveProfiles()
    {
        Directory.CreateDirectory(_folder);
        var temp = DataFile + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new ProfileStore { ActiveProfile = _active, Profiles = _profiles.ToList() }, new JsonSerializerOptions { WriteIndented = true }));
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