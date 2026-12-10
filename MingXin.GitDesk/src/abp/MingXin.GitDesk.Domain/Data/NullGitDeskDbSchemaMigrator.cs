using System.Threading.Tasks;
using Volo.Abp.DependencyInjection;

namespace MingXin.GitDesk.Data;

/* This is used if database provider does't define
 * IGitDeskDbSchemaMigrator implementation.
 */
public class NullGitDeskDbSchemaMigrator : IGitDeskDbSchemaMigrator, ITransientDependency
{
    public Task MigrateAsync()
    {
        return Task.CompletedTask;
    }
}
