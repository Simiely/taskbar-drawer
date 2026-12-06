---
id: docs.problems.1-22-3-chip-dpi
title: 问题：高 DPI 下任务栏胶囊文字被裁剪（1.22.3）
summary: "胶囊的竖排高度常量按物理像素使用，175% 下 64 px 只有 36.6 DIP，装不下 60 DIP 的 4 行统计；改为 DIP 度量 + 任务栏真实 DPI，边界只换算一次。"
symptom: "175% 缩放、竖排任务栏：统计胶囊只有约 66×37 DIP，四行只能看到两行半；场景胶囊两行文字下半截被裁。"
cause: "VerticalStatsHeight()/VerticalChipHeight 是 DIP 语义，却被 RepositionCore 当物理 px 传给 ShowAt；WidthFor 又用 barHeight/48 反推 DPI；测试把 42/64 写成物理 px，100% 下全绿。"
detect: "枚举胶囊窗口与任务栏矩形，按 DpiOf(Shell_TrayWnd) 换算：窗口高度小于内容 DIP 高度；日志 chip anchor 里 dpi=168 scale=1.75 可直接确认。"
avoid: "内容度量统一 DIP；DPI 只取任务栏窗口的真实值，不要用任务栏厚度反推；物理/DIP 只在一个边界换算；处理 Window.DpiChanged 并重排。"
recover: "1.22.3 新增 ChipMetrics 统一 DIP 度量；布局用 DpiOf(taskbar) 换算，ShowAt 接收 scale；测试覆盖 96/120/144/168/192；本机 175% 统计条恢复为 109×112 px，4 行完整。"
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
related: ["docs.problems.1-22-4-tray-menu-cover:see-also"]
---
# 问题：高 DPI 下任务栏胶囊文字被裁剪（1.22.3）

**TL;DR**：胶囊的竖排高度常量是 DIP 语义，却被当成物理像素传给窗口；175% 下 64 px 只有 36.6 DIP，装不下 60 DIP 的 4 行统计。改成「DIP 度量 + 任务栏真实 DPI，边界只换算一次」后恢复。

- 现象：本机 Windows 11 24H2、任务栏在左侧、系统缩放 175%。统计胶囊窗口约 `66×37 DIP`（物理 `115×65 px`），四行内容只能看到约两行半；场景胶囊两行文字的下半截被裁。100% 缩放下完全正常。
- 根因不是 DPI 感知没开——manifest 已经是 PerMonitorV2。根因是单位混用：
  - `VerticalStatsHeight()` 返回 `lines*14+8`，语义是 DIP（WPF 行高 14 DIP），但 `RepositionCore` 直接当物理 px 传给 `ShowAt`；
  - `VerticalChipHeight = 42` 同样被当物理 px；
  - `WidthFor()` 用 `barHeight/48` 反推 DPI，而任务栏厚度会被小任务栏 / StartAllBack / 竖排布局改变，不是可靠代理；
  - 测试把 42 / 64 写成物理像素，100% 下全绿，所以高 DPI 必现。
- 关键数据：175% 下统计条窗口 64 px ≈ 36.6 DIP，而 4 行内容需要 `4×14 + 上下 4 = 60 DIP`；场景胶囊 42 px ≈ 24 DIP，而两行内容约 35 DIP。
- 解决（1.22.3）：
  - 新增 `TaskbarChipWindow.ChipMetrics`，字号、badge、padding、行高、竖排高度、最小宽度、gap 全部以 DIP 定义，测量与渲染共用一份；
  - `TaskbarChipLayer` 的 DPI 唯一来源改为 `NativeMethods.DpiOf(Shell_TrayWnd)`，删除 `barHeight/48`；
  - `ToPixels = Ceiling(dip × scale)`，`ShowAt` 接收同一个 scale，WPF 的 DIP 尺寸与 `SetWindowPos` 的物理尺寸不再各算一套；
  - `Window.DpiChanged` 只标记重排，不在窗口内部再写缩放变换。
- 验证：本机 175% 竖排统计条恢复为 `109×112 px`，↑ / ↓ / CPU / 内存 4 行完整；100% 仍为 64 / 42 px；单测覆盖 96 / 120 / 144 / 168 / 192 五档。
- 预防：以后新增任何胶囊内容，先在 `ChipMetrics` 里用 DIP 定义，再通过 `ToPixels` 换算；不要把「任务栏厚度」当 DPI，也不要在测试里把 DIP 常量写成物理 px。
