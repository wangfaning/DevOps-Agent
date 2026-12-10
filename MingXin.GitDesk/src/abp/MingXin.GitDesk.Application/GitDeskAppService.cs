using MingXin.GitDesk.Localization;
using Volo.Abp.Application.Services;

namespace MingXin.GitDesk;

/* Inherit your application services from this class.
 */
public abstract class GitDeskAppService : ApplicationService
{
    protected GitDeskAppService()
    {
        LocalizationResource = typeof(GitDeskResource);
    }
}
