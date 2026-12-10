using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace MingXin.GitDesk.Workspace;

[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class WorkspaceResourceEndpointTests : GitDeskWebTestBase
{
    public WorkspaceResourceEndpointTests()
    {
        Client.BaseAddress = new Uri("https://localhost");
    }

    [Fact]
    public async Task Admin_Resource_Crud_Should_Work()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        var workspaceName = $"资源测试-{Guid.NewGuid():N}";
        Guid? workspaceId = null;
        Guid? resourceId = null;

        try
        {
            using var createWorkspace = CreateJsonRequest(
                HttpMethod.Post,
                "/api/workspaces",
                token,
                new { name = workspaceName, description = "资源端点测试工作区" });

            var workspaceResponse = await Client.SendAsync(createWorkspace);
            workspaceResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            using var workspaceJson = await ReadJsonAsync(workspaceResponse);
            workspaceId = workspaceJson.RootElement.GetProperty("id").GetGuid();

            using var createResource = CreateJsonRequest(
                HttpMethod.Post,
                $"/api/workspaces/{workspaceId}/resources",
                token,
                new
                {
                    type = 1,
                    name = "资源测试仓库",
                    endpoint = "https://github.com/example/gitdesk-resource",
                    metadataJson = "{\"provider\":\"github\",\"defaultBranch\":\"main\"}",
                    tags = new[] { "git", "core" }
                });

            var resourceResponse = await Client.SendAsync(createResource);
            resourceResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            using var resourceJson = await ReadJsonAsync(resourceResponse);
            resourceId = resourceJson.RootElement.GetProperty("id").GetGuid();

            using var listRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources?type=1",
                token);
            var listResponse = await Client.SendAsync(listRequest);
            listResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var listJson = await ReadJsonAsync(listResponse);
            listJson.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(1);

            using var detailRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources/{resourceId}",
                token);
            var detailResponse = await Client.SendAsync(detailRequest);
            detailResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var detailJson = await ReadJsonAsync(detailResponse);
            detailJson.RootElement.GetProperty("name").GetString().ShouldBe("资源测试仓库");

            using var updateRequest = CreateJsonRequest(
                HttpMethod.Put,
                $"/api/workspaces/{workspaceId}/resources/{resourceId}",
                token,
                new
                {
                    type = 1,
                    name = "资源测试仓库-已更新",
                    endpoint = "https://github.com/example/gitdesk-resource",
                    metadataJson = "{\"provider\":\"github\",\"defaultBranch\":\"main\"}",
                    tags = new[] { "git", "updated" },
                    isEnabled = true
                });
            var updateResponse = await Client.SendAsync(updateRequest);
            updateResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var updateJson = await ReadJsonAsync(updateResponse);
            updateJson.RootElement.GetProperty("name").GetString().ShouldBe("资源测试仓库-已更新");
            updateJson.RootElement.GetProperty("tags").GetArrayLength().ShouldBe(2);

            using var tagListRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources?tag=updated",
                token);
            var tagListResponse = await Client.SendAsync(tagListRequest);
            tagListResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var tagListJson = await ReadJsonAsync(tagListResponse);
            tagListJson.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(1);

            using var staleTagRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources?tag=core",
                token);
            var staleTagResponse = await Client.SendAsync(staleTagRequest);
            staleTagResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var staleTagJson = await ReadJsonAsync(staleTagResponse);
            staleTagJson.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(0);

            using var deleteResource = CreateJsonRequest(
                HttpMethod.Delete,
                $"/api/workspaces/{workspaceId}/resources/{resourceId}",
                token);
            var deleteResourceResponse = await Client.SendAsync(deleteResource);
            deleteResourceResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);
            resourceId = null;

            using var tagAfterDeleteRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources?tag=updated",
                token);
            var tagAfterDeleteResponse = await Client.SendAsync(tagAfterDeleteRequest);
            tagAfterDeleteResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var tagAfterDeleteJson = await ReadJsonAsync(tagAfterDeleteResponse);
            tagAfterDeleteJson.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(0);
        }
        finally
        {
            if (workspaceId != null)
            {
                using var deleteWorkspace = CreateJsonRequest(
                    HttpMethod.Delete,
                    $"/api/workspaces/{workspaceId}",
                    token);
                await Client.SendAsync(deleteWorkspace);
            }
        }
    }

    [Fact]
    public async Task Resource_Paging_Should_Respect_SkipCount_And_Sorting()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        var workspaceName = $"资源分页-{Guid.NewGuid():N}";
        Guid? workspaceId = null;

        try
        {
            using var createWorkspace = CreateJsonRequest(
                HttpMethod.Post,
                "/api/workspaces",
                token,
                new { name = workspaceName, description = "资源分页测试工作区" });

            var workspaceResponse = await Client.SendAsync(createWorkspace);
            workspaceResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            using var workspaceJson = await ReadJsonAsync(workspaceResponse);
            workspaceId = workspaceJson.RootElement.GetProperty("id").GetGuid();

            for (var index = 1; index <= 4; index++)
            {
                using var createResource = CreateJsonRequest(
                    HttpMethod.Post,
                    $"/api/workspaces/{workspaceId}/resources",
                    token,
                    new
                    {
                        type = 1,
                        name = $"分页资源-{index:00}",
                        endpoint = $"https://github.com/example/paging-{index}"
                    });

                var resourceResponse = await Client.SendAsync(createResource);
                resourceResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            }

            using var page1Request = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources?sorting=name&maxResultCount=2&skipCount=0",
                token);
            var page1Response = await Client.SendAsync(page1Request);
            page1Response.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var page1Json = await ReadJsonAsync(page1Response);
            page1Json.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(4);
            page1Json.RootElement.GetProperty("items").GetArrayLength().ShouldBe(2);
            page1Json.RootElement.GetProperty("items")[0].GetProperty("name").GetString()
                .ShouldBe("分页资源-01");

            using var page2Request = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources?sorting=name&maxResultCount=2&skipCount=2",
                token);
            var page2Response = await Client.SendAsync(page2Request);
            page2Response.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var page2Json = await ReadJsonAsync(page2Response);
            page2Json.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(4);
            page2Json.RootElement.GetProperty("items")[0].GetProperty("name").GetString()
                .ShouldBe("分页资源-03");

            using var descRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources?sorting=-name&maxResultCount=2",
                token);
            var descResponse = await Client.SendAsync(descRequest);
            descResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var descJson = await ReadJsonAsync(descResponse);
            descJson.RootElement.GetProperty("items")[0].GetProperty("name").GetString()
                .ShouldBe("分页资源-04");

            // 关键字过滤：同时匹配名称与地址，大小写不敏感。
            using var keywordRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources?keyword=PAGING-4&maxResultCount=10",
                token);
            var keywordResponse = await Client.SendAsync(keywordRequest);
            keywordResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var keywordJson = await ReadJsonAsync(keywordResponse);
            keywordJson.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(1);
            keywordJson.RootElement.GetProperty("items")[0].GetProperty("name").GetString()
                .ShouldBe("分页资源-04");

            using var missingKeywordRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces/{workspaceId}/resources?keyword=no-such&maxResultCount=10",
                token);
            var missingKeywordResponse = await Client.SendAsync(missingKeywordRequest);
            missingKeywordResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var missingKeywordJson = await ReadJsonAsync(missingKeywordResponse);
            missingKeywordJson.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(0);
        }
        finally
        {
            if (workspaceId != null)
            {
                using var deleteWorkspace = CreateJsonRequest(
                    HttpMethod.Delete,
                    $"/api/workspaces/{workspaceId}",
                    token);
                await Client.SendAsync(deleteWorkspace);
            }
        }
    }

    [Fact]
    public async Task Anonymous_Resource_List_Should_Return_401()
    {
        using var request = CreateJsonRequest(
            HttpMethod.Get,
            $"/api/workspaces/{Guid.NewGuid()}/resources");

        var response = await Client.SendAsync(request);
        response.StatusCode.ShouldBe(
            HttpStatusCode.Unauthorized,
            $"Location={response.Headers.Location}; Server={response.Headers.Server}");
    }

    [Fact]
    public async Task User_Without_Permission_Should_Return_403()
    {
        var userName = $"viewer{Guid.NewGuid():N}";
        await RegisterUserAsync(userName, "Viewer123!", $"{userName}@gitdesk.local");
        var token = await GetTokenAsync(userName, "Viewer123!");

        using var request = CreateJsonRequest(
            HttpMethod.Get,
            $"/api/workspaces/{Guid.NewGuid()}/resources",
            token);

        var response = await Client.SendAsync(request);
        response.StatusCode.ShouldBe(
            HttpStatusCode.Forbidden,
            $"Location={response.Headers.Location}; Server={response.Headers.Server}");
    }
}
