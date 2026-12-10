using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MingXin.GitDesk.Desktop.Models;

namespace MingXin.GitDesk.Desktop.Services;

public sealed class DesktopOptions
{
    public string BaseUrl { get; init; } = "https://localhost:44359";
    public string? AccessToken { get; init; }
    public string? UserName { get; init; }
    public string? Password { get; init; }
    public string? TenantId { get; init; }
    public bool AllowInsecureLocalhost { get; init; } = true;

    public static DesktopOptions FromEnvironment()
    {
        return new DesktopOptions
        {
            BaseUrl = Environment.GetEnvironmentVariable("GITDESK_SERVER") ?? "https://localhost:44359",
            AccessToken = Environment.GetEnvironmentVariable("GITDESK_TOKEN"),
            UserName = Environment.GetEnvironmentVariable("GITDESK_USERNAME"),
            Password = Environment.GetEnvironmentVariable("GITDESK_PASSWORD"),
            TenantId = Environment.GetEnvironmentVariable("GITDESK_TENANT"),
            AllowInsecureLocalhost = true
        };
    }
}

public sealed class ApiException : Exception
{
    public HttpStatusCode StatusCode { get; }
    public string? Detail { get; }
    public string? Code { get; }

    public ApiException(
        HttpStatusCode statusCode,
        string message,
        string? detail = null,
        string? code = null)
        : base(message)
    {
        StatusCode = statusCode;
        Detail = detail;
        Code = code;
    }

    public bool IsUnauthorized => StatusCode == HttpStatusCode.Unauthorized;
    public bool IsForbidden => StatusCode == HttpStatusCode.Forbidden;
}

