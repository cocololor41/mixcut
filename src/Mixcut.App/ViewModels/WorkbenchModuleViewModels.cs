using CommunityToolkit.Mvvm.ComponentModel;

namespace Mixcut.App.ViewModels;

/// <summary>
/// UI 模块 ViewModel 的过渡基类。
/// 当前 XAML 为兼容既有后端命令仍直接绑定 MainViewModel，后续可按模块逐步迁移绑定。
/// </summary>
public abstract partial class WorkbenchModuleViewModel : ObservableObject
{
    protected WorkbenchModuleViewModel(MainViewModel owner)
    {
        Owner = owner;
    }

    public MainViewModel Owner { get; }
}

public sealed partial class WorkbenchTopBarViewModel : WorkbenchModuleViewModel
{
    public WorkbenchTopBarViewModel(MainViewModel owner)
        : base(owner)
    {
    }
}

public sealed partial class WorkbenchSidebarViewModel : WorkbenchModuleViewModel
{
    public WorkbenchSidebarViewModel(MainViewModel owner)
        : base(owner)
    {
    }
}

public sealed partial class MaterialLibraryPaneViewModel : WorkbenchModuleViewModel
{
    public MaterialLibraryPaneViewModel(MainViewModel owner)
        : base(owner)
    {
    }
}

public sealed partial class PreviewTimelinePaneViewModel : WorkbenchModuleViewModel
{
    public PreviewTimelinePaneViewModel(MainViewModel owner)
        : base(owner)
    {
    }
}

public sealed partial class AiTaskResultsPaneViewModel : WorkbenchModuleViewModel
{
    public AiTaskResultsPaneViewModel(MainViewModel owner)
        : base(owner)
    {
    }
}

public sealed partial class WorkbenchStatusStripViewModel : WorkbenchModuleViewModel
{
    public WorkbenchStatusStripViewModel(MainViewModel owner)
        : base(owner)
    {
    }
}
