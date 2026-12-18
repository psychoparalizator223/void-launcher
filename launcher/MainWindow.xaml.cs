using System.Diagnostics;
using System.IO;
using System.Windows;

namespace VOID.Launcher;

public partial class MainWindow : Window
{
    private readonly string _minecraft = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
    private string ModsPath => Path.Combine(_minecraft, "mods");

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        RefreshStatus();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await VoidAuthService.Instance.InitializeAsync();
            StatusText.Text = VoidAuthService.Instance.IsPremium ? "VOID Premium verified · Server entitlement active." : "VOID Free · Sign in to verify your membership.";
        }
        catch (Exception ex) { StatusText.Text = "Account check unavailable: " + ex.Message; }
    }

    private void RefreshStatus()
    {
        var enabled = Directory.Exists(ModsPath) ? Directory.GetFiles(ModsPath, "*.jar").Length : 0;
        ModCountText.Text = enabled.ToString();
        var versions = Path.Combine(_minecraft, "versions");
        var fabric = Directory.Exists(versions) && Directory.GetDirectories(versions, "fabric-loader-1.21.1*").Length > 0;
        LoaderText.Text = fabric ? "Fabric" : "Not found";
        StatusText.Text = fabric ? "Fabric 1.21.1 profile detected · Local files only." : "Fabric 1.21.1 profile not detected · Install Fabric to continue.";
    }

    private void Account_Click(object sender, RoutedEventArgs e)
    {
        var account = new AccountWindow { Owner = this };
        account.ShowDialog();
        StatusText.Text = VoidAuthService.Instance.IsPremium
            ? "VOID Premium verified · Server entitlement active."
            : "VOID Free · Sign in to verify your membership.";
    }
\n    private void OpenModManager_Click(object sender, RoutedEventArgs e)
    {
        var manager = new ModManagerWindow { Owner = this };
        manager.ShowDialog();
        RefreshStatus();
    }

    private void Diagnostics_Click(object sender, RoutedEventArgs e)
    {
        var diagnostics = new DiagnosticsWindow { Owner = this };
        diagnostics.ShowDialog();
    }

    private void Profiles_Click(object sender, RoutedEventArgs e)
    {
        var profiles = new ProfilesWindow { Owner = this };
        profiles.ShowDialog();
    }

    private void OpenMods_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ModsPath);
        Process.Start(new ProcessStartInfo("explorer.exe", ModsPath) { UseShellExecute = true });
    }

    private void LaunchMinecraft_Click(object sender, RoutedEventArgs e)
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Minecraft Launcher", "MinecraftLauncher.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Minecraft Launcher", "MinecraftLauncher.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Minecraft Launcher", "MinecraftLauncher.exe")
        };
        var launcher = candidates.FirstOrDefault(File.Exists);
        if (launcher is not null)
        {
            Process.Start(new ProcessStartInfo(launcher) { UseShellExecute = true });
            StatusText.Text = "Official Minecraft Launcher opened.";
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\Microsoft.4297127D64EC6_8wekyb3d8bbwe!Minecraft") { UseShellExecute = true });
        StatusText.Text = "Requested the official Minecraft Launcher. If it did not open, start it from the Start menu.";
    }
}
