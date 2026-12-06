using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Pixler.Auth;

public sealed record DeviceCodeInfo(
    string DeviceCode,
    string UserCode,
    string VerificationUri,
    string VerificationUriComplete,
    int ExpiresInSeconds,
    int IntervalSeconds,
    string Message);

public sealed record MicrosoftToken(
    string AccessToken,
    string? RefreshToken,
    int ExpiresInSeconds,
    string Scope);

public sealed record MinecraftProfileInfo(
    string Id,
    string Name,
    string? SkinUrl,
    string? CapeUrl);

public sealed class MicrosoftAuthException : Exception
{
    public MicrosoftAuthException(string message, string? errorCode = null, Exception? inner = null)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }

    public string? ErrorCode { get; }
}

public interface IMicrosoftAuthService
{
    Task<DeviceCodeInfo> BeginDeviceCodeAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns null while the user has not finished signing in.</summary>
    Task<MicrosoftToken?> PollTokenAsync(string deviceCode, CancellationToken cancellationToken = default);

    Task<MinecraftAccount> CompleteSignInAsync(MicrosoftToken token, CancellationToken cancellationToken = default);

    Task<MinecraftAccount> RefreshAsync(MinecraftAccount account, CancellationToken cancellationToken = default);

    Task<MinecraftProfileInfo?> GetProfileAsync(string minecraftAccessToken, CancellationToken cancellationToken = default);
}

public sealed class MicrosoftAuthService : IMicrosoftAuthService
{
    public const string ClientId = "9937b498-175c-4bd7-8997-c492dcfb7948";

    private const string DeviceCodeEndpoint = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";
    private const string TokenEndpoint = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
    private const string Scope = "XboxLive.signin offline_access";

    /// <summary>
    /// Xbox Live expects PascalCase property names (Properties, RelyingParty, TokenType, ...),
    /// so the web defaults (camelCase) used by PostAsJsonAsync must not be applied.
    /// </summary>
    private static readonly JsonSerializerOptions XboxJsonOptions = new() { PropertyNamingPolicy = null };

    private readonly HttpClient _http;
    private readonly ILogger<MicrosoftAuthService>? _logger;

    public MicrosoftAuthService(HttpClient http, ILogger<MicrosoftAuthService>? logger = null)
    {
        _http = http;
        _logger = logger;
    }

    public static bool IsConfigured() => !string.IsNullOrWhiteSpace(ClientId) && Guid.TryParse(ClientId.Trim(), out _);

