using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MingXin.GitDesk.EntityFrameworkCore;
using MingXin.GitDesk.Identity;
using MingXin.GitDesk.Identity.EntityFrameworkCore;
using MingXin.GitDesk.Identity.HttpApi;
using MingXin.GitDesk.Workspace;
using MingXin.GitDesk.Workspace.EntityFrameworkCore;
using MingXin.GitDesk.Workspace.HttpApi;
using MingXin.GitDesk.Policy;
using MingXin.GitDesk.Policy.EntityFrameworkCore;
using MingXin.GitDesk.Policy.HttpApi;
using MingXin.GitDesk.Audit;
using MingXin.GitDesk.Audit.EntityFrameworkCore;
using MingXin.GitDesk.Audit.HttpApi;
using MingXin.GitDesk.Registry;
using MingXin.GitDesk.Registry.EntityFrameworkCore;
using MingXin.GitDesk.Registry.HttpApi;
using MingXin.GitDesk.License;
using MingXin.GitDesk.License.EntityFrameworkCore;
using MingXin.GitDesk.License.HttpApi;
using MingXin.GitDesk.Localization;
using MingXin.GitDesk.MultiTenancy;
using MingXin.GitDesk.Permissions;
using MingXin.GitDesk.Web.Menus;
using MingXin.GitDesk.Web.HealthChecks;
using Microsoft.OpenApi;
using Volo.Abp;
using Volo.Abp.Studio;
using Volo.Abp.AspNetCore.ExceptionHandling;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.AspNetCore.Mvc.Localization;
using Volo.Abp.AspNetCore.Mvc.UI;
using Volo.Abp.AspNetCore.Mvc.UI.Bootstrap;
using Volo.Abp.AspNetCore.Mvc.UI.Theme.Shared;
using Volo.Abp.MultiTenancy;
using Volo.Abp.AspNetCore.Mvc.UI.Theme.LeptonXLite;
using Volo.Abp.AspNetCore.Mvc.UI.Theme.LeptonXLite.Bundling;
using Volo.Abp.Autofac;
using Volo.Abp.Mapperly;
using Volo.Abp.Modularity;
using Volo.Abp.AspNetCore.MultiTenancy;
using Volo.Abp.PermissionManagement;
using Volo.Abp.PermissionManagement.Web;
using Volo.Abp.UI.Navigation.Urls;
using Volo.Abp.UI;
using Volo.Abp.UI.Navigation;
using Volo.Abp.VirtualFileSystem;
using Volo.Abp.Identity.Web;
using Volo.Abp.FeatureManagement;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using Volo.Abp.TenantManagement.Web;
using System;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Extensions.DependencyInjection;
using Volo.Abp.Account.Web;
using Volo.Abp.AspNetCore.Mvc.UI.Bundling;
using Volo.Abp.AspNetCore.Mvc.UI.Theme.Shared.Toolbars;
using Volo.Abp.AspNetCore.Serilog;
using Volo.Abp.Identity;
using Volo.Abp.Swashbuckle;
using Volo.Abp.OpenIddict;
using Volo.Abp.Security.Claims;
using Volo.Abp.SettingManagement.Web;

namespace MingXin.GitDesk.Web;

