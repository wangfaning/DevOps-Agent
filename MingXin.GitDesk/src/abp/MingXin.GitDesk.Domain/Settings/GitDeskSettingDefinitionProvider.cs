using Volo.Abp.Settings;

namespace MingXin.GitDesk.Settings;

public class GitDeskSettingDefinitionProvider : SettingDefinitionProvider
{
    public override void Define(ISettingDefinitionContext context)
    {
        //Define your own settings here. Example:
        //context.Add(new SettingDefinition(GitDeskSettings.MySetting1));
    }
}
