using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace VOID.Launcher;

public partial class FabricInstallerWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly GameProfile _profile;
    private readonly Action<GameProfile, string> _onInstalled;
    private readonly string _minecraft = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
    private bool _loading;

    public FabricInstallerWindow(GameProfile profile, Action<GameProfile, string> onInstalled)
    {
        InitializeComponent();
        _profile = profile;
        _onInstalled = onInstalled;
        ProfileLabel.Text = $"Target profile: {profile.Name} · isolated game directory";
        Loaded += async (_, _) => await LoadGameVersionsAsync();
    }

    private async Task LoadGameVersionsAsync()
    {
        _loading = true;
        InstallButton.IsEnabled = false;
        try
        {
            StatusText.Text = "Loading supported Minecraft releases…";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json"));
            var versions = doc.RootElement.GetProperty("versions").EnumerateArray()
                .Where(v => v.GetProperty("type").GetString() == "release")
                .Select(v => v.GetProperty("id").GetString()!)
                .Take(60).ToList();
            GameVersionBox.ItemsSource = versions;
            GameVersionBox.SelectedItem = versions.Contains(_profile.GameVersion) ? _profile.GameVersion : versions.FirstOrDefault();
            await LoadLoaderVersionsAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not load official Minecraft metadata: " + ex.Message;
        }
        finally
        {
            _loading = false;
            InstallButton.IsEnabled = LoaderVersionBox.Items.Count > 0;
        }
    }

    private async Task LoadLoaderVersionsAsync()
    {
        if (GameVersionBox.SelectedItem is not string gameVersion) return;
        LoaderVersionBox.ItemsSource = null;
        StatusText.Text = $"Loading Fabric versions for Minecraft {gameVersion}…";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(gameVersion)}"));
        var loaders = doc.RootElement.EnumerateArray()
            .Select(item => new
            {
                Version = item.GetProperty("loader").GetProperty("version").GetString()!,
                Stable = item.GetProperty("loader").TryGetProperty("stable", out var stable) && stable.GetBoolean()
            })
            .ToList();
        var preferred = loaders.Where(x => x.Stable).Select(x => x.Version).ToList();
        if (preferred.Count == 0) preferred = loaders.Select(x => x.Version).ToList();
        LoaderVersionBox.ItemsSource = preferred;
        LoaderVersionBox.SelectedIndex = 0;
        StatusText.Text = $"{preferred.Count} compatible Fabric loader versions found. Latest recommended version selected.";
    }

    private async void GameVersion_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded) return;
        try
        {
            InstallButton.IsEnabled = false;
            await LoadLoaderVersionsAsync();
        }
        catch (Exception ex) { StatusText.Text = "Fabric metadata error: " + ex.Message; }
        finally { InstallButton.IsEnabled = LoaderVersionBox.Items.Count > 0; }
    }

    private static string? FindJava(string minecraftRoot)
    {
        var pathJava = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator)
            .Select(p => Path.Combine(p.Trim('"'), "java.exe")).FirstOrDefault(File.Exists);
        if (pathJava is not null) return pathJava;

        var runtime = Path.Combine(minecraftRoot, "runtime");
        if (Directory.Exists(runtime))
        {
            try
            {
                var bundled = Directory.GetFiles(runtime, "java.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (bundled is not null) return bundled;
            }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (GameVersionBox.SelectedItem is not string gameVersion || LoaderVersionBox.SelectedItem is not string loaderVersion) return;
        var java = FindJava(_minecraft);
        if (java is null)
        {
            StatusText.Text = "Java runtime was not found. Install/open the official Minecraft Launcher once so it can provision its bundled Java runtime, or install Java 21 and add java.exe to PATH.";
            return;
        }

        if (Process.GetProcessesByName("MinecraftLauncher").Length > 0 &&
            MessageBox.Show("The official Minecraft Launcher appears to be running. Fabric recommends closing it before installation. Continue anyway?",
                "VOID · Fabric", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        InstallButton.IsEnabled = false;
        GameVersionBox.IsEnabled = false;
        LoaderVersionBox.IsEnabled = false;
        InstallProgress.IsIndeterminate = true;
        try
        {
            var installerVersions = JsonDocument.Parse(await Http.GetStringAsync("https://meta.fabricmc.net/v2/versions/installer"));
            var installerVersion = installerVersions.RootElement.EnumerateArray()
                .Select(v => new { Version = v.GetProperty("version").GetString()!, Stable = v.TryGetProperty("stable", out var stable) && stable.GetBoolean() })
                .FirstOrDefault(v => v.Stable)?.Version
                ?? installerVersions.RootElement[0].GetProperty("version").GetString()!;
            var toolFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VOID", "Launcher", "tools");
            Directory.CreateDirectory(toolFolder);
            var installerPath = Path.Combine(toolFolder, $"fabric-installer-{installerVersion}.jar");
            var installerUrl = $"https://maven.fabricmc.net/net/fabricmc/fabric-installer/{installerVersion}/fabric-installer-{installerVersion}.jar";

            StatusText.Text = $"Downloading official Fabric Installer {installerVersion}…";
            using (var response = await Http.GetAsync(installerUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync();
                await using var target = new FileStream(installerPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await source.CopyToAsync(target);
            }

            StatusText.Text = $"Installing Fabric {loaderVersion} for Minecraft {gameVersion}…";
            var start = new ProcessStartInfo(java)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = _minecraft
            };
            start.ArgumentList.Add("-jar");
            start.ArgumentList.Add(installerPath);
            start.ArgumentList.Add("client");
            start.ArgumentList.Add("-dir");
            start.ArgumentList.Add(_minecraft);
            start.ArgumentList.Add("-mcversion");
            start.ArgumentList.Add(gameVersion);
            start.ArgumentList.Add("-loader");
            start.ArgumentList.Add(loaderVersion);
            start.ArgumentList.Add("-noprofile");

            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Fabric installer process.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var output = (await stdout) + Environment.NewLine + (await stderr);
            if (process.ExitCode != 0) throw new InvalidOperationException($"Fabric installer exited with code {process.ExitCode}. {output}");

            var expectedVersion = Path.Combine(_minecraft, "versions", $"fabric-loader-{loaderVersion}-{gameVersion}");
            if (!Directory.Exists(expectedVersion))
                throw new InvalidOperationException("Installer completed but the expected Fabric version folder was not found. Check the installer output: " + output);

            _profile.GameVersion = gameVersion;
            _onInstalled(_profile, gameVersion);
            InstallProgress.IsIndeterminate = false;
            InstallProgress.Value = 100;
            StatusText.Text = $"Fabric installed successfully. Version: fabric-loader-{loaderVersion}-{gameVersion}. Next, use ADD TO MINECRAFT to register this profile with its isolated game directory.";
            MessageBox.Show("Fabric was installed successfully. Now click ADD TO MINECRAFT in Game Profiles to register this profile with the official launcher.",
                "VOID · Installation complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusText.Text = "Installation failed: " + ex.Message;
            InstallProgress.IsIndeterminate = false;
            MessageBox.Show(ex.Message, "VOID · Fabric installation error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            InstallButton.IsEnabled = true;
            GameVersionBox.IsEnabled = true;
            LoaderVersionBox.IsEnabled = true;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}