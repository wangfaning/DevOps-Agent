using System;
using System.Threading.Tasks;
using MingXin.GitDesk.Workspace.Contracts;
using MingXin.GitDesk.Workspace.Domain;
using Shouldly;
using Volo.Abp.Application.Dtos;
using Volo.Abp.MultiTenancy;
using Xunit;

namespace MingXin.GitDesk.Workspace.Tests;

/// <summary>
/// 跨租户隔离验收：同名工作区在不同租户下可共存，且列表互不可见。
/// 覆盖 G1 第 5 章遗留的“跨租户同名隔离”失败路径。
/// </summary>
public class WorkspaceTenantIsolationTests : GitDeskApplicationTestBase<WorkspaceApplicationTestModule>
{
    private readonly ITeamWorkspaceAppService _workspaceAppService;
    private readonly ICurrentTenant _currentTenant;

    public WorkspaceTenantIsolationTests()
    {
        _workspaceAppService = GetRequiredService<ITeamWorkspaceAppService>();
        _currentTenant = GetRequiredService<ICurrentTenant>();
    }

    [Fact]
    public async Task Should_Allow_Same_Workspace_Name_In_Different_Tenants()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        using (_currentTenant.Change(tenantA))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
                {
                    Name = "共享名称工作区",
                    Description = "tenant-a"
                });
            });
        }

        using (_currentTenant.Change(tenantB))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                var created = await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
                {
                    Name = "共享名称工作区",
                    Description = "tenant-b"
                });
                created.Name.ShouldBe("共享名称工作区");
            });
        }

        using (_currentTenant.Change(tenantA))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                await Should.ThrowAsync<WorkspaceNameAlreadyExistsException>(async () =>
                    await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
                    {
                        Name = "共享名称工作区",
                        Description = "tenant-a-duplicate"
                    }));
            });
        }
    }

    [Fact]
    public async Task Should_Isolate_Workspace_Lists_Between_Tenants()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        using (_currentTenant.Change(tenantA))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto { Name = "仅 A 可见" });
            });
        }

        using (_currentTenant.Change(tenantB))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto { Name = "仅 B 可见" });
            });
        }

        using (_currentTenant.Change(tenantA))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                var list = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput());
                list.TotalCount.ShouldBe(1);
                list.Items[0].Name.ShouldBe("仅 A 可见");
            });
        }

        using (_currentTenant.Change(tenantB))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                var list = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput());
                list.TotalCount.ShouldBe(1);
                list.Items[0].Name.ShouldBe("仅 B 可见");
            });
        }

        using (_currentTenant.Change(null))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                var list = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput());
                list.TotalCount.ShouldBe(0);
            });
        }
    }
}

