---
id: docs.problems.history-reattach-minimized
title: 问题：程序重开后掉出组——最小化窗口不参与认回
summary: "被收入组的程序关掉后重新打开，若窗口处于最小化，认回逻辑完全看不到它，成员就此掉出组；同时全局 SHOW 事件每个窗口只给一次机会，标题就绪前的 SHOW 被过滤后不再重试。"
symptom: "场景成员掉出组：详情窗显示「未打开」，胶囊计数少一个；被收入组的程序关掉再打开（尤其自启最小化 / 登录后最小化）后必现。日志里没有该成员的「自动认回重新打开的程序」。"
cause: "WindowEnumerator.Enumerate(includeMinimized:false) 直接跳过 IsIconic 窗口，而场景认回与 5s 巡检都传 false；另外 EVENT_OBJECT_SHOW 每个窗口只触发一次，Electron / Qt 常在标题就绪前就 SHOW，那一次被准入过滤后不会再有事件。"
detect: "把程序收入组 → 关闭 → 重新打开并保持最小化 → 打开场景详情看该成员是否仍为「未打开」；或看日志：同场景其它成员有「自动认回」，它没有。"
avoid: "认回判定不能用「可见窗口」口径——它问的是「这个程序回没回来」，不是「窗口此刻可不可见」；一次性事件也不能作为唯一触发条件。"
recover: "场景认回路径改为 includeMinimized:true（窗口位置仍在 rcNormalPosition，摆回不受影响）；5s 巡检触发条件由「钩子没装上」改为「有展开场景缺成员」，补齐后自动停。批量收纳与单窗口模式保持不看最小化窗口。"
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
source: src/TaskbarDrawer/Core/SceneService.cs
last_reviewed: 2026-12-14
related: ["docs.problems.1-14-0-reattach"]
---
# 问题：程序重开后掉出组——最小化窗口不参与认回

## 症状

被收入组的程序关掉后重新打开，成员不回组：场景详情里它一直显示「未打开」，胶囊计数少一个。
程序自启最小化、登录后最小化时必现；窗口保持正常显示时则很少遇到。

## 根因

两处叠加，任一处都足以让它认不回来：

1. **枚举口径**：`WindowEnumerator.Enumerate(includeMinimized: false)` 在读到标题之前就按 `IsIconic` 跳过窗口（`WindowEnumerator.cs`）。而场景认回（`SceneService` 默认枚举器）与 5 秒巡检都用 `false`，所以最小化窗口从未进入候选。
2. **一次性事件**：`EVENT_OBJECT_SHOW` 对每个窗口只触发一次。Electron / Qt 常在标题就绪前就 SHOW，那一次会被准入过滤（标题为空 / cloaked）挡掉，之后不会再有事件，也就再没有第二次认回机会。

## 判定证据

- 窗口探测：该窗口 `IsIconic=True`、`IsWindowVisible=True`、`cloaked=0`、类 `Chrome_WidgetWin_1`
- 日志：同一场景里微信被「自动认回」4 次、Arke 1 次，目标程序 0 次
- 启动认回清单：修复前 3 个成员，修复后 4 个（含目标程序）

## 修复

- 场景认回路径使用 `includeMinimized: true`；窗口位置仍在 `rcNormalPosition`，摆回不会错位
- 5 秒巡检触发条件改为「有展开场景缺成员」（`HasMissingMembers()`），不再依赖「钩子是否装上」，补齐后自然停
- 边界：批量收纳、单窗口模式仍保持「不看最小化窗口」，避免一次操作把用户所有最小化窗口卷进来

## 教训

- 判断「某程序是否回来」时，可见性不是必要条件；用错口径会让功能在特定使用习惯下 100% 失效
- 依赖一次性系统事件的功能，必须有可重复的对账兜底
