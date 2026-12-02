---
id: docs.problems.1-20-3-scene-reclaim
title: 问题：程序重启后，单窗口模式把同场景窗口当普通窗口最小化（1.20.3）
summary: "运行时组只在内存里，重启后为空；单窗口模式把未被认领的场景成员当成普通窗口。启动时先按快照认领可见窗口，再启动单窗口判定即可。"
symptom: "重启 TaskbarDrawer 后，场景窗口仍然开着，但切换场景内窗口时其它成员被最小化；胶囊也误显示为已收起。"
cause: "StashAllService 的运行时组是内存态；TryReattach 只处理 Expanded 组，而 Expanded 由运行时成员决定，重启后形成死循环。"
detect: "重启后切换场景内两个窗口，看日志是否出现 `[single] 应用 ... 最小化=N`；正常应为 0 或没有这一行。"
avoid: "启动时先按 saved-groups.json 认领可见窗口，再启动单窗口模式；不要用「组已展开」作为启动认领的前置条件。"
recover: "SceneService.ReclaimVisibleScenes 在启动时枚举可见窗口，用 SceneReattach.Match 认回快照成员；最小化成员恢复显示时再由 TryReattach 接管。"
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
last_reviewed: 2026-12-02
related: []
---
# 问题：程序重启后，单窗口模式把同场景窗口当普通窗口最小化（1.20.3）

**TL;DR**：运行时组只在内存里，重启后为空；单窗口模式把未被认领的场景成员当成普通窗口。启动时先按快照认领可见窗口，再启动单窗口判定即可。

- 现象：场景窗口明明还开在桌面上，但重启本程序后，在场景成员之间切换时其它成员被最小化；胶囊也显示为已收起。日志能看到 `[single] 应用 ... 最小化=2 收回场景=0`。
- 根因：`StashAllService` 的运行时组是内存态，重启后为空；`SceneService.TryReattach` 只处理 `Expanded` 组，而 `Expanded` 又由运行时成员决定——重启后没有成员，窗口显示事件也不会把已经可见的旧窗口重新送进来，形成死循环。
- 解决：`SceneService.ReclaimVisibleScenes` 在启动时遍历 `saved-groups.json` 的场景快照，枚举桌面上可见窗口，用 `SceneReattach.Match` 一对一认回缺失成员，`StashAllService.Adopt` 接入运行时组；`AppShell.Initialize` 在 `_single.Start()` 之前调用。认领只接入，不移动、不隐藏。
- 预防：新增启动入口时先考虑「运行时组是内存态」；单窗口判定不能只依赖运行时组；启动认领必须早于单窗口模式启动。
- 边界：启动只认领可见窗口；已最小化的成员在恢复显示时由 `EVENT_OBJECT_SHOW` → `TryReattach` 接管。已经有运行时组的场景不在启动认领里重复处理。
- 验证：1.20.3 启动日志出现 `启动认回场景窗口` / `自动认回重新打开的程序`；在 WorkBuddy ↔ Trae 之间切换不再出现 `[single] ... 最小化`，同场景窗口保持可见；单测 223/223 通过。

- 知识点：[[K-0041]]
