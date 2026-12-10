using System.IO.Compression;
using System.Text;

namespace MingXin.GitDesk.Desktop.Services;

/// <summary>诊断包里的一项：标题给人看，内容写进 zip，勾选决定要不要带上（MAINT-01）。</summary>
public sealed class DiagnosticSection
{
    public DiagnosticSection(string key, string title, string detail, string content)
    {
        Key = key;
        Title = title;
        Detail = detail;
        Content = content;
    }

    public string Key { get; }

    public string Title { get; }

    public string Detail { get; }

    public string Content { get; }

    public string FileName => $"{Key}.txt";
}

/// <summary>
/// 一键导出诊断包：把勾中的几段文字打成一个 zip，顺手写一份 manifest。
/// 只读：不跑 gc、不改配置、不碰仓库；内容写入前一律脱敏。
/// </summary>
public static class DiagnosticPackage
{
    public static string Export(string zipPath, IEnumerable<DiagnosticSection> sections)
    {
        var picked = sections.ToList();
        var directory = Path.GetDirectoryName(zipPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            System.IO.Directory.CreateDirectory(directory);
        }

        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }

        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        var manifest = new StringBuilder();
        manifest.AppendLine("GitDesk 诊断包");
        manifest.AppendLine($"导出时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        manifest.AppendLine($"包含 {picked.Count} 项：");
        foreach (var section in picked)
        {
            manifest.AppendLine($"- {section.Title} → {section.FileName}（{section.Detail}）");
        }

        WriteEntry(archive, "manifest.txt", manifest.ToString());

        foreach (var section in picked)
        {
            WriteEntry(archive, section.FileName, GitDeskRedactor.Redact(section.Content));
        }

        return zipPath;
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }
}