---
id: docs.walkthrough.report4
title: 第 4 轮走查报告（1.23.0–1.23.5 变更面）
summary: 按 scenario-walkthrough 补齐 1.23.x 命令路由、原生窗口壳层、同应用簇、标识尺寸、监控后台化能力；发现并修复 1 个真实回归（面板隐藏后孤立侧窗），其余链路通顺。
type: reference
kind: report
status: active
owner: "@simiely"
tier: normal
topics: [development]
source_type: doc
source: docs/walkthrough/scenarios.md
last_reviewed: 2026-12-11
related: [docs.walkthrough.scenarios:depends-on, docs.walkthrough.capabilities:depends-on, docs.problems.1-23-6-panel-hide-side-windows:see-also]
---
# 第 4 轮走查报告（1.23.0–1.23.5 变更面）

## 总体结论

本轮按变更影响补 10 条素材 S-33…S-42，覆盖命令路由、原生窗口壳层、同应用簇、标识尺寸、监控后台化与日志。**1 个问题**：1 个真实回归（🟡，已修）。其余链路通顺；构建 0/0，单测 **317/317**。

## 问题清单

| 编号 | 级别 | 问题 | 位置 | 受影响链路 | 风险分(L×I) | 影响 |
| --- | --- | --- | --- | --- | --- | --- |
| W-03 | 🟡 真缺陷 | 1.23.0 收口主面板事件时误删 `_panel.IsVisibleChanged` 订阅；原生 `✕` / Esc 隐藏主面板后，场景详情和排除管理不再跟随关闭，形成孤立侧窗 | `AppShell.Wiring.cs`（原 1.22.4 `IsVisibleChanged`；1.23.6 已恢复） | S-34 | 4×4=16 | 桌面留侧窗；再次打开面板可能叠出另一扇 |

## 修复

- 恢复 `_panel.IsVisibleChanged` 订阅；面板隐藏时 `Safe("panel.hide")` 暂停单窗口模式，再 `CloseSceneEditor()`、`CloseExclusionManager()`。
- 版本升到 **1.23.6**；问题记录见 [`1-23-6-panel-hide-side-windows.md`](../问题记录/1-23-6-panel-hide-side-windows.md)。
- 部署：实例 PID 37136，启动日志确认 `1.23.6 · 12-11 13:26`；备份 `TaskbarDrawer.exe.bak-20261211-1325`；SHA256 `355C31DCCFFDD18E130F55473CA36EC040A4C23B53E8F92D8AAB3C4D7285ADAF`。

## 走查验证记录

| S-ID | 结论 | 关键证据 |
| --- | --- | --- |
| S-33 | 通 | `MainPanelWindow` 用原生标题栏；`SetVersion(ShortVersion)`；`BuildScenes()` 在场景标题右侧放 10.5px「说明」 |
| S-34 | 修复后通 | 主面板隐藏先 `Hide()`；恢复的 `IsVisibleChanged` 关闭详情 / 排除管理；`OpenSceneEditor` / `OpenExclusionManager` 仍互斥并挂 Owner |
| S-35 | 通 | 详情 / 排除管理各发一个 `CommandRequested`；`AppShell.Router.ExecuteCommand` 映射 `Remove/Append/Rename/Delete/Exclusion` 等命令 |
| S-36 | 通 | `ProcessSceneLink.SameApplication` 判定同 pid / 父子祖孙 / 同 exe；排除 `explorer.exe` 与通用宿主；`SingleWindowMode` 在最小化前保留同应用簇 |
| S-37 | 通 | `SceneIconMetrics.OverlayBadgeScale` 10%–100% → 55%–95%；`SceneIconPainter.CreateBadge` 使用该比例；主面板已无程序图标滑块 |
| S-38 | 通 | `SceneEditorWindow.SetTaskbarCombined(TaskbarOverlay.IsCombined)`；合并任务栏禁用位置行并加 tooltip |
| S-39 | 通 | `SystemMetricsService.RunAsync` 后台轮询；`AppShell.Wiring` 只把快照 `BeginInvoke` 回 UI；`Poll()` 异常按分钟限流日志 |
| S-40 | 通 | `Diagnostics` 有 `unhandled` / `dispatcher` / `unobserved` 三通道；`AppShell.Exit` 写 `[app] 正常退出`；队列有界、批量落盘 |
| S-41 | 通 | 帮助示意图已去旧标题 / `✕` / 拖动条 / 圆角外框；`DrawingCache` 冻结 `DrawingImage`，第二次打开复用 |
| S-42 | 通 | `_status` 初始 `Collapsed`；`ShowStatus()` 有文案显示、空文案收起，底部不再固定占位 |

## 覆盖矩阵结论

新增 6 个模块行无整行空白；命令路由 / 窗口壳层覆盖状态推进与故障注入；同应用簇覆盖状态推进；标识尺寸覆盖边界。权限、并发、离线列仍由既有能力承担：本工具无多角色；后台任务并发由 S-39 覆盖；网卡离线链路继续用 S-20。本轮新增 L4+ 共 5 条（S-34 / S-35 / S-36 / S-38 / S-39）。

## 走查验证的良好点

- 命令路由是编译期 record，不是字符串事件总线；新增命令要在 record、router、服务三处出现，语义可审计。
- `MainPanelWindow` 的底部状态从“固定占位”改成“按内容展开”，避免了 1.23.5 后常见的空块残留。
- 单窗口模式的同应用簇判定先看同 pid / 父子祖孙，再看同 exe，且显式排除 `explorer.exe`、`python`、`node`、`electron`，误伤面明显小。
- 监控采样离开 UI 线程后，UI 只消费快照；日志按分钟限流，不会因为计数器异常刷爆日志。
- `HelpWindow` 缓存的是冻结后的 `DrawingImage`，UI 元素（文本层）仍按窗口重建，避免跨窗口共享控件。

## 结论三问

1. **链路逻辑通顺吗？** 除 W-03 外通顺。主面板、详情、排除管理都有单一命令入口；面板隐藏、侧窗互斥、Owner 生命周期一致。
2. **是补丁叠补丁吗？** 不是。W-03 是恢复被误删的生命周期订阅，不是再加旁路；同应用簇只加在“最小化前判定”，不侵入场景归组。
3. **会无法操作 / 出 bug 吗？** W-03 已修。剩余风险集中在未实机覆盖的任务栏「从不合并」切换、长时间监控 / 日志压力、以及 24h 长稳；这些已在总计划里列为后续矩阵。

## 建议处理

- 本机回归 S-34：面板开 → 排除管理开 → 原生 `✕` 关面板 → 两扇侧窗应同时消失。
- 实机抽检 S-36：飞书主窗口 / 内容窗口来回切换，确认不再互相最小化。
- 继续执行 24h 长稳与双屏异构 DPI、竖排、Explorer 重启、睡眠唤醒矩阵。
