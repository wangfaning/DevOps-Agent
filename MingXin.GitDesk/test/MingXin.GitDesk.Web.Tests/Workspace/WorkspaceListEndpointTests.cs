using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace MingXin.GitDesk.Workspace;

[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class WorkspaceListEndpointTests : GitDeskWebTestBase
{
    public WorkspaceListEndpointTests()
    {
        Client.BaseAddress = new Uri("https://localhost");
    }

    [Fact]
    public async Task Workspace_List_Should_Filter_By_Keyword()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var byName = $"WS-NAME-{suffix}";
        var byDescription = $"WS-DESC-{suffix}";
        var created = new List<Guid>();

        try
        {
            using var createByName = CreateJsonRequest(
                HttpMethod.Post,
                "/api/workspaces",
                token,
                new { name = byName, description = "名称命中工作区" });
            var byNameResponse = await Client.SendAsync(createByName);
            byNameResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            using var byNameJson = await ReadJsonAsync(byNameResponse);
            created.Add(byNameJson.RootElement.GetProperty("id").GetGuid());

            using var createByDescription = CreateJsonRequest(
                HttpMethod.Post,
                "/api/workspaces",
                token,
                new { name = byDescription, description = "Keyword Needle" });
            var byDescriptionResponse = await Client.SendAsync(createByDescription);
            byDescriptionResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            using var byDescriptionJson = await ReadJsonAsync(byDescriptionResponse);
            created.Add(byDescriptionJson.RootElement.GetProperty("id").GetGuid());

            // 名称命中：大小写不敏感（请求用小写，库里是大写）。
            using var nameRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces?keyword=ws-name-{suffix}&maxResultCount=100",
                token);
            var nameResponse = await Client.SendAsync(nameRequest);
            nameResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var nameJson = await ReadJsonAsync(nameResponse);
            nameJson.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(1);
            nameJson.RootElement.GetProperty("items")[0].GetProperty("name").GetString().ShouldBe(byName);

            // 描述命中。
            using var descriptionRequest = CreateJsonRequest(
                HttpMethod.Get,
                $"/api/workspaces?keyword=needle&maxResultCount=100",
                token);
            var descriptionResponse = await Client.SendAsync(descriptionRequest);
            descriptionResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var descriptionJson = await ReadJsonAsync(descriptionResponse);
            descriptionJson.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(1);
            descriptionJson.RootElement.GetProperty("items")[0].GetProperty("name").GetString()
                .ShouldBe(byDescription);

            // 无结果。
            using var missingRequest = CreateJsonRequest(
                HttpMethod.Get,
                "/api/workspaces?keyword=no-such-workspace-xyz&maxResultCount=100",
                token);
            var missingResponse = await Client.SendAsync(missingRequest);
            missingResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var missingJson = await ReadJsonAsync(missingResponse);
            missingJson.RootElement.GetProperty("totalCount").GetInt32().ShouldBe(0);
            missingJson.RootElement.GetProperty("items").GetArrayLength().ShouldBe(0);
        }
        finally
        {
            foreach (var id in created)
            {
                using var deleteRequest = CreateJsonRequest(
                    HttpMethod.Delete,
                    $"/api/workspaces/{id}",
                    token);
                try
                {
                    await Client.SendAsync(deleteRequest);
                }
                catch
                {
                    // 清理失败不影响断言结果。
                }
            }
        }
    }
}
