using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace MingXin.GitDesk.Workspace;

/// <summary>
/// 非法输入的失败路径：领域校验失败必须回 400 并带可读 code，而不是 500 内部错误。
/// </summary>
[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class WorkspaceResourceInvalidInputEndpointTests : GitDeskWebTestBase
{
    public WorkspaceResourceInvalidInputEndpointTests()
    {
        Client.BaseAddress = new Uri("https://localhost");
    }

    [Fact]
    public async Task Invalid_Metadata_Json_Should_Return_400()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        Guid? workspaceId = null;

        try
        {
            workspaceId = await CreateWorkspaceAsync(token);

            var response = await PostResourceAsync(
                workspaceId.Value,
                new
                {
                    type = 1,
                    name = $"非法元数据-{Guid.NewGuid():N}",
                    endpoint = "https://github.com/example/bad-json",
                    metadataJson = "{not-json",
                    tags = new[] { "validation" }
                },
                token);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var json = await ReadJsonAsync(response);
            var error = json.RootElement.GetProperty("error");
            error.GetProperty("code").GetString().ShouldBe("GitDesk.Workspace:InvalidInput");
            error.GetProperty("message").GetString().ShouldContain("合法 JSON");
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(workspaceId, token);
        }
    }

    [Fact]
    public async Task Too_Many_Tags_Should_Return_400()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        Guid? workspaceId = null;

        try
        {
            workspaceId = await CreateWorkspaceAsync(token);

            var response = await PostResourceAsync(
                workspaceId.Value,
                new
                {
                    type = 1,
                    name = $"标签超限-{Guid.NewGuid():N}",
                    endpoint = "https://github.com/example/tags",
                    metadataJson = "{}",
                    tags = Enumerable.Range(1, 25).Select(i => $"tag-{i}").ToArray()
                },
                token);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var json = await ReadJsonAsync(response);
            json.RootElement.GetProperty("error")
                .GetProperty("code").GetString()
                .ShouldBe("GitDesk.Workspace:InvalidInput");
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(workspaceId, token);
        }
    }

    [Fact]
    public async Task Unknown_Resource_Type_Should_Return_400()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        Guid? workspaceId = null;

        try
        {
            workspaceId = await CreateWorkspaceAsync(token);

            var response = await PostResourceAsync(
                workspaceId.Value,
                new
                {
                    type = 99,
                    name = $"非法类型-{Guid.NewGuid():N}",
                    endpoint = "https://github.com/example/type",
                    metadataJson = "{}",
                    tags = Array.Empty<string>()
                },
                token);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var json = await ReadJsonAsync(response);
            json.RootElement.GetProperty("error")
                .GetProperty("message").GetString()
                .ShouldContain("资源类型");
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(workspaceId, token);
        }
    }

    [Fact]
    public async Task Overlong_Metadata_Json_Should_Return_400()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        Guid? workspaceId = null;

        try
        {
            workspaceId = await CreateWorkspaceAsync(token);

            // 合法 JSON 但超过 4096 字符上限
            var payload = "{\"payload\":\"" + new string('x', 4100) + "\"}";
            var response = await PostResourceAsync(
                workspaceId.Value,
                new
                {
                    type = 1,
                    name = $"超长元数据-{Guid.NewGuid():N}",
                    endpoint = "https://github.com/example/big-meta",
                    metadataJson = payload,
                    tags = Array.Empty<string>()
                },
                token);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(workspaceId, token);
        }
    }

    private async Task<Guid> CreateWorkspaceAsync(string token)
    {
        using var request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/workspaces",
            token,
            new { name = $"非法输入工作区-{Guid.NewGuid():N}", description = "非法输入数据" });
        var response = await Client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var json = await ReadJsonAsync(response);
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<HttpResponseMessage> PostResourceAsync<T>(
        Guid workspaceId,
        T payload,
        string token)
    {
        using var request = CreateJsonRequest(
            HttpMethod.Post,
            $"/api/workspaces/{workspaceId}/resources",
            token,
            payload);
        return await Client.SendAsync(request);
    }

    private async Task DeleteWorkspaceQuietlyAsync(Guid? workspaceId, string token)
    {
        if (workspaceId is null)
        {
            return;
        }

        using var request = CreateJsonRequest(
            HttpMethod.Delete,
            $"/api/workspaces/{workspaceId}",
            token);
        await Client.SendAsync(request);
    }
}