[DependsOn(
    typeof(GitDeskHttpApiModule),
    typeof(GitDeskApplicationModule),
    typeof(GitDeskEntityFrameworkCoreModule),
    typeof(IdentityEntityFrameworkCoreModule),
    typeof(IdentityHttpApiModule),
    typeof(WorkspaceEntityFrameworkCoreModule),
    typeof(WorkspaceHttpApiModule),
    typeof(PolicyEntityFrameworkCoreModule),
    typeof(PolicyHttpApiModule),
    typeof(AuditEntityFrameworkCoreModule),
    typeof(AuditHttpApiModule),
    typeof(RegistryEntityFrameworkCoreModule),
    typeof(RegistryHttpApiModule),
    typeof(LicenseEntityFrameworkCoreModule),
    typeof(LicenseHttpApiModule),
    typeof(AbpAutofacModule),
    typeof(AbpIdentityWebModule),
    typeof(AbpAspNetCoreMvcUiLeptonXLiteThemeModule),
    typeof(AbpAccountWebOpenIddictModule),
    typeof(AbpTenantManagementWebModule),
    typeof(AbpFeatureManagementWebModule),
    typeof(AbpSwashbuckleModule),
    typeof(AbpAspNetCoreSerilogModule)
)]
public class GitDeskWebModule : AbpModule
{
    public override void PreConfigureServices(ServiceConfigurationContext context)
    {
        var hostingEnvironment = context.Services.GetHostingEnvironment();
        var configuration = context.Services.GetConfiguration();

        // 兜底：UoW 提交阶段抛出的业务异常（如唯一索引冲突）会绕过控制器 catch，
        // 不映射的话 ABP 默认把 BusinessException 打成 403，客户端无法识别为冲突。
        Configure<AbpExceptionHttpStatusCodeOptions>(options =>
        {
            options.Map("GitDesk.Workspace:DuplicateName", HttpStatusCode.Conflict);
            options.Map("GitDesk.Workspace:DuplicateResourceName", HttpStatusCode.Conflict);
            options.Map("GitDesk.Workspace:ConcurrencyConflict", HttpStatusCode.Conflict);
        });

        Configure<AbpExceptionHandlingOptions>(options =>
        {
            options.SendExceptionsDetailsToClients = hostingEnvironment.IsDevelopment();
            options.SendStackTraceToClients = false;
        });

        // 多租户解析：显式注册 __tenant 头与 ?__tenant= 查询串解析器，
        // 否则 HTTP 请求会一直落在 host 上下文（TenantId 为 null），跨租户隔离无从生效。
        Configure<AbpMultiTenancyOptions>(options =>
        {
            options.IsEnabled = MultiTenancyConsts.IsEnabled;
        });

        context.Services.PreConfigure<AbpMvcDataAnnotationsLocalizationOptions>(options =>
        {
            options.AddAssemblyResource(
                typeof(GitDeskResource),
                typeof(GitDeskDomainModule).Assembly,
                typeof(GitDeskDomainSharedModule).Assembly,
                typeof(GitDeskApplicationModule).Assembly,
                typeof(GitDeskApplicationContractsModule).Assembly,
                typeof(GitDeskWebModule).Assembly
            );
        });

        PreConfigure<OpenIddictBuilder>(builder =>
        {
            builder.AddValidation(options =>
            {
                options.AddAudiences("GitDesk");
                options.UseLocalServer();
                options.UseAspNetCore();
            });
        });

        if (!hostingEnvironment.IsDevelopment())
        {
            PreConfigure<AbpOpenIddictAspNetCoreOptions>(options =>
            {
                options.AddDevelopmentEncryptionAndSigningCertificate = false;
            });

            PreConfigure<OpenIddictServerBuilder>(serverBuilder =>
            {
                serverBuilder.AddProductionEncryptionAndSigningCertificate("openiddict.pfx", configuration["AuthServer:CertificatePassPhrase"]!);
                serverBuilder.SetIssuer(new Uri(configuration["AuthServer:Authority"]!));
            });
        }
    }

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        var hostingEnvironment = context.Services.GetHostingEnvironment();
        var configuration = context.Services.GetConfiguration();

        if (!configuration.GetValue<bool>("App:DisablePII"))
        {
            Microsoft.IdentityModel.Logging.IdentityModelEventSource.ShowPII = true;
            Microsoft.IdentityModel.Logging.IdentityModelEventSource.LogCompleteSecurityArtifact = true;
        }

