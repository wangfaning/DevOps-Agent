using Microsoft.AspNetCore.Builder;
using MingXin.GitDesk;
using Volo.Abp.AspNetCore.TestBase;

var builder = WebApplication.CreateBuilder();
builder.Environment.ContentRootPath = GetWebProjectContentRootPathHelper.Get("MingXin.GitDesk.Web.csproj"); 
await builder.RunAbpModuleAsync<GitDeskWebTestModule>(applicationName: "MingXin.GitDesk.Web");

public partial class Program
{
}
