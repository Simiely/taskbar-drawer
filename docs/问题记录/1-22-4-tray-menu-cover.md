---
id: docs.problems.1-22-4-tray-menu-cover
title: 问题：统计条盖住托盘程序右键菜单（1.22.4）
summary: "统计条是 topmost，且 120ms 守卫、每秒文字刷新、每 2s 周期都会无条件 Raise；托盘菜单打开后 1–2 秒内必被重新盖住。改为菜单/弹层期间胶囊整体隐藏，关闭后恢复。"
symptom: "右键微信托盘图标或任务栏时钟，CPU/内存统计条压在菜单上方；菜单保持打开时尤其明显。"
cause: "三处 _stats?.Raise() 无条件执行；CountBuriedChips 只判断任务栏遮挡；WS_EX_TRANSPARENT 只解决点击穿透，不解决视觉覆盖。"
detect: "打开托盘菜单并保持 >2s；窗口枚举可见统计条 109×112 px 位于菜单矩形之上；日志 chip anchor 缺菜单抑制标志。"
avoid: "胶囊不能和菜单抢 topmost；菜单/弹层存在期间主动隐藏，不要只降 z 序（guard 会抬回来）；检测用 MENUPOPUP + CAPTURESTART/END，按任务栏矩形/光标过滤；所有 Raise 走单一闸门。"
recover: "1.22.4 新增 Core/TrayPopupWatcher：句柄引用计数 + 150ms 去抖 + 2s 探针兜底；_menuSuppressed 合并进 hideAll；统计条三条 Raise 统一走 RaiseStatsIfAllowed，抑制期间 TryRaiseIfBuried 直接返回；实测微信 Qt 菜单/经典 #32768 菜单隐藏与恢复，6s 长开拦截 6 次抬升。"
applies_to: ["docs.architecture"]
severity: high
type: explanation
kind: pitfall
status: resolved
owner: "@simiely"
tier: normal
confidence: high
topics: [development]
source_type: doc
source: DEVELOPMENT.md
last_reviewed: 2026-12-06
related: ["docs.problems.1-7-1-chip-zorder:see-also"]
---
# 问题：统计条盖住托盘程序右键菜单（1.22.4）

**TL;DR**：统计条是鼠标穿透的 topmost 窗，且有三条无条件 Raise 路径；托盘菜单打开后 1–2 秒内会被重新抬到菜单上面。正确做法不是继续抢 z 序，而是菜单/弹层存在期间让胶囊整体退出。

- 现象：右键微信托盘图标，或右键任务栏时钟打开经典菜单，CPU / 内存统计条会压在菜单上方，菜单项被遮住。菜单保持打开超过 1–2 秒必现；菜单快速点完则不一定看到。
- 根因：
  - `GuardTick` 在前台变化后的 120ms 守卫里执行 `_stats?.Raise()`；
  - `SetStats` 在统计文字每秒变化时执行 `_stats?.Raise()`；
  - `RepositionCore` 的 unchanged 分支每 2s 执行 `_stats?.Raise()`；
  - `CountBuriedChips` 只判断任务栏有没有压住胶囊，明确不处理开始菜单 / 通知中心 / 托盘菜单；
  - `WS_EX_TRANSPARENT` 只让鼠标点击穿透，不阻止窗口在视觉上盖住菜单。
- 检测：打开托盘菜单并保持 >2s；枚举可见窗口能看到 `109×112 px` 的统计条仍在菜单矩形之上。日志 `chip anchor` 只有 `hideAll=False`，没有菜单抑制标志。
- 解决（1.22.4）：
  - 新增 `Core/TrayPopupWatcher`，只订阅低事件量的 `EVENT_SYSTEM_MENUPOPUPSTART/END` 与 `CAPTURESTART/END`；不装全局 SHOW/HIDE 或鼠标钩子。
  - 过滤条件：非本进程、可见、顶层、根窗口不是任务栏，且「弹窗矩形碰到任务栏」或「右键时光标在任务栏上」；捕获事件额外要求弹窗类窗口，避免把普通窗口拖拽误判成菜单。
  - 句柄引用计数处理嵌套子菜单；关闭后 150ms 去抖恢复，2s 体检清理失效句柄，防止 END 漏事件导致永久隐藏。
  - `TaskbarChipLayer` 用 `_menuSuppressed` 合并进 `hideAll`，菜单出现时立即 `HideChipsNow()`；统计条三条 Raise 统一走 `RaiseStatsIfAllowed`，抑制期间 `TryRaiseIfBuried` 直接返回。
- 验证：
  - 微信 Qt 菜单（`Qt51514QWindowPopupSaveBits`，通过 CAPTURESTART 命中）打开后统计条立即隐藏；保持 6s 期间拦截 6 次统计条抬升，未被 1s / 2s 路径盖回来；Esc 后约 150ms 恢复原位置。
  - 任务栏时钟经典 `#32768` 菜单通过 MENUPOPUPSTART 命中，同样隐藏 / 恢复。
  - 桌面中间右键不触发隐藏，无误判；单测 311/311。
- 预防：胶囊和系统菜单不能争 topmost。任何新增的「保持胶囊可见」逻辑都必须经过 `RaiseStatsIfAllowed` 闸门；菜单/弹层检测只加低事件量钩子，遇到漏判先补窗口类名规则，不要退回全局 SHOW/HIDE。
- 已知边界：极端自定义菜单如果既不触发菜单事件、也不抓鼠标，仍可能漏判；END 漏事件时最坏约 2s 恢复。菜单打开期间统计条与场景胶囊整体隐藏，属于有意取舍。
