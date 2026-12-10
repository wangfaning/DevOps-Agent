using System.Threading.Tasks;

namespace MingXin.GitDesk.Data;

public interface IGitDeskDbSchemaMigrator
{
    Task MigrateAsync();
}
