using MingXin.GitDesk.Localization;
using Volo.Abp.AspNetCore.Mvc.UI.RazorPages;

namespace MingXin.GitDesk.Web.Pages;

public abstract class GitDeskPageModel : AbpPageModel
{
    protected GitDeskPageModel()
    {
        LocalizationResourceType = typeof(GitDeskResource);
    }
}
