using TaskbarDrawer.Core;
using TaskbarDrawer.Core.Commands;

namespace TaskbarDrawer;

/// <summary>
/// 唯一的 UI 命令路由：主面板 / 场景详情 / 排除管理发命令，这里翻译成应用服务调用。
/// 这里不碰控件；反馈、写配置、状态刷新仍由被调用的命令方法负责。
/// </summary>
public sealed partial class AppShell
{
    private void ExecuteCommand(ShellCommand command)
    {
        if (_disposed || command == null) return;

        switch (command)
        {
            case NewSceneCommand c:
                NewScene(c.MonitorDevice);
                break;
            case ToggleSceneCommand c:
                ToggleScene(c.GroupId, c.Source);
                break;
            case CloseSceneWindowsCommand c:
                CloseRunningScene(c.GroupId);
                break;
            case RestoreSceneCommand c:
                RestoreScene(c.SavedId);
                break;
            case ExpandLatestCommand c:
                ExpandLatest(c.MonitorDevice);
                break;
            case ExpandAllCommand c:
                ExpandAll(c.MonitorDevice);
                break;
            case OpenPanelCommand:
                OpenPanel();
                break;
            case OpenHelpCommand:
                ShowHelp();
                break;
            case OpenSceneEditorCommand c:
                OpenSceneEditor(c.SavedId);
                break;
            case OpenExclusionsCommand:
                OpenExclusionManager();
                break;
            case CheckUpdateCommand:
                _ = CheckForUpdateAsync();
                break;
            case SetSingleWindowCommand c:
                SetSingleWindowMode(c.Value);
                break;
            case SetAutoStartCommand c:
                SetAutoStart(c.Value);
                break;
            case SetTaskbarDropCommand c:
                SetTaskbarDropEnabled(c.Value);
                break;
            case SetMonitorFlagCommand c:
                SetMonitorSetting(settings =>
                {
                    if (c.Kind == MonitorKind.Network) settings.MonitorNetwork = c.Value;
                    else if (c.Kind == MonitorKind.Cpu) settings.MonitorCpu = c.Value;
                    else settings.MonitorMemory = c.Value;
                });
                break;
            case SetMonitorIntervalCommand c:
                SetMonitorSetting(settings => settings.MonitorIntervalSeconds = c.Seconds);
                break;
            case SetNetworkInterfaceCommand c:
                SetMonitorSetting(settings => settings.MonitorNetworkInterface = c.InterfaceId);
                break;
            case ChangeHotkeyCommand c:
                ChangeHotkey(c.Modifiers, c.VirtualKey);
                break;
            case SetSceneBadgeScaleCommand c:
                SetSceneBadgeScale(c.Value);
                break;
            case RemoveSceneWindowCommand c:
                RemoveSceneWindow(c.SavedId, c.Index);
                break;
            case AppendSceneWindowCommand c:
                AppendWindowToScene(c.SavedId, c.Handle);
                break;
            case RefreshSceneEditorCommand c:
                if (string.Equals(_sceneEditorId, c.SavedId, StringComparison.Ordinal)) RefreshSceneEditor();
                break;
            case RenameSceneCommand c:
                RenameSavedGroup(c.SavedId, _sceneEditor);
                break;
            case DeleteSceneCommand c:
                DissolveScene(c.SavedId, keepSnapshot: false);
                break;
            case SetSceneBadgeCommand c:
                SetSceneBadge(c.SavedId, c.Badge);
                break;
            case SetPaletteColorCommand c:
                ChangePaletteColor(c.Index, c.Color);
                break;
            case ResetPaletteCommand:
                ResetBadgePalette();
                break;
            case SetExclusionEnabledCommand c:
                SetExclusionEnabled(c.Index, c.Enabled);
                break;
            case DeleteExclusionCommand c:
                DeleteExclusion(c.Index);
                break;
            case AddExclusionCommand c:
                AddExclusion(c.ExePath, c.ProcessName);
                break;
            case RefreshExclusionsCommand:
                RefreshExclusionManager();
                break;
        }
    }
}
