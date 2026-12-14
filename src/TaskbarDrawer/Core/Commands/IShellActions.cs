namespace TaskbarDrawer.Core.Commands;

/// <summary>
/// 命令的落点：由组合根（AppShell）实现，测试用假实现断言「哪条命令调了哪个动作」。
/// 抽这一层是为了让路由可回归：以前 31 个 case 全在 UI 类里，改错只能在界面上发现。
/// </summary>
public interface IShellActions
{
    void NewScene(string monitorDevice);
    void ToggleScene(int groupId, string source);
    void CloseRunningScene(int groupId);
    void RestoreScene(string savedId);
    void ExpandLatest(string monitorDevice);
    void ExpandAll(string monitorDevice);
    void OpenPanel();
    void ShowHelp();
    void OpenSceneEditor(string savedId);
    void OpenExclusionManager();
    void CheckForUpdate();
    void SetSingleWindowMode(bool value);
    void SetAutoStart(bool value);
    void SetTaskbarDropEnabled(bool value);
    void SetMonitorFlag(MonitorKind kind, bool value);
    void SetMonitorInterval(int seconds);
    void SetNetworkInterface(string interfaceId);
    void ChangeHotkey(uint modifiers, uint virtualKey);
    void SetSceneBadgeScale(double value);
    void RemoveSceneWindow(string savedId, int index);
    void AppendWindowToScene(string savedId, long handle);
    void RefreshSceneEditor(string savedId);
    void RenameSavedGroup(string savedId);
    void DissolveScene(string savedId);
    void SetSceneBadge(string savedId, SceneBadge badge);
    void ChangePaletteColor(int index, string color);
    void ResetBadgePalette();
    void SetExclusionEnabled(int index, bool enabled);
    void DeleteExclusion(int index);
    void AddExclusion(string exePath, string processName);
    void RefreshExclusionManager();
}