    public async Task<DeviceCodeInfo> BeginDeviceCodeAsync(CancellationToken cancellationToken = default)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["scope"] = Scope,
        });

        using var response = await _http.PostAsync(DeviceCodeEndpoint, content, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new MicrosoftAuthException(ReadOAuthError(body) ?? "Microsoft sign-in could not be started.", null);
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        return new DeviceCodeInfo(
            root.GetProperty("device_code").GetString() ?? string.Empty,
            root.GetProperty("user_code").GetString() ?? string.Empty,
            root.GetProperty("verification_uri").GetString() ?? "https://microsoft.com/devicelogin",
            root.TryGetProperty("verification_uri_complete", out var complete) ? complete.GetString() ?? string.Empty : string.Empty,
            root.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 900,
            root.TryGetProperty("interval", out var interval) ? Math.Max(1, interval.GetInt32()) : 5,
            root.TryGetProperty("message", out var message) ? message.GetString() ?? string.Empty : string.Empty);
    }

    public async Task<MicrosoftToken?> PollTokenAsync(string deviceCode, CancellationToken cancellationToken = default)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            ["device_code"] = deviceCode,
        });

        using var response = await _http.PostAsync(TokenEndpoint, content, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            return new MicrosoftToken(
                root.GetProperty("access_token").GetString() ?? string.Empty,
                root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : null,
                root.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 3600,
                root.TryGetProperty("scope", out var scope) ? scope.GetString() ?? Scope : Scope);
        }

        var code = TryReadErrorCode(body);
        switch (code)
        {
            case "authorization_pending":
            case "slow_down":
                return null;
            case "expired_token":
                throw new MicrosoftAuthException("The Microsoft sign-in code expired. Start sign-in again.", code);
            case "authorization_declined":
            case "access_denied":
                throw new MicrosoftAuthException("Microsoft sign-in was cancelled.", code);
            case "invalid_grant":
                throw new MicrosoftAuthException("The Microsoft sign-in code is no longer valid. Start sign-in again.", code);
            default:
                throw new MicrosoftAuthException(ReadOAuthError(body) ?? "Microsoft sign-in failed.", code);
        }
    }

    public async Task<MinecraftAccount> RefreshAsync(MinecraftAccount account, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(account.RefreshToken))
        {
            throw new MicrosoftAuthException("This account needs to sign in again.", "missing_refresh_token");
        }

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = account.RefreshToken,
            ["scope"] = Scope,
        });

        using var response = await _http.PostAsync(TokenEndpoint, content, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var code = TryReadErrorCode(body);
            var message = code == "invalid_grant"
                ? "This Microsoft account needs to sign in again."
                : ReadOAuthError(body) ?? "Microsoft token refresh failed.";
            throw new MicrosoftAuthException(message, code);
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var token = new MicrosoftToken(
            root.GetProperty("access_token").GetString() ?? string.Empty,
            root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : account.RefreshToken,
            root.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 3600,
            root.TryGetProperty("scope", out var scope) ? scope.GetString() ?? Scope : Scope);

        var refreshed = await CompleteSignInAsync(token, cancellationToken).ConfigureAwait(false);
        refreshed.Id = account.Id;
        refreshed.AddedAt = account.AddedAt;
        refreshed.LastUsedAt = DateTimeOffset.UtcNow;
        return refreshed;
    }

    public async Task<MinecraftAccount> CompleteSignInAsync(MicrosoftToken token, CancellationToken cancellationToken = default)
    {
        var (xblToken, userHash, xuid) = await XboxAuthenticateAsync(token.AccessToken, cancellationToken).ConfigureAwait(false);
        var (xstsToken, _) = await XstsAuthorizeAsync(xblToken, cancellationToken).ConfigureAwait(false);
        var (minecraftToken, expiresIn) = await MinecraftLoginAsync(userHash, xstsToken, cancellationToken).ConfigureAwait(false);
        var profile = await GetProfileAsync(minecraftToken, cancellationToken).ConfigureAwait(false)
                      ?? throw new MicrosoftAuthException(
                          "This Microsoft account does not own Minecraft: Java Edition. Sign in with the account that owns the game.");

        return new MinecraftAccount
        {
            Id = Guid.NewGuid().ToString("N"),
            Type = "microsoft",
            Username = profile.Name,
            Uuid = profile.Id.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant(),
            AccessToken = minecraftToken,
            RefreshToken = token.RefreshToken,
            AccessTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60)),
            SkinUrl = profile.SkinUrl,
            CapeUrl = profile.CapeUrl,
            Xuid = xuid,
            AddedAt = DateTimeOffset.UtcNow,
            LastUsedAt = DateTimeOffset.UtcNow,
        };
    }

    public async Task<MinecraftProfileInfo?> GetProfileAsync(string minecraftAccessToken, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", minecraftAccessToken);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            throw new MicrosoftAuthException("The Minecraft session expired. Sign in again.", "minecraft_unauthorized");
        }

        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var root = document.RootElement;
        string? skin = null;
        string? cape = null;
        if (root.TryGetProperty("skins", out var skins) && skins.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in skins.EnumerateArray())
            {
                if (!entry.TryGetProperty("state", out var state) ||
                    !string.Equals(state.GetString(), "ACTIVE", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                skin = entry.TryGetProperty("url", out var url) ? url.GetString() : null;
                break;
            }
        }

        if (root.TryGetProperty("capes", out var capes) && capes.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in capes.EnumerateArray())
            {
                if (entry.TryGetProperty("state", out var state) &&
                    string.Equals(state.GetString(), "ACTIVE", StringComparison.OrdinalIgnoreCase))
                {
                    cape = entry.TryGetProperty("url", out var url) ? url.GetString() : null;
                    break;
                }
            }
        }

        return new MinecraftProfileInfo(
            root.GetProperty("id").GetString() ?? string.Empty,
            root.GetProperty("name").GetString() ?? "Player",
            skin,
            cape);
    }

    private async Task<(string Token, string UserHash, string? Xuid)> XboxAuthenticateAsync(string microsoftAccessToken, CancellationToken cancellationToken)
    {
        var payload = new
        {
            Properties = new
            {
                AuthMethod = "RPS",
                SiteName = "user.auth.xboxlive.com",
                RpsTicket = "d=" + microsoftAccessToken,
            },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT",
        };

        using var response = await PostXboxAsync("https://user.auth.xboxlive.com/user/authenticate", payload, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            LogXboxError("Xbox Live user authentication", response, body);
            throw new MicrosoftAuthException("Xbox Live rejected the Microsoft sign-in. Try signing in again.", inner: new InvalidOperationException(body));
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var token = root.GetProperty("Token").GetString() ?? throw new MicrosoftAuthException("Xbox Live returned no token.");
        var claims = root.GetProperty("DisplayClaims").GetProperty("xui")[0];
        var userHash = claims.GetProperty("uhs").GetString() ?? throw new MicrosoftAuthException("Xbox Live returned no user hash.");
        var xuid = claims.TryGetProperty("xid", out var xidElement) ? xidElement.GetString() : null;
        return (token, userHash, xuid);
    }

    private async Task<(string Token, string UserHash)> XstsAuthorizeAsync(string xblToken, CancellationToken cancellationToken)
    {
        var payload = new
        {
            Properties = new
            {
                SandboxId = "RETAIL",
                UserTokens = new[] { xblToken },
            },
            RelyingParty = "rp://api.minecraftservices.com/",
            TokenType = "JWT",
        };

        using var response = await PostXboxAsync("https://xsts.auth.xboxlive.com/xsts/authorize", payload, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            LogXboxError("Xbox Live XSTS authorization", response, body);
        }

        if ((int)response.StatusCode == 401)
        {
            throw new MicrosoftAuthException(DescribeXstsError(body));
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new MicrosoftAuthException("Xbox Live authorization failed. Try signing in again.", inner: new InvalidOperationException(body));
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var token = root.GetProperty("Token").GetString() ?? throw new MicrosoftAuthException("Xbox Live returned no token.");
        var userHash = root.GetProperty("DisplayClaims").GetProperty("xui")[0].GetProperty("uhs").GetString()
                       ?? throw new MicrosoftAuthException("Xbox Live returned no user hash.");
        return (token, userHash);
    }

    private async Task<(string AccessToken, int ExpiresIn)> MinecraftLoginAsync(string userHash, string xstsToken, CancellationToken cancellationToken)
    {
        var payload = new
        {
            identityToken = $"XBL3.0 x={userHash};{xstsToken}",
        };

        using var response = await _http.PostAsJsonAsync("https://api.minecraftservices.com/authentication/login_with_xbox", payload, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new MicrosoftAuthException("Minecraft login failed. This can happen when the account does not own the game.", inner: new InvalidOperationException(body));
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        return (
            root.GetProperty("access_token").GetString() ?? throw new MicrosoftAuthException("Minecraft returned no access token."),
            root.TryGetProperty("expires_in", out var expires) ? expires.GetInt32() : 86400);
    }

    private async Task<HttpResponseMessage> PostXboxAsync(string url, object payload, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload, payload.GetType(), options: XboxJsonOptions),
        };
        request.Headers.Add("x-xbl-contract-version", "1");
        return await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private void LogXboxError(string step, HttpResponseMessage response, string body)
    {
        _logger?.LogWarning(
            "{Step} failed with HTTP {StatusCode}. Response body: {Body}",
            step,
            (int)response.StatusCode,
            string.IsNullOrWhiteSpace(body) ? "(empty)" : body);
    }

    private static string DescribeXstsError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var xerr = root.TryGetProperty("XErr", out var xerrElement) ? xerrElement.GetInt64() : 0;
            return xerr switch
            {
                2148916233 => "This Microsoft account has no Xbox profile. Create one at xbox.com, then try again.",
                2148916235 => "Xbox Live is not available in this account's country or region.",
                2148916236 => "This account needs adult verification before it can play Minecraft.",
                2148916237 => "This account needs adult verification before it can play Minecraft.",
                2148916238 => "This is a child account. An adult must add it to a Microsoft family group before it can play.",
                _ => "Xbox Live authorization failed. Try signing in again.",
            };
        }
        catch (JsonException)
        {
            return "Xbox Live authorization failed. Try signing in again.";
        }
    }

    private static string? TryReadErrorCode(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadOAuthError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var description = root.TryGetProperty("error_description", out var d) ? d.GetString() : null;
            var error = root.TryGetProperty("error", out var e) ? e.GetString() : null;
            return description ?? error;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
