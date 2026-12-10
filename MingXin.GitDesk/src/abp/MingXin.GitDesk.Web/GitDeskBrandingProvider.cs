using Volo.Abp.Ui.Branding;
using Volo.Abp.DependencyInjection;
using Microsoft.Extensions.Localization;
using MingXin.GitDesk.Localization;

namespace MingXin.GitDesk.Web;

[Dependency(ReplaceServices = true)]
public class GitDeskBrandingProvider : DefaultBrandingProvider
{
    private IStringLocalizer<GitDeskResource> _localizer;

    public GitDeskBrandingProvider(IStringLocalizer<GitDeskResource> localizer)
    {
        _localizer = localizer;
    }

    public override string AppName => _localizer["AppName"];

    public override string? LogoUrl => "~/images/logo/leptonxlite/logo-light-thumbnail.png";
}
