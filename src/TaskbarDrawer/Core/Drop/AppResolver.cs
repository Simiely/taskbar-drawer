#nullable enable
namespace TaskbarDrawer.Core.Drop;

/// <summary>把任务栏按钮解析成可启动目标：AutomationId → 固定快捷方式 → 运行中进程。</summary>
internal sealed class AppResolver
{
    private static readonly TimeSpan PositiveTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan NegativeTtl = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan NameIdTtl = TimeSpan.FromSeconds(30);

    private readonly DropLog log;
    private readonly Func<DropLog, IReadOnlyList<ButtonHit>>? allButtons;
    private readonly AutomationIdResolver automationIds;
    private readonly ShortcutResolver shortcuts;
    private readonly AppsFolderResolver apps;
    private readonly ProcessResolver processes;

    private readonly Dictionary<string, (LaunchTarget? Target, DateTime At)> cache = new();
    private readonly object gate = new();
    private (string Name, string? Id, DateTime At)? nameId;

    /// <param name="allButtons">
    /// 「列出所有任务栏按钮」由 Platform 层用 UI Automation 提供，这里只声明需要什么。
    /// 抽成委托是为了不让 Core 反向依赖 Platform——这是本层唯一的平台能力依赖。
    /// </param>
    public AppResolver(DropLog log, Func<DropLog, IReadOnlyList<ButtonHit>>? allButtons = null)
    {
        this.log = log;
        this.allButtons = allButtons;
        automationIds = new AutomationIdResolver(log);
        shortcuts = new ShortcutResolver(log);
        apps = new AppsFolderResolver(log);
        processes = new ProcessResolver(log);
    }

    public LaunchTarget? Resolve(ButtonHit hit)
    {
        var name = ButtonName.Clean(hit.Name);
        var key = string.IsNullOrWhiteSpace(hit.AutomationId)
            ? "name:" + name
            : "aid:" + hit.AutomationId.Trim();

        lock (gate)
        {
            if (cache.TryGetValue(key, out var cached))
            {
                var ttl = cached.Target != null ? PositiveTtl : NegativeTtl;
                if (DateTime.UtcNow - cached.At < ttl) return cached.Target;
            }
        }

        var target = ResolveUncached(hit, name);
        lock (gate) cache[key] = (target, DateTime.UtcNow);
        return target;
    }

    private LaunchTarget? ResolveUncached(ButtonHit hit, string name)
    {
        var automationId = hit.AutomationId;
        if (string.IsNullOrWhiteSpace(automationId) && name.Length > 0)
        {
            automationId = FindAutomationIdByName(name);
            if (automationId != null) log.WriteLine($"按钮无 AutomationId，按名称回查 -> {automationId}");
        }

        var target = automationIds.Resolve(automationId);
        if (target != null) return target;

        // 有标识但不是 Appid:（开始、托盘图标等外壳按钮）：不做名称模糊兜底
        if (!string.IsNullOrWhiteSpace(automationId) && !AutomationIdResolver.IsAppId(automationId))
            return null;

        if (ButtonName.IsShellLabel(name)) return null;

        target = shortcuts.Resolve(name) ?? apps.Resolve(name) ?? processes.Resolve(name);
        if (target == null) log.WriteLine($"未找到 '{name}' 的可启动目标");
        return target;
    }

    /// <summary>经典任务栏的部分按钮没有 AutomationId，按名称在全量按钮里回查一次并短暂缓存。</summary>
    private string? FindAutomationIdByName(string name)
    {
        lock (gate)
        {
            if (nameId is { } cached && cached.Name == name && DateTime.UtcNow - cached.At < NameIdTtl)
                return cached.Id;
        }

        string? found = null;
        var buttons = allButtons?.Invoke(log);
        if (buttons != null)
        {
            foreach (var button in buttons)
            {
                if (!AutomationIdResolver.IsAppId(button.AutomationId)) continue;
                if (ButtonName.Clean(button.Name) != name) continue;
                found = button.AutomationId;
                break;
            }
        }

        lock (gate) nameId = (name, found, DateTime.UtcNow);
        return found;
    }
}