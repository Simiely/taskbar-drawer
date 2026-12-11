using System.Windows;
using System.Windows.Media;

namespace TaskbarDrawer.UI;

/// <summary>
/// 普通工具窗的统一底座：原生标题栏、深色背景、不占任务栏、像素对齐。
/// 常驻程序里只有胶囊保留 layered；其它窗口都从这里继承，避免每窗一套样板。
/// </summary>
public abstract class ToolWindowBase : Window
{
    protected ToolWindowBase()
    {
        WindowStyle = WindowStyle.SingleBorderWindow;
        Background = Theme.PanelBackground;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
    }
}
