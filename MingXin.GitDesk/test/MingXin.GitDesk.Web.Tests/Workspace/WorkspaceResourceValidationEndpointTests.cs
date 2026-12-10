using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace MingXin.GitDesk.Workspace;

[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class WorkspaceResourceValidationEndpointTests : GitDeskWebTestBase
{
    public WorkspaceResourceValidationEndpointTests()
    {
        Client.BaseAddress = new Uri("https://localhost");
    }

    [Fact]
    public async Task Duplicate_Resource_Name_In_Same_Workspace_Should_Return_409()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        Guid? workspaceId = null;
        var resourceName = $"重名资源-{Guid.NewGuid():N}";

        try
        {
            workspaceId = await CreateWorkspaceAsync($"资源重名工作区-{Guid.NewGuid():N}", token);

            var created = await CreateResourceAsync(workspaceId.Value, resourceName, token);
            created.StatusCode.ShouldBe(HttpStatusCode.Created);

            var duplicate = await CreateResourceAsync(workspaceId.Value, resourceName, token);
            duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            using var duplicateJson = await ReadJsonAsync(duplicate);
            duplicateJson.RootElement.GetProperty("error")
                .GetProperty("code").GetString()
                .ShouldBe("GitDesk.Workspace:DuplicateResourceName");
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(workspaceId, token);
        }
    }

    [Fact]
    public async Task Same_Resource_Name_In_Different_Workspaces_Should_Be_Allowed()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        Guid? firstWorkspaceId = null;
        Guid? secondWorkspaceId = null;
        var resourceName = $"跨区同名资源-{Guid.NewGuid():N}";

        try
        {
            firstWorkspaceId = await CreateWorkspaceAsync($"跨区同名-A-{Guid.NewGuid():N}", token);
            secondWorkspaceId = await CreateWorkspaceAsync($"跨区同名-B-{Guid.NewGuid():N}", token);

            (await CreateResourceAsync(firstWorkspaceId.Value, resourceName, token))
                .StatusCode.ShouldBe(HttpStatusCode.Created);
            (await CreateResourceAsync(secondWorkspaceId.Value, resourceName, token))
                .StatusCode.ShouldBe(HttpStatusCode.Created);
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(firstWorkspaceId, token);
            await DeleteWorkspaceQuietlyAsync(secondWorkspaceId, token);
        }
    }

    [Fact]
    public async Task Rename_To_Existing_Resource_Name_Should_Return_409()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        Guid? workspaceId = null;

        try
        {
            workspaceId = await CreateWorkspaceAsync($"资源改名工作区-{Guid.NewGuid():N}", token);
            var firstName = $"改名源资源-{Guid.NewGuid():N}";
            var secondName = $"改名目标资源-{Guid.NewGuid():N}";
            var firstId = await CreateResourceAndGetIdAsync(workspaceId.Value, firstName, token);
            var secondId = await CreateResourceAndGetIdAsync(workspaceId.Value, secondName, token);
            using var updateRequest = CreateJsonRequest(
                HttpMethod.Put,
                $"/api/workspaces/{workspaceId}/resources/{firstId}",
                token,
                new
                {
                    type = 1,
                    name = secondName,
                    endpoint = "https://github.com/example/rename",
                    metadataJson = "{\"provider\":\"github\"}",
                    tags = new[] { "rename" },
                    isEnabled = true
                });
            var updateResponse = await Client.SendAsync(updateRequest);
            updateResponse.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            secondId.ShouldNotBe(Guid.Empty);
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(workspaceId, token);
        }
    }

    [Fact]
    public async Task Overlong_Resource_Fields_Should_Return_400()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        Guid? workspaceId = null;

        try
        {
            workspaceId = await CreateWorkspaceAsync($"资源校验工作区-{Guid.NewGuid():N}", token);

            var longName = await CreateResourceAsync(
                workspaceId.Value,
                new string('a', 129),
                token);
            longName.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

            var longEndpoint = await CreateResourceAsync(
                workspaceId.Value,
                $"超长端点-{Guid.NewGuid():N}",
                token,
                new string('b', 513));
            longEndpoint.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(workspaceId, token);
        }
    }

    private async Task<Guid> CreateWorkspaceAsync(string name, string token)
    {
        using var request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/workspaces",
            token,
            new { name, description = "资源校验数据" });
        var response = await Client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var json = await ReadJsonAsync(response);
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private async Task<HttpResponseMessage> CreateResourceAsync(
        Guid workspaceId,
        string name,
        string token,
        string endpoint = "https://github.com/example/validation")
    {
        using var request = CreateJsonRequest(
            HttpMethod.Post,
            $"/api/workspaces/{workspaceId}/resources",
            token,
            new
            {
                type = 1,
                name,
                endpoint,
                metadataJson = "{\"provider\":\"github\"}",
                tags = new[] { "validation" }
            });
        return await Client.SendAsync(request);
    }

    private async Task<Guid> CreateResourceAndGetIdAsync(
        Guid workspaceId,
        string name,
        string token)
    {
        using var response = await CreateResourceAsync(workspaceId, name, token);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var json = await ReadJsonAsync(response);
        return json.RootElement.GetProperty("id").GetGuid();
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
