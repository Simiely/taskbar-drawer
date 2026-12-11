namespace TaskbarDrawer.Core.Commands;

/// <summary>
/// UI 到应用层唯一的命令类型。窗口只发命令，不直接调业务方法。
/// 记录类型保证编译期可查，避免字符串事件总线。
/// </summary>
public abstract record ShellCommand;

public sealed record NewSceneCommand(string MonitorDevice = null) : ShellCommand;

public sealed record ToggleSceneCommand(int GroupId, string Source = "panel") : ShellCommand;

public sealed record CloseSceneWindowsCommand(int GroupId) : ShellCommand;

public sealed record RestoreSceneCommand(string SavedId) : ShellCommand;

public sealed record ExpandLatestCommand(string MonitorDevice = null) : ShellCommand;

public sealed record ExpandAllCommand(string MonitorDevice = null) : ShellCommand;

public sealed record OpenPanelCommand : ShellCommand;

public sealed record OpenHelpCommand : ShellCommand;

public sealed record OpenSceneEditorCommand(string SavedId) : ShellCommand;

public sealed record OpenExclusionsCommand : ShellCommand;

public sealed record CheckUpdateCommand : ShellCommand;

public sealed record SetSingleWindowCommand(bool Value) : ShellCommand;

public sealed record SetAutoStartCommand(bool Value) : ShellCommand;

public sealed record SetTaskbarDropCommand(bool Value) : ShellCommand;

public enum MonitorKind
{
    Network,
    Cpu,
    Memory
}

public sealed record SetMonitorFlagCommand(MonitorKind Kind, bool Value) : ShellCommand;

public sealed record SetMonitorIntervalCommand(int Seconds) : ShellCommand;

public sealed record SetNetworkInterfaceCommand(string InterfaceId) : ShellCommand;

public sealed record ChangeHotkeyCommand(uint Modifiers, uint VirtualKey) : ShellCommand;

public sealed record SetSceneBadgeScaleCommand(double Value) : ShellCommand;

public sealed record RemoveSceneWindowCommand(string SavedId, int Index) : ShellCommand;

public sealed record AppendSceneWindowCommand(string SavedId, long Handle) : ShellCommand;

public sealed record RefreshSceneEditorCommand(string SavedId) : ShellCommand;

public sealed record RenameSceneCommand(string SavedId) : ShellCommand;

public sealed record DeleteSceneCommand(string SavedId) : ShellCommand;

public sealed record SetSceneBadgeCommand(string SavedId, SceneBadge Badge) : ShellCommand;

public sealed record SetPaletteColorCommand(int Index, string Color) : ShellCommand;

public sealed record ResetPaletteCommand : ShellCommand;

public sealed record SetExclusionEnabledCommand(int Index, bool Enabled) : ShellCommand;

public sealed record DeleteExclusionCommand(int Index) : ShellCommand;

public sealed record AddExclusionCommand(string ExePath, string ProcessName) : ShellCommand;

public sealed record RefreshExclusionsCommand : ShellCommand;
