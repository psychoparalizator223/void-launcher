using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VOID.Launcher;

public sealed class VoidAuthService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VOID-LAUNCHER-SESSION-V1");
    private readonly string _dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VOID", "Launcher");
    private string SessionFile => Path.Combine(_dataFolder, "session.bin");
    private string ConfigFile => Path.Combine(_dataFolder, "backend.json");
    private string? _accessToken;
    private string? _userId;
    private string? _email;
    private string? _refreshToken;

    public static VoidAuthService Instance { get; } = new();
    public bool IsSignedIn => !string.IsNullOrWhiteSpace(_accessToken);
    public bool IsPremium { get; private set; }
    public string Plan { get; private set; } = "Free";
    public string AccountLabel => IsSignedIn ? (_email ?? "Signed in") : "Not signed in";

    private VoidAuthService() { }

    public async Task InitializeAsync()
    {
        if (!File.Exists(SessionFile)) return;
        var encrypted = await File.ReadAllBytesAsync(SessionFile);
        var refreshToken = Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser));
        _refreshToken = refreshToken;
        await RefreshSessionAsync(refreshToken);
        await RefreshEntitlementAsync();
    }

    public async Task SignInAsync(string email, string password)
    {
        var config = LoadConfig();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{config.Url}/auth/v1/token?grant_type=password");
        request.Headers.Add("apikey", config.AnonKey);
        request.Content = JsonContent.Create(new { email, password });
        using var response = await Http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(ReadApiError(body, "Sign-in failed."));
        var token = JsonSerializer.Deserialize<AuthToken>(body, JsonOptions) ?? throw new InvalidDataException("Invalid authentication response.");
        if (string.IsNullOrWhiteSpace(token.AccessToken) || string.IsNullOrWhiteSpace(token.RefreshToken) || token.User is null)
            throw new InvalidDataException("Authentication response is incomplete.");
        _accessToken = token.AccessToken;
        _userId = token.User.Id;
        _email = token.User.Email ?? email;
        _refreshToken = token.RefreshToken;
        await SaveRefreshTokenAsync(token.RefreshToken);
        await RefreshEntitlementAsync();
    }

    public async Task RefreshEntitlementAsync()
    {
        if (!IsSignedIn || string.IsNullOrWhiteSpace(_userId))
        {
            IsPremium = false;
            Plan = "Free";
            return;
        }

        var config = LoadConfig();
        var url = $"{config.Url}/rest/v1/subscriptions?select=plan,status,current_period_end&user_id=eq.{Uri.EscapeDataString(_userId)}";
        using var response = await SendSubscriptionRequestAsync(url, config.AnonKey, allowRefresh: true);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(ReadApiError(body, "Could not verify subscription."));
        var rows = JsonSerializer.Deserialize<List<SubscriptionRow>>(body, JsonOptions) ?? new();
        var row = rows.FirstOrDefault();
        var validStatus = row?.Status is "active" or "trialing";
        var periodValid = row?.CurrentPeriodEnd is null ||
            (DateTimeOffset.TryParse(row.CurrentPeriodEnd, out var end) && end > DateTimeOffset.UtcNow);
        IsPremium = row?.Plan == "premium" && validStatus && periodValid;
        Plan = IsPremium ? "Premium" : "Free";
    }

    private async Task<HttpResponseMessage> SendSubscriptionRequestAsync(string url, string anonKey, bool allowRefresh)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("apikey", anonKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        var response = await Http.SendAsync(request);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && allowRefresh &&
            !string.IsNullOrWhiteSpace(_refreshToken))
        {
            response.Dispose();
            await RefreshSessionAsync(_refreshToken);
            return await SendSubscriptionRequestAsync(url, anonKey, allowRefresh: false);
        }
        return response;
    }

    public async Task SignOutAsync()
    {
        try
        {
            if (IsSignedIn)
            {
                var config = LoadConfig();
                using var request = new HttpRequestMessage(HttpMethod.Post, $"{config.Url}/auth/v1/logout");
                request.Headers.Add("apikey", config.AnonKey);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
                using var response = await Http.SendAsync(request);
            }
        }
        catch { /* Local sign-out must still complete if the network is unavailable. */ }
        ClearLocalSession();
    }

    private async Task RefreshSessionAsync(string refreshToken)
    {
        var config = LoadConfig();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{config.Url}/auth/v1/token?grant_type=refresh_token");
        request.Headers.Add("apikey", config.AnonKey);
        request.Content = JsonContent.Create(new { refresh_token = refreshToken });
        using var response = await Http.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(ReadApiError(body, "Session expired."));
        var token = JsonSerializer.Deserialize<AuthToken>(body, JsonOptions) ?? throw new InvalidDataException("Invalid refresh response.");
        if (string.IsNullOrWhiteSpace(token.AccessToken) || string.IsNullOrWhiteSpace(token.RefreshToken) || token.User is null)
            throw new InvalidDataException("Refresh response is incomplete.");
        _accessToken = token.AccessToken;
        _userId = token.User.Id;
        _email = token.User.Email;
        _refreshToken = token.RefreshToken;
        await SaveRefreshTokenAsync(token.RefreshToken);
    }

    private async Task SaveRefreshTokenAsync(string refreshToken)
    {
        Directory.CreateDirectory(_dataFolder);
        var encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(refreshToken), Entropy, DataProtectionScope.CurrentUser);
        await File.WriteAllBytesAsync(SessionFile, encrypted);
    }

    private void ClearLocalSession()
    {
        _accessToken = null;
        _userId = null;
        _email = null;
        _refreshToken = null;
        IsPremium = false;
        Plan = "Free";
        try { if (File.Exists(SessionFile)) File.Delete(SessionFile); } catch { }
    }

    private BackendConfig LoadConfig()
    {
        if (!File.Exists(ConfigFile))
            throw new InvalidOperationException($"Backend не настроен. Создай файл {ConfigFile} по инструкции supabase/desktop-setup.md.");
        var config = JsonSerializer.Deserialize<BackendConfig>(File.ReadAllText(ConfigFile), JsonOptions);
        if (config is null || !Uri.TryCreate(config.Url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(config.AnonKey) ||
            config.AnonKey.Contains("service_role", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("backend.json должен содержать HTTPS Supabase URL и публичный anon key. Service role key запрещён.");
        return config with { Url = config.Url.TrimEnd('/') };
    }

    private static string ReadApiError(string body, string fallback)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            foreach (var key in new[] { "msg", "message", "error_description", "error" })
                if (doc.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String)
                    return value.GetString() ?? fallback;
        }
        catch { }
        return fallback;
    }

    private static JsonSerializerOptions JsonOptions => new(JsonSerializerDefaults.Web);
    private sealed record BackendConfig(string Url, string AnonKey);
    private sealed record AuthToken(string AccessToken, string RefreshToken, AuthUser? User);
    private sealed record AuthUser(string Id, string? Email);
    private sealed record SubscriptionRow(string Plan, string Status, string? CurrentPeriodEnd);
}
