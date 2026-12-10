using MingXin.GitDesk.Localization;
using Volo.Abp.AspNetCore.Mvc;

namespace MingXin.GitDesk.Controllers;

/* Inherit your controllers from this class.
 */
public abstract class GitDeskController : AbpControllerBase
{
    protected GitDeskController()
    {
        LocalizationResource = typeof(GitDeskResource);
    }
}
