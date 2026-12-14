namespace TaskbarDrawer.Core.Commands;

/// <summary>
/// 命令到动作的唯一映射。纯分派，不碰控件、不读配置，因此可以直接单测。
/// 新增命令类型时这里必须补分支：漏了会在第一次分派时抛异常，并由
/// ShellCommandDispatcherTests 的「全类型覆盖」用例在构建期暴露。
/// </summary>
public sealed class ShellCommandDispatcher
{
    private readonly IShellActions _actions;

    public ShellCommandDispatcher(IShellActions actions)
        => _actions = actions ?? throw new ArgumentNullException(nameof(actions));

    public void Dispatch(ShellCommand command)
    {
        switch (command)
        {
            case null:
                return;
            case NewSceneCommand c:
                _actions.NewScene(c.MonitorDevice);
                break;
            case ToggleSceneCommand c:
                _actions.ToggleScene(c.GroupId, c.Source);
                break;
            case CloseSceneWindowsCommand c:
                _actions.CloseRunningScene(c.GroupId);
                break;
            case RestoreSceneCommand c:
                _actions.RestoreScene(c.SavedId);
                break;
            case ExpandLatestCommand c:
                _actions.ExpandLatest(c.MonitorDevice);
                break;
            case ExpandAllCommand c:
                _actions.ExpandAll(c.MonitorDevice);
                break;
            case OpenPanelCommand:
                _actions.OpenPanel();
                break;
            case OpenHelpCommand:
                _actions.ShowHelp();
                break;
            case OpenSceneEditorCommand c:
                _actions.OpenSceneEditor(c.SavedId);
                break;
            case OpenExclusionsCommand:
                _actions.OpenExclusionManager();
                break;
            case CheckUpdateCommand:
                _actions.CheckForUpdate();
                break;
            case SetSingleWindowCommand c:
                _actions.SetSingleWindowMode(c.Value);
                break;
            case SetAutoStartCommand c:
                _actions.SetAutoStart(c.Value);
                break;
            case SetTaskbarDropCommand c:
                _actions.SetTaskbarDropEnabled(c.Value);
                break;
            case SetMonitorFlagCommand c:
                _actions.SetMonitorFlag(c.Kind, c.Value);
                break;
            case SetMonitorIntervalCommand c:
                _actions.SetMonitorInterval(c.Seconds);
                break;
            case SetNetworkInterfaceCommand c:
                _actions.SetNetworkInterface(c.InterfaceId);
                break;
            case ChangeHotkeyCommand c:
                _actions.ChangeHotkey(c.Modifiers, c.VirtualKey);
                break;
            case SetSceneBadgeScaleCommand c:
                _actions.SetSceneBadgeScale(c.Value);
                break;
            case RemoveSceneWindowCommand c:
                _actions.RemoveSceneWindow(c.SavedId, c.Index);
                break;
            case AppendSceneWindowCommand c:
                _actions.AppendWindowToScene(c.SavedId, c.Handle);
                break;
            case RefreshSceneEditorCommand c:
                _actions.RefreshSceneEditor(c.SavedId);
                break;
            case RenameSceneCommand c:
                _actions.RenameSavedGroup(c.SavedId);
                break;
            case DeleteSceneCommand c:
                _actions.DissolveScene(c.SavedId);
                break;
            case SetSceneBadgeCommand c:
                _actions.SetSceneBadge(c.SavedId, c.Badge);
                break;
            case SetPaletteColorCommand c:
                _actions.ChangePaletteColor(c.Index, c.Color);
                break;
            case ResetPaletteCommand:
                _actions.ResetBadgePalette();
                break;
            case SetExclusionEnabledCommand c:
                _actions.SetExclusionEnabled(c.Index, c.Enabled);
                break;
            case DeleteExclusionCommand c:
                _actions.DeleteExclusion(c.Index);
                break;
            case AddExclusionCommand c:
                _actions.AddExclusion(c.ExePath, c.ProcessName);
                break;
            case RefreshExclusionsCommand:
                _actions.RefreshExclusionManager();
                break;
            default:
                throw new InvalidOperationException($"命令没有接线：{command.GetType().Name}");
        }
    }
}