public sealed class GitDeskApiClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly Uri _baseUri;
    private string? _accessToken;
    private string? _tenantId;

    public GitDeskApiClient(DesktopOptions options)
    {
        _baseUri = new Uri(options.BaseUrl.TrimEnd('/') + "/");
        var handler = new HttpClientHandler();

        if (options.AllowInsecureLocalhost)
        {
            handler.ServerCertificateCustomValidationCallback =
                (request, _, _, errors) =>
                {
                    var host = request.RequestUri?.Host;
                    var isLoopback = host is "localhost" or "127.0.0.1" or "::1";
                    return isLoopback || errors == SslPolicyErrors.None;
                };
        }

        _httpClient = new HttpClient(handler)
        {
            BaseAddress = _baseUri,
            Timeout = TimeSpan.FromSeconds(20)
        };

        _accessToken = options.AccessToken;
        _tenantId = NormalizeOptional(options.TenantId);
    }

    public Uri BaseUri => _baseUri;
    public bool HasToken => !string.IsNullOrWhiteSpace(_accessToken);
    public string? TenantId => _tenantId;

    public void SetToken(string? token)
    {
        _accessToken = token;
    }

    public void SetTenant(string? tenantId)
    {
        _tenantId = NormalizeOptional(tenantId);
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// 统一注入鉴权与租户头。租户头必须与后端解析链保持一致（__tenant），
    /// 否则请求会静默落到 host 上下文。
    /// </summary>
    private void ApplyHeaders(HttpRequestMessage request)
    {
        var token = _accessToken;
        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }

        if (!string.IsNullOrWhiteSpace(_tenantId))
        {
            request.Headers.TryAddWithoutValidation("__tenant", _tenantId);
        }
    }

    public async Task LoginAsync(
        string userName,
        string password,
        string? tenantId,
        CancellationToken cancellationToken)
    {
        SetTenant(tenantId);

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "GitDesk_App",
            ["username"] = userName,
            ["password"] = password,
            ["scope"] = "GitDesk offline_access"
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "connect/token")
        {
            Content = new FormUrlEncodedContent(form)
        };
        ApplyHeaders(request);

        using var response = await _httpClient.SendAsync(request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new ApiException(
                response.StatusCode,
                $"登录失败（HTTP {(int)response.StatusCode}）。检查账号、密码与服务地址。",
                ExtractMessage(body));
        }

        var payload = await response.Content.ReadFromJsonAsync<TokenResponse>(
            JsonOptions,
            cancellationToken);

        if (string.IsNullOrWhiteSpace(payload?.AccessToken))
        {
            throw new ApiException(HttpStatusCode.Unauthorized, "登录失败：服务未返回访问令牌。");
        }

        _accessToken = payload.AccessToken;
    }

    public Task<PagedResult<WorkspaceDto>> GetWorkspacesAsync(
        string? keyword,
        string? sorting,
        int skip,
        int maxResultCount,
        CancellationToken cancellationToken)
    {
        var sort = string.IsNullOrWhiteSpace(sorting) ? "name" : sorting.Trim();
        var path = $"api/workspaces?SkipCount={skip}&MaxResultCount={maxResultCount}&Sorting={Uri.EscapeDataString(sort)}";
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            path += $"&Keyword={Uri.EscapeDataString(keyword.Trim())}";
        }

        return GetAsync<PagedResult<WorkspaceDto>>(path, cancellationToken);
    }

    public Task<WorkspaceDto> GetWorkspaceAsync(Guid id, CancellationToken cancellationToken)
        => GetAsync<WorkspaceDto>($"api/workspaces/{id}", cancellationToken);

    public Task<PagedResult<WorkspaceResourceDto>> GetResourcesAsync(
        Guid workspaceId,
        string? keyword,
        string? tag,
        string? sorting,
        int skip,
        int maxResultCount,
        CancellationToken cancellationToken)
    {
        var sort = string.IsNullOrWhiteSpace(sorting) ? "name" : sorting.Trim();
        var path = $"api/workspaces/{workspaceId}/resources?SkipCount={skip}&MaxResultCount={maxResultCount}&Sorting={Uri.EscapeDataString(sort)}";
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            path += $"&Keyword={Uri.EscapeDataString(keyword.Trim())}";
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            path += $"&Tag={Uri.EscapeDataString(tag.Trim())}";
        }

        return GetAsync<PagedResult<WorkspaceResourceDto>>(path, cancellationToken);
    }

    public Task<WorkspaceDto> CreateWorkspaceAsync(
        CreateWorkspaceDto input,
        CancellationToken cancellationToken)
        => SendJsonAsync<WorkspaceDto>(HttpMethod.Post, "api/workspaces", input, cancellationToken);

    public Task<WorkspaceDto> UpdateWorkspaceAsync(
        Guid id,
        UpdateWorkspaceDto input,
        CancellationToken cancellationToken)
        => SendJsonAsync<WorkspaceDto>(HttpMethod.Put, $"api/workspaces/{id}", input, cancellationToken);

    public Task DeleteWorkspaceAsync(Guid id, CancellationToken cancellationToken)
        => SendNoContentAsync(HttpMethod.Delete, $"api/workspaces/{id}", cancellationToken);

    public Task<WorkspaceResourceDto> CreateResourceAsync(
        Guid workspaceId,
        CreateWorkspaceResourceDto input,
        CancellationToken cancellationToken)
        => SendJsonAsync<WorkspaceResourceDto>(
            HttpMethod.Post,
            $"api/workspaces/{workspaceId}/resources",
            input,
            cancellationToken);

    public Task<WorkspaceResourceDto> UpdateResourceAsync(
        Guid workspaceId,
        Guid resourceId,
        UpdateWorkspaceResourceDto input,
        CancellationToken cancellationToken)
        => SendJsonAsync<WorkspaceResourceDto>(
            HttpMethod.Put,
            $"api/workspaces/{workspaceId}/resources/{resourceId}",
            input,
            cancellationToken);

    public Task DeleteResourceAsync(Guid workspaceId, Guid resourceId, CancellationToken cancellationToken)
        => SendNoContentAsync(
            HttpMethod.Delete,
            $"api/workspaces/{workspaceId}/resources/{resourceId}",
            cancellationToken);

    private async Task<T> SendJsonAsync<T>(
        HttpMethod method,
        string path,
        object input,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(input, JsonOptions),
                Encoding.UTF8,
                "application/json")
        };

        ApplyHeaders(request);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        var value = JsonSerializer.Deserialize<T>(json, JsonOptions);
        if (value is null)
        {
            throw new ApiException(response.StatusCode, "服务返回了空响应。");
        }

        return value;
    }

    private async Task SendNoContentAsync(
        HttpMethod method,
        string path,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        ApplyHeaders(request);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    private async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            _accessToken = null;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new ApiException(
            response.StatusCode,
            BuildStatusMessage(response.StatusCode),
            ExtractMessage(body),
            ExtractCode(body));
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        ApplyHeaders(request);

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                _accessToken = null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new ApiException(
                response.StatusCode,
                BuildStatusMessage(response.StatusCode),
                ExtractMessage(body),
                ExtractCode(body));
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        var value = JsonSerializer.Deserialize<T>(json, JsonOptions);
        if (value is null)
        {
            throw new ApiException(response.StatusCode, "服务返回了空响应。");
        }

        return value;
    }

    private static string BuildStatusMessage(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.Unauthorized => "登录已过期，请重新登录。",
            HttpStatusCode.Forbidden => "当前账号没有访问团队工作区的权限。",
            HttpStatusCode.NotFound => "工作区不存在或已被删除。",
            HttpStatusCode.Conflict => "数据刚刚被其他成员修改，请刷新后重试。",
            HttpStatusCode.ServiceUnavailable => "团队服务暂时不可用，本地 Git 不受影响。",
            _ when (int)statusCode >= 500 => "团队服务返回异常，请稍后重试。",
            _ => $"请求失败（HTTP {(int)statusCode}）。"
        };
    }

    private static string? ExtractMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error))
            {
                if (error.TryGetProperty("message", out var message))
                {
                    return message.GetString();
                }

                if (error.TryGetProperty("message", out var messageCamel) &&
                    messageCamel.ValueKind == JsonValueKind.String)
                {
                    return messageCamel.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // Non-JSON error bodies are kept as raw detail below.
        }

        return body.Length > 300 ? body[..300] : body;
    }

    private static string? ExtractCode(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("code", out var code) &&
                code.ValueKind == JsonValueKind.String)
            {
                return code.GetString();
            }
        }
        catch (JsonException)
        {
            // Non-JSON bodies have no business code.
        }

        return null;
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }
    }
}
