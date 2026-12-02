/// <summary>诊断入口：--probe 枚举任务栏按钮并解析目标，不启托盘、不写注册表。</summary>
internal static class AppDiagnostics
{
    public static void Probe(Logger log)
    {
        Native.AttachConsole(Native.AttachParentProcess);

        var resolver = new AppResolver(log);
        var buttons = TaskbarModel.AllButtons(log);

        Write(log, $"探测开始：{buttons.Count} 个任务栏按钮");
        foreach (var button in buttons)
        {
            var target = resolver.Resolve(button);
            Write(log, $"{button.Name} | aid={button.AutomationId ?? "-"} -> {target?.ToString() ?? "未解析"}");
        }
        Write(log, "探测结束");
    }

    private static void Write(Logger log, string message)
    {
        log.WriteLine(message);
        try
        {
            Console.WriteLine(message);
        }
        catch
        {
            // 没有控制台时忽略
        }
    }
}
