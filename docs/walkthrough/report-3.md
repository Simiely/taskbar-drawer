---
id: docs.walkthrough.report3
title: 第 3 轮走查报告（1.21–1.22.1 拖放与设置变更面）
summary: 按 scenario-walkthrough 补齐拖放能力 C-29 与 8 条新素材；发现并修复 2 个问题（互斥单向、间隔显示不一致），其余链路通顺。
type: reference
kind: report
status: active
owner: "@simiely"
tier: normal
topics: [development]
source_type: doc
source: docs/walkthrough/scenarios.md
last_reviewed: 2026-12-02
related: []
---
# 第 3 轮走查报告（1.21–1.22.1 拖放与设置变更面）

## 总体结论

本轮按变更影响（1.21–1.22.1 新增拖放、面板 2×2、设置失败可见）补 8 条素材 S-25…S-32，逐条读代码模拟执行。**2 个问题**：1 个功能承诺不成立（🟡，已修）、1 个显示不一致（⚪，已修）；其余链路通顺。构建 0/0，单测 **285/285**。

## 问题清单

| 编号 | 级别 | 问题 | 位置 | 受影响链路 | 风险分(L×I) | 影响 |
| --- | --- | --- | --- | --- | --- | --- |
| W-01 | 🟡 真缺陷 | 内置拖放与独立版 TaskbarDrop 的互斥是单向的：只挡住「独立版先启动」；内置先启动时独立版后启动，两套覆盖层会重复处理同一次 Drop | `Core/Drop/DropBridge.cs:41`（Start）/ 原 `StandaloneRunning` | S-28 | 2×4=8 | 拖一个文件启动两次目标程序 |
| W-02 | ⚪ 极低 | 配置被手改成非档位值（3 / 10 秒）时，面板「刷新间隔」显示 1 秒，但服务实际按 3 / 10 秒刷新 | `UI/MainPanelWindow.cs:704`（SetMonitor） | S-31 | 1×2=2 | 显示与实际不一致，容易误判监控卡住 |

## 修复

- **W-01**：`DropBridge` 改为创建并持有 `Local\TaskbarDrop.SingleInstance`（`initiallyOwned=false`，只保活句柄）。独立版先跑 → `created=false`，内置不启动；内置先跑 → 独立版后启动时 `createdNew=false`，按它自己的单实例逻辑退出；`Stop()` 释放。详见 [问题记录](../问题记录/1-22-2-drop-mutex.md)。
- **W-02**：`SetMonitor` 改用 `MonitorIntervalRules.Normalize` 存显示值，摘要显示真实秒数；下一击按 `Next(3)=1` 回到第一档。

## 覆盖矩阵结论

新增「拖放打开(C-29)」行：正常 S-25、边界 S-26、状态推进 S-28、故障注入 S-27/S-29；空态 / 并发 / 离线 / 误操作不适用（本地 OLE 拖放，必须落在按钮上，无多端与角色）。原有 20 行无新增空白列。

## 走查验证的良好点

- 拖放落点用 `DragEventArgs.X/Y`（屏幕坐标，微软文档已确认）；`HandleDrop` 先 `SetArmed(false)` 恢复穿透再命中测试，避免 `FromPoint` 命中覆盖层自己（`DropBridge.cs:193`）。
- 覆盖层在任意左键拖动时武装、松手复位；日志可区分 `drag detected` / `button up` / `drop`，问题可回溯。
- 面板四个开关都有外部同步 `Set*`（`MainPanelWindow.SetAutoStart/SetTaskbarDrop/SetSingleWindow/SetMonitor`），事件处理失败会回写真实状态，不会出现开关假开。
- 自启写失败回滚并提示；设置损坏备份 `.corrupt` + 启动 Toast；保存失败当场提示（1.22.1 Wave A）。
- 竖排任务栏胶囊锚点日志 `chip anchor` 与 `vertical=True` 基线已固化，本轮几何重构前后一致。

## 未覆盖与风险

- 高 DPI（本机两台均 100%）：走查①已记录，暂不阻塞。
- 网卡长时间断开 / 重连、排除管理「添加已打开窗口」全链、自启 / 热键 / 提权人工项：仍待实机抽检。
- 拖放解析链（UIA / MSAA / UWP 执行别名）本轮只做代码走查；1.22.0 记事本实机通过，本轮未重复拖放。
- 实机需复核「先内置、后独立版」顺序：当前机器只有内置版；互斥语义已用两个独立进程验证（同名对象存在时 `created=false`，释放后 `created=true`），装有独立版的环境再补一次端到端拖放。

## 结论三问

1. 链路逻辑通顺吗？通顺。拖放「检测 → 命中 → 解析 → 启动」单点归属清楚，失败分支都有日志与可见提示。
2. 是补丁叠补丁吗？不是。互斥修复是替换原探测逻辑，没有再加一层旁路判断。
3. 会无法操作 / 出 bug 吗？W-01 已修；W-02 只影响手改配置的显示。其余链路未见新的无法操作点。
