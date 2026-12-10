using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace MingXin.GitDesk.Workspace;

[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class WorkspaceValidationEndpointTests : GitDeskWebTestBase
{
    public WorkspaceValidationEndpointTests()
    {
        Client.BaseAddress = new Uri("https://localhost");
    }

    [Fact]
    public async Task Create_Without_Name_Should_Return_400()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        using var request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/workspaces",
            token,
            new { description = "缺少名称" });

        var response = await Client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Create_With_Overlong_Fields_Should_Return_400()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");

        using var longNameRequest = CreateJsonRequest(
            HttpMethod.Post,
            "/api/workspaces",
            token,
            new { name = new string('a', 129), description = "名称超长" });
        var longNameResponse = await Client.SendAsync(longNameRequest);
        longNameResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var longDescriptionRequest = CreateJsonRequest(
            HttpMethod.Post,
            "/api/workspaces",
            token,
            new { name = $"超长说明-{Guid.NewGuid():N}", description = new string('b', 513) });
        var longDescriptionResponse = await Client.SendAsync(longDescriptionRequest);
        longDescriptionResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Duplicate_Name_Should_Return_409_And_Allow_Reuse_After_Delete()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        var name = $"重名验证-{Guid.NewGuid():N}";
        Guid? workspaceId = null;

        try
        {
            using var firstRequest = CreateJsonRequest(
                HttpMethod.Post,
                "/api/workspaces",
                token,
                new { name, description = "第一个" });
            var firstResponse = await Client.SendAsync(firstRequest);
            firstResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            using var firstJson = await ReadJsonAsync(firstResponse);
            workspaceId = firstJson.RootElement.GetProperty("id").GetGuid();

            using var duplicateRequest = CreateJsonRequest(
                HttpMethod.Post,
                "/api/workspaces",
                token,
                new { name, description = "重复" });
            var duplicateResponse = await Client.SendAsync(duplicateRequest);
            duplicateResponse.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            using var duplicateJson = await ReadJsonAsync(duplicateResponse);
            duplicateJson.RootElement.GetProperty("error")
                .GetProperty("code").GetString()
                .ShouldBe("GitDesk.Workspace:DuplicateName");

            using var deleteRequest = CreateJsonRequest(
                HttpMethod.Delete,
                $"/api/workspaces/{workspaceId}",
                token);
            var deleteResponse = await Client.SendAsync(deleteRequest);
            deleteResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            workspaceId = null;

            using var recreateRequest = CreateJsonRequest(
                HttpMethod.Post,
                "/api/workspaces",
                token,
                new { name, description = "删除后重建" });
            var recreateResponse = await Client.SendAsync(recreateRequest);
            recreateResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            using var recreateJson = await ReadJsonAsync(recreateResponse);
            workspaceId = recreateJson.RootElement.GetProperty("id").GetGuid();
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(workspaceId, token);
        }
    }

    [Fact]
    public async Task Update_To_Existing_Name_Should_Return_409()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        var suffix = Guid.NewGuid().ToString("N");
        var firstName = $"改名源-{suffix}";
        var secondName = $"改名目标-{suffix}";
        Guid? firstId = null;
        Guid? secondId = null;

        try
        {
            (firstId, _) = await CreateWorkspaceAsync(firstName, token);
            (secondId, _) = await CreateWorkspaceAsync(secondName, token);

            using var updateRequest = CreateJsonRequest(
                HttpMethod.Put,
                $"/api/workspaces/{firstId}",
                token,
                new { name = secondName, description = "改名冲突", isActive = true });
            var updateResponse = await Client.SendAsync(updateRequest);
            updateResponse.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }
        finally
        {
            await DeleteWorkspaceQuietlyAsync(firstId, token);
            await DeleteWorkspaceQuietlyAsync(secondId, token);
        }
    }

    private async Task<(Guid Id, string Name)> CreateWorkspaceAsync(string name, string token)
    {
        using var request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/workspaces",
            token,
            new { name, description = "验证数据" });
        var response = await Client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var json = await ReadJsonAsync(response);
        return (json.RootElement.GetProperty("id").GetGuid(), name);
    }

    private async Task DeleteWorkspaceQuietlyAsync(Guid? id, string token)
    {
        if (id is null)
        {
            return;
        }

        using var request = CreateJsonRequest(
            HttpMethod.Delete,
            $"/api/workspaces/{id}",
            token);
        await Client.SendAsync(request);
    }
}
