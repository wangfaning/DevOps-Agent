using CommunityToolkit.Mvvm.ComponentModel;
using MingXin.GitDesk.Desktop.Services;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>诊断包里的一项：标题 + 一句说明 + 是否带上（MAINT-01 的“允许勾选”）。</summary>
public partial class DiagnosticItemViewModel : ObservableObject
{
    public DiagnosticItemViewModel(DiagnosticSection section)
    {
        Section = section;
    }

    public DiagnosticSection Section { get; }

    public string Title => Section.Title;

    public string Detail => $"{Section.Detail} · {Section.FileName}";

    [ObservableProperty] private bool _isIncluded = true;
}