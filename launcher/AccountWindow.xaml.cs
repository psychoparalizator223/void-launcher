using System.Windows;

namespace VOID.Launcher;

public partial class AccountWindow : Window
{
    private readonly VoidAuthService _auth = VoidAuthService.Instance;

    public AccountWindow()
    {
        InitializeComponent();
        Loaded += AccountWindow_Loaded;
    }

    private async void AccountWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try { await _auth.InitializeAsync(); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        UpdateView();
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "Connecting securely…";
            await _auth.SignInAsync(EmailBox.Text.Trim(), PasswordBox.Password);
            PasswordBox.Clear();
            StatusText.Text = "Account verified. Membership was checked with the VOID backend.";
            UpdateView();
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_auth.IsSignedIn) await _auth.InitializeAsync();
            else await _auth.RefreshEntitlementAsync();
            StatusText.Text = "Membership status refreshed from the server.";
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        UpdateView();
    }

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        await _auth.SignOutAsync();
        StatusText.Text = "Signed out. Premium features are locked.";
        UpdateView();
    }

    private void UpdateView()
    {
        PlanText.Text = _auth.IsPremium ? "PREMIUM" : "FREE";
        PlanText.Foreground = _auth.IsPremium ? System.Windows.Media.Brushes.LightGreen : System.Windows.Media.Brushes.White;
        AccountText.Text = _auth.AccountLabel;
        EmailBox.IsEnabled = !_auth.IsSignedIn;
        PasswordBox.IsEnabled = !_auth.IsSignedIn;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}