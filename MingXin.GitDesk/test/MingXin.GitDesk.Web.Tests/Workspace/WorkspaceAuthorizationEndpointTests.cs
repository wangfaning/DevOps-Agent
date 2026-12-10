using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using MingXin.GitDesk.Workspace.Permissions;
using Shouldly;
using Volo.Abp.PermissionManagement;
using Xunit;

namespace MingXin.GitDesk.Workspace;

[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class WorkspaceAuthorizationEndpointTests : GitDeskWebTestBase
{
    public WorkspaceAuthorizationEndpointTests()
    {
        // OpenIddict 默认只接受 HTTPS；测试宿主机使用 TestServer，切换基地址即可满足协议校验。
        Client.BaseAddress = new Uri("https://localhost");
    }

    [Fact]
    public async Task Admin_Permission_Grant_Should_Exist()
    {
        var permissionManager = GetRequiredService<IPermissionManager>();
        var granted = await permissionManager.GetAsync(
            WorkspacePermissions.TeamWorkspaces.Default, "R", "admin");
        granted.IsGranted.ShouldBeTrue();
    }

    [Fact]
    public void Host_Environment_Should_Be_Development()
    {
        GetRequiredService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>()
            .EnvironmentName.ShouldBe("Development");
    }

    [Fact]
    public async Task Anonymous_Request_Should_Return_401()
    {
        using var request = CreateJsonRequest(HttpMethod.Get, "/api/workspaces");
        request.Headers.Add("Accept", "application/json");

        var response = await Client.SendAsync(request);
        response.StatusCode.ShouldBe(
            HttpStatusCode.Unauthorized,
            $"Location={response.Headers.Location}; Server={response.Headers.Server}");
    }

    [Fact]
    public async Task Admin_Token_Should_Return_200()
    {
        var token = await GetTokenAsync("admin", "1q2w3E*");
        using var request = CreateJsonRequest(HttpMethod.Get, "/api/workspaces", token);

        var response = await Client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task User_Without_Permission_Should_Return_403()
    {
        await RegisterUserAsync("viewer", "Viewer123!", "viewer@gitdesk.local");
        var token = await GetTokenAsync("viewer", "Viewer123!");

        using var request = CreateJsonRequest(HttpMethod.Get, "/api/workspaces", token);
        var response = await Client.SendAsync(request);
        response.StatusCode.ShouldBe(
            HttpStatusCode.Forbidden,
            $"Location={response.Headers.Location}; Server={response.Headers.Server}");
    }
}
