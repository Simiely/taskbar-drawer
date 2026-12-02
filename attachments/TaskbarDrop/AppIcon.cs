using System.Drawing;

/// <summary>托盘与窗口图标：由 Assets/taskbar-drop.svg 设计，构建为多尺寸 ico 后嵌入。</summary>
internal static class AppIcon
{
    private const string ResourceName = "TaskbarDrop.tray.ico";

    /// <summary>按系统小图标尺寸取最清晰的一档，避免托盘缩放发虚。</summary>
    public static Icon Load()
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream(ResourceName);
        if (stream != null) return new Icon(stream, SystemInformation.SmallIconSize);

        return (Icon)SystemIcons.Application.Clone();
    }
}
