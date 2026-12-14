using TaskbarDrawer.Core;
using TaskbarDrawer.Core.Commands;
using Xunit;

namespace TaskbarDrawer.Tests;

/// <summary>
/// 路由回归：31 条命令到动作的映射以前全在 UI 类里，零用例。
/// 这里既断言「参数正确传递」，也断言「每种命令类型都有分支」。
/// </summary>
public class ShellCommandDispatcherTests
{
    private sealed class FakeActions : IShellActions
    {
        public readonly List<string> Calls = new();

        public void NewScene(string monitorDevice) => Calls.Add($"NewScene({monitorDevice})");
        public void ToggleScene(int groupId, string source) => Calls.Add($"ToggleScene({groupId},{source})");
        public void CloseRunningScene(int groupId) => Calls.Add($"CloseRunningScene({groupId})");
        public void RestoreScene(string savedId) => Calls.Add($"RestoreScene({savedId})");
        public void ExpandLatest(string monitorDevice) => Calls.Add($"ExpandLatest({monitorDevice})");
        public void ExpandAll(string monitorDevice) => Calls.Add($"ExpandAll({monitorDevice})");
        public void OpenPanel() => Calls.Add("OpenPanel()");
        public void ShowHelp() => Calls.Add("ShowHelp()");
        public void OpenSceneEditor(string savedId) => Calls.Add($"OpenSceneEditor({savedId})");
        public void OpenExclusionManager() => Calls.Add("OpenExclusionManager()");
        public void CheckForUpdate() => Calls.Add("CheckForUpdate()");
        public void SetSingleWindowMode(bool value) => Calls.Add($"SetSingleWindowMode({value})");
        public void SetAutoStart(bool value) => Calls.Add($"SetAutoStart({value})");
        public void SetTaskbarDropEnabled(bool value) => Calls.Add($"SetTaskbarDropEnabled({value})");
        public void SetMonitorFlag(MonitorKind kind, bool value) => Calls.Add($"SetMonitorFlag({kind},{value})");
        public void SetMonitorInterval(int seconds) => Calls.Add($"SetMonitorInterval({seconds})");
        public void SetNetworkInterface(string interfaceId) => Calls.Add($"SetNetworkInterface({interfaceId})");
        public void ChangeHotkey(uint modifiers, uint virtualKey) => Calls.Add($"ChangeHotkey({modifiers},{virtualKey})");
        public void SetSceneBadgeScale(double value) => Calls.Add($"SetSceneBadgeScale({value})");
        public void RemoveSceneWindow(string savedId, int index) => Calls.Add($"RemoveSceneWindow({savedId},{index})");
        public void AppendWindowToScene(string savedId, long handle) => Calls.Add($"AppendWindowToScene({savedId},{handle})");
        public void RefreshSceneEditor(string savedId) => Calls.Add($"RefreshSceneEditor({savedId})");
        public void RenameSavedGroup(string savedId) => Calls.Add($"RenameSavedGroup({savedId})");
        public void DissolveScene(string savedId) => Calls.Add($"DissolveScene({savedId})");
        public void SetSceneBadge(string savedId, SceneBadge badge) => Calls.Add($"SetSceneBadge({savedId},{badge})");
        public void ChangePaletteColor(int index, string color) => Calls.Add($"ChangePaletteColor({index},{color})");
        public void ResetBadgePalette() => Calls.Add("ResetBadgePalette()");
        public void SetExclusionEnabled(int index, bool enabled) => Calls.Add($"SetExclusionEnabled({index},{enabled})");
        public void DeleteExclusion(int index) => Calls.Add($"DeleteExclusion({index})");
        public void AddExclusion(string exePath, string processName) => Calls.Add($"AddExclusion({exePath},{processName})");
        public void RefreshExclusionManager() => Calls.Add("RefreshExclusionManager()");
    }

    private static (FakeActions Actions, ShellCommandDispatcher Dispatcher) Build()
    {
        var actions = new FakeActions();
        return (actions, new ShellCommandDispatcher(actions));
    }

    [Fact]
    public void 空命令不触发任何动作()
    {
        var (actions, dispatcher) = Build();

        dispatcher.Dispatch(null);

        Assert.Empty(actions.Calls);
    }

    [Fact]
    public void 场景命令把参数完整传下去()
    {
        var (actions, dispatcher) = Build();

        dispatcher.Dispatch(new ToggleSceneCommand(7, "detail"));
        dispatcher.Dispatch(new AppendSceneWindowCommand("s1", 0x1234));

        Assert.Equal(new[] { "ToggleScene(7,detail)", "AppendWindowToScene(s1,4660)" }, actions.Calls);
    }

    [Fact]
    public void 监控命令按类别分派()
    {
        var (actions, dispatcher) = Build();

        dispatcher.Dispatch(new SetMonitorFlagCommand(MonitorKind.Cpu, true));
        dispatcher.Dispatch(new SetMonitorIntervalCommand(5));
        dispatcher.Dispatch(new SetNetworkInterfaceCommand("eth0"));

        Assert.Equal(new[] { "SetMonitorFlag(Cpu,True)", "SetMonitorInterval(5)", "SetNetworkInterface(eth0)" }, actions.Calls);
    }

    [Fact]
    public void 无参命令也能分派()
    {
        var (actions, dispatcher) = Build();

        dispatcher.Dispatch(new OpenPanelCommand());
        dispatcher.Dispatch(new ResetPaletteCommand());

        Assert.Equal(new[] { "OpenPanel()", "ResetBadgePalette()" }, actions.Calls);
    }

    [Fact]
    public void 每条命令类型都必须有分支()
    {
        var commandTypes = typeof(ShellCommand).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(ShellCommand).IsAssignableFrom(type))
            .OrderBy(type => type.Name)
            .ToArray();
        Assert.Equal(31, commandTypes.Length);

        var (actions, dispatcher) = Build();
        foreach (var type in commandTypes)
        {
            var command = CreateWithDefaults(type);
            dispatcher.Dispatch(command);
        }

        // 缺分支会抛 InvalidOperationException；走到这里说明 31 条全覆盖。
        Assert.Equal(31, actions.Calls.Count);
    }

    /// <summary>用每个参数类型的默认值构造命令（记录类型的构造参数即可）。</summary>
    private static ShellCommand CreateWithDefaults(Type type)
    {
        var ctor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var args = ctor.GetParameters()
            .Select(parameter => parameter.ParameterType.IsValueType
                ? Activator.CreateInstance(parameter.ParameterType)
                : null)
            .ToArray();
        return (ShellCommand)ctor.Invoke(args);
    }
}
