using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Volo.Abp.AspNetCore.TestBase;

namespace MingXin.GitDesk;

public abstract class GitDeskWebTestBase : AbpWebApplicationFactoryIntegratedTest<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        // ABP 测试基座在 ConfigureWebHost 中强制 Production，生产环境 UseErrorPage 会把 401/403 重定向到 /Error。
        // 这里在其后覆盖为 Development，测试才能拿到真实状态码。
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((context, _) =>
        {
            context.HostingEnvironment.EnvironmentName = "Development";
        });
    }

    protected static HttpRequestMessage CreateJsonRequest(
        HttpMethod method,
        string url,
        string? token = null,
        object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Accept", "application/json");
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        request.Content = new StringContent(
            body == null ? string.Empty : JsonSerializer.Serialize(body),
            Encoding.UTF8,
            "application/json");

        if (!string.IsNullOrWhiteSpace(token))
        {
            request.Headers.Add("Authorization", $"Bearer {token}");
        }

        return request;
    }

    protected async Task<string> GetTokenAsync(string userName, string password)
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "GitDesk_App",
            ["username"] = userName,
            ["password"] = password,
            ["scope"] = "GitDesk offline_access"
        });

        var response = await Client.PostAsync("/connect/token", form);
        var content = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(HttpStatusCode.OK, content);

        using var document = JsonDocument.Parse(content);
        return document.RootElement.GetProperty("access_token").GetString()!;
    }

    protected async Task RegisterUserAsync(string userName, string password, string emailAddress)
    {
        var payload = new
        {
            username = userName,
            password,
            emailAddress,
            appName = "GitDesk"
        };

        var response = await Client.PostAsync(
            "/api/account/register",
            new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));

        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
    }

    protected static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(content);
    }

    protected virtual async Task<T> GetResponseAsObjectAsync<T>(string url, HttpStatusCode expectedStatusCode = HttpStatusCode.OK)
    {
        var strResponse = await GetResponseAsStringAsync(url, expectedStatusCode);
        return JsonSerializer.Deserialize<T>(strResponse, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    protected virtual async Task<string> GetResponseAsStringAsync(string url, HttpStatusCode expectedStatusCode = HttpStatusCode.OK)
    {
        var response = await GetResponseAsync(url, expectedStatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    protected virtual async Task<HttpResponseMessage> GetResponseAsync(string url, HttpStatusCode expectedStatusCode = HttpStatusCode.OK)
    {
        var response = await Client.GetAsync(url);
        response.StatusCode.ShouldBe(expectedStatusCode);
        return response;
    }
}
