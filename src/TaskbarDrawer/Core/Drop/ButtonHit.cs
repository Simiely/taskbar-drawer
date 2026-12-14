#nullable enable
using System.Drawing;

namespace TaskbarDrawer.Core.Drop;

/// <summary>
/// 任务栏按钮的只读快照：名称 + 自动化标识 + 屏幕矩形。
/// 这是业务侧的 DTO（解析器只认它），生产它的 UI Automation 代码在 Platform 层——
/// 放到这里是为了让 Core 不必反过来依赖 Platform。
/// </summary>
internal sealed record ButtonHit(string Name, string? AutomationId, Rectangle Rect);
