using TaskbarDrawer.Core;
using TaskbarDrawer.Core.Commands;

namespace TaskbarDrawer;

/// <summary>
/// 唯一的 UI 命令入口：真正的映射在 <see cref="ShellCommandDispatcher"/>（Core，可单测）。
/// 这里只做三件事：把动作接口的实现接到现有命令方法上、转发、保持「不碰控件」的约束。
/// </summary>
public sealed partial class AppShell
{
    private ShellCommandDispatcher _commandDispatcher;

    private void ExecuteCommand(ShellCommand command)
    {
        if (_disposed || command == null) return;
        _commandDispatcher.Dispatch(command);
    }

    /// <summary>
    /// 把 31 个动作接到现有私有方法上。嵌套类可以访问外层私有成员，
    /// 所以不需要为了测试把业务方法改成 public。
    /// </summary>
    private sealed class CommandActions : IShellActions
    {
        private readonly AppShell _shell;

        public CommandActions(AppShell shell) => _shell = shell;

        public void NewScene(string monitorDevice) => _shell.NewScene(monitorDevice);
        public void ToggleScene(int groupId, string source) => _shell.ToggleScene(groupId, source);
        public void CloseRunningScene(int groupId) => _shell.CloseRunningScene(groupId);
        public void RestoreScene(string savedId) => _shell.RestoreScene(savedId);
        public void ExpandLatest(string monitorDevice) => _shell.ExpandLatest(monitorDevice);
        public void ExpandAll(string monitorDevice) => _shell.ExpandAll(monitorDevice);
        public void OpenPanel() => _shell.OpenPanel();
        public void ShowHelp() => _shell.ShowHelp();
        public void OpenSceneEditor(string savedId) => _shell.OpenSceneEditor(savedId);
        public void OpenExclusionManager() => _shell.OpenExclusionManager();
        public void CheckForUpdate() => _ = _shell.CheckForUpdateAsync();
        public void SetSingleWindowMode(bool value) => _shell.SetSingleWindowMode(value);
        public void SetAutoStart(bool value) => _shell.SetAutoStart(value);
        public void SetTaskbarDropEnabled(bool value) => _shell.SetTaskbarDropEnabled(value);
        public void ChangeHotkey(uint modifiers, uint virtualKey) => _shell.ChangeHotkey(modifiers, virtualKey);
        public void SetSceneBadgeScale(double value) => _shell.SetSceneBadgeScale(value);
        public void RemoveSceneWindow(string savedId, int index) => _shell.RemoveSceneWindow(savedId, index);
        public void AppendWindowToScene(string savedId, long handle) => _shell.AppendWindowToScene(savedId, handle);
        public void RenameSavedGroup(string savedId) => _shell.RenameSavedGroup(savedId, _shell._sceneEditor);
        public void DissolveScene(string savedId) => _shell.DissolveScene(savedId, keepSnapshot: false);
        public void SetSceneBadge(string savedId, SceneBadge badge) => _shell.SetSceneBadge(savedId, badge);
        public void ChangePaletteColor(int index, string color) => _shell.ChangePaletteColor(index, color);
        public void ResetBadgePalette() => _shell.ResetBadgePalette();
        public void SetExclusionEnabled(int index, bool enabled) => _shell.SetExclusionEnabled(index, enabled);
        public void DeleteExclusion(int index) => _shell.DeleteExclusion(index);
        public void AddExclusion(string exePath, string processName) => _shell.AddExclusion(exePath, processName);
        public void RefreshExclusionManager() => _shell.RefreshExclusionManager();

        // 面板只负责「当前打开的编辑窗口」：别的场景刷新不该动它。
        public void RefreshSceneEditor(string savedId)
        {
            if (string.Equals(_shell._sceneEditorId, savedId, StringComparison.Ordinal)) _shell.RefreshSceneEditor();
        }

        public void SetMonitorFlag(MonitorKind kind, bool value) => _shell.SetMonitorSetting(settings =>
        {
            if (kind == MonitorKind.Network) settings.MonitorNetwork = value;
            else if (kind == MonitorKind.Cpu) settings.MonitorCpu = value;
            else settings.MonitorMemory = value;
        });

        public void SetMonitorInterval(int seconds)
            => _shell.SetMonitorSetting(settings => settings.MonitorIntervalSeconds = seconds);

        public void SetNetworkInterface(string interfaceId)
            => _shell.SetMonitorSetting(settings => settings.MonitorNetworkInterface = interfaceId);
    }
}