        if (!configuration.GetValue<bool>("AuthServer:RequireHttpsMetadata"))
        {
            Configure<OpenIddictServerAspNetCoreOptions>(options =>
            {
                options.DisableTransportSecurityRequirement = true;
            });
            
            Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
            });
        }

        if (hostingEnvironment.IsDevelopment())
        {
            context.Services.AddRazorPages()
                .AddRazorRuntimeCompilation();
        }

        ConfigureBundles(hostingEnvironment);
        ConfigureUrls(configuration);
        ConfigureHealthChecks(context);
        ConfigureAuthentication(context);
        ConfigureVirtualFileSystem(hostingEnvironment);
        ConfigureNavigationServices();
        ConfigureAutoApiControllers();
        ConfigureSwaggerServices(context.Services);

        Configure<PermissionManagementOptions>(options =>
        {
            options.IsDynamicPermissionStoreEnabled = true;
        });
        
        Configure<RazorPagesOptions>(options =>
        {
            options.Conventions.AuthorizePage("/Books/Index", GitDeskPermissions.Books.Default);
            options.Conventions.AuthorizePage("/Books/CreateModal", GitDeskPermissions.Books.Create);
            options.Conventions.AuthorizePage("/Books/EditModal", GitDeskPermissions.Books.Edit);
            options.Conventions.AuthorizePage("/Authors/Index", GitDeskPermissions.Authors.Default);
            options.Conventions.AuthorizePage("/Authors/CreateModal", GitDeskPermissions.Authors.Create);
            options.Conventions.AuthorizePage("/Authors/EditModal", GitDeskPermissions.Authors.Edit);
        });
    }


    private void ConfigureHealthChecks(ServiceConfigurationContext context)
    {
        context.Services.AddGitDeskHealthChecks();
    }

    private void ConfigureBundles(IHostEnvironment hostingEnvironment)
    {
        Configure<AbpBundlingOptions>(options =>
        {
            options.StyleBundles.Configure(
                LeptonXLiteThemeBundles.Styles.Global,
                bundle =>
                {
                    bundle.AddFiles("/global-styles.css");
                }
            );

            options.ScriptBundles.Configure(
                LeptonXLiteThemeBundles.Scripts.Global,
                bundle =>
                {
                    bundle.AddFiles("/global-scripts.js");
                    if (hostingEnvironment.IsDevelopment())
                    {
                        bundle.AddFiles("/dev-login-helper.js");
                    }
                }
            );
        });
    }

    private void ConfigureUrls(IConfiguration configuration)
    {
        Configure<AppUrlOptions>(options =>
        {
            options.Applications["MVC"].RootUrl = configuration["App:SelfUrl"];
        });
    }

    private void ConfigureAuthentication(ServiceConfigurationContext context)
    {
        context.Services.ForwardIdentityAuthenticationForBearer(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        context.Services.Configure<AbpClaimsPrincipalFactoryOptions>(options =>
        {
            options.IsDynamicClaimsEnabled = true;
        });
    }

    private void ConfigureVirtualFileSystem(IWebHostEnvironment hostingEnvironment)
    {
        Configure<AbpVirtualFileSystemOptions>(options =>
        {
            options.FileSets.AddEmbedded<GitDeskWebModule>();

            if (hostingEnvironment.IsDevelopment())
            {
                options.FileSets.ReplaceEmbeddedByPhysical<GitDeskDomainSharedModule>(Path.Combine(hostingEnvironment.ContentRootPath, string.Format("..{0}MingXin.GitDesk.Domain.Shared", Path.DirectorySeparatorChar)));
                options.FileSets.ReplaceEmbeddedByPhysical<GitDeskDomainModule>(Path.Combine(hostingEnvironment.ContentRootPath, string.Format("..{0}MingXin.GitDesk.Domain", Path.DirectorySeparatorChar)));
                options.FileSets.ReplaceEmbeddedByPhysical<GitDeskApplicationContractsModule>(Path.Combine(hostingEnvironment.ContentRootPath, string.Format("..{0}MingXin.GitDesk.Application.Contracts", Path.DirectorySeparatorChar)));
                options.FileSets.ReplaceEmbeddedByPhysical<GitDeskApplicationModule>(Path.Combine(hostingEnvironment.ContentRootPath, string.Format("..{0}MingXin.GitDesk.Application", Path.DirectorySeparatorChar)));
                options.FileSets.ReplaceEmbeddedByPhysical<GitDeskHttpApiModule>(Path.Combine(hostingEnvironment.ContentRootPath, string.Format("..{0}..{0}src{0}MingXin.GitDesk.HttpApi", Path.DirectorySeparatorChar)));
                options.FileSets.ReplaceEmbeddedByPhysical<GitDeskWebModule>(hostingEnvironment.ContentRootPath);
            }
        });
    }

    private void ConfigureNavigationServices()
    {
        Configure<AbpNavigationOptions>(options =>
        {
            options.MenuContributors.Add(new GitDeskMenuContributor());
        });

        Configure<AbpToolbarOptions>(options =>
        {
            options.Contributors.Add(new GitDeskToolbarContributor());
        });
    }

    private void ConfigureAutoApiControllers()
    {
        Configure<AbpAspNetCoreMvcOptions>(options =>
        {
            options.ConventionalControllers.Create(typeof(GitDeskApplicationModule).Assembly);
            options.ConventionalControllers.Create(typeof(IdentityApplicationModule).Assembly);
            options.ConventionalControllers.Create(typeof(PolicyApplicationModule).Assembly);
            options.ConventionalControllers.Create(typeof(AuditApplicationModule).Assembly);
            options.ConventionalControllers.Create(typeof(RegistryApplicationModule).Assembly);
            options.ConventionalControllers.Create(typeof(LicenseApplicationModule).Assembly);
        });
    }

    private void ConfigureSwaggerServices(IServiceCollection services)
    {
        services.AddAbpSwaggerGen(
            options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo { Title = "GitDesk API", Version = "v1" });
                options.DocInclusionPredicate((docName, description) => true);
                options.CustomSchemaIds(type => type.FullName);

                options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Description = "输入 OpenIddict access_token"
                });
                options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("Bearer", document)] = new System.Collections.Generic.List<string>()
                });
            }
        );
    }

    public override void OnApplicationInitialization(ApplicationInitializationContext context)
    {
        var app = context.GetApplicationBuilder();
        var env = context.GetEnvironment();
        var logger = context.ServiceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<GitDeskWebModule>>();

        var tenancyOptions = context.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<AbpMultiTenancyOptions>>().Value;
        var resolveOptions = context.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<AbpTenantResolveOptions>>().Value;

        // 在初始化阶段（选项已最终确定）修正解析链：
        // 1) CurrentUserTenantResolveContributor 对 host 用户会返回空结果并短路整条链，导致 __tenant 永远读不到；
        // 2) 显式把 __tenant 头解析器放到最前，保证 HTTP 端到端按租户隔离。
        resolveOptions.TenantResolvers.RemoveAll(x => x.GetType().Name == "CurrentUserTenantResolveContributor");
        resolveOptions.TenantResolvers.RemoveAll(x => x.GetType().Name == "HeaderTenantResolveContributor");
        resolveOptions.TenantResolvers.Insert(0, new HeaderTenantResolveContributor());

        logger.LogInformation(
            "Multi-tenancy: enabled={Enabled}, resolvers=[{Resolvers}]",
            tenancyOptions.IsEnabled,
            string.Join(",", resolveOptions.TenantResolvers.Select(x => x.GetType().Name)));

        if (!env.IsDevelopment())
        {
            // 兜底降级（最外层）：数据库不可用时 OpenIddict 验签、租户解析等会在
            // UseAbpExceptionHandling 之前抛出，ABP 处理器接管不到，Kestrel 只能回空 body 的 500。
            // 统一降级为 503 + 可识别错误码，保证客户端能给出可读提示。
            app.Use(async (httpContext, next) =>
            {
                try
                {
                    await next();
                }
                catch (System.Exception exception) when (!httpContext.Response.HasStarted)
                {
                    logger.LogError(exception, "Unhandled exception at the outermost middleware layer.");
                    httpContext.Response.Clear();
                    httpContext.Response.StatusCode = Microsoft.AspNetCore.Http.StatusCodes.Status503ServiceUnavailable;
                    httpContext.Response.ContentType = "application/json; charset=utf-8";
                    await httpContext.Response.WriteAsync(
                        "{\"error\":{\"code\":\"GitDesk.Server:ServiceUnavailable\",\"message\":\"团队服务暂时不可用，请稍后重试。\"}}");
                }
            });
        }

        app.UseForwardedHeaders();

        if (env.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }

        app.UseAbpRequestLocalization();

        if (!env.IsDevelopment())
        {
            app.UseErrorPage();
            app.UseHsts();
        }

        app.UseCorrelationId();
        app.UseRouting();
        app.MapAbpStaticAssets();
        app.UseAbpSecurityHeaders();
        app.UseAuthentication();
        app.UseAbpOpenIddictValidation();

        if (MultiTenancyConsts.IsEnabled)
        {
            app.UseMultiTenancy();
        }

        app.UseAbpExceptionHandling();
        app.UseDynamicClaims();
        app.UseAuthorization();
        app.UseSwagger();
        app.UseAbpSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "GitDesk API");
        });
        app.UseAuditing();
        app.UseAbpSerilogEnrichers();
        app.UseConfiguredEndpoints();
    }
}
