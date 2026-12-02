---
id: docs.problems.1-20-1-network-menu-rebuild
title: 问题：网卡菜单每秒重建按钮，点击丢失、悬停闪烁（1.20.1）
summary: "菜单打开后每秒刷新各网卡速度；最初每次都重建整行 Button，鼠标按下到抬起之间控件被替换，Click 不触发。改为打开时建一次行，刷新只改右侧 TextBlock。"
symptom: "网卡菜单里点某块网卡偶尔没反应，需要点两次；鼠标悬停时行会闪烁。"
cause: "BuildNetworkInterfaceMenu 每秒清空并重建 Button 行；WPF 的 Click 需要同一个控件收到 MouseDown / MouseUp，控件被替换后 Up 落在新控件上，Click 不触发。"
detect: "打开网卡菜单停留 3 秒再点某块网卡；UIA Invoke 不受影响，不能只靠自动化点击验证。"
avoid: "高频刷新只更新文本 / 数值，不重建交互控件；只有菜单项集合变化时才重建结构。"
recover: "1.20.1 拆成打开时 BuildNetworkInterfaceMenu 一次 + 每秒 UpdateNetworkSpeeds 只改 TextBlock.Text；菜单行不再随刷新替换。"
applies_to: ["docs.architecture"]
severity: medium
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
# 问题：网卡菜单每秒重建按钮，点击丢失、悬停闪烁（1.20.1）

**TL;DR**：菜单打开后每秒刷新各网卡速度；最初每次都重建整行 Button，鼠标按下到抬起之间控件被替换，Click 不触发。改为打开时建一次行，刷新只改右侧 TextBlock。

- 现象：网卡菜单里点某块网卡偶尔没反应，需要点两次；鼠标悬停时行会闪烁。用 UIA `Invoke` 或脚本点击往往正常，所以自动化容易漏掉。
- 根因：1.20.0 的 `BuildNetworkInterfaceMenu` 每秒重建整行 `Button`。WPF 的 `Click` 需要同一个控件收到 `MouseDown` 和 `MouseUp`；鼠标按下后行被替换，抬起落在新控件上，`Click` 不触发。
- 解决：1.20.1 拆成「打开菜单时 `BuildNetworkInterfaceMenu` 建一次结构」+「每秒 `UpdateNetworkSpeeds` 只改右侧 `TextBlock.Text`」。菜单项集合变化（打开面板 / 网卡增减）才重建。
- 预防：高频刷新只更新文本 / 数值，不重建交互控件；需要按秒刷新的菜单、列表都按这个模式写。
- 边界：UIA `Invoke` 不经过真实鼠标按下 / 抬起，不能作为点击可靠性的唯一验证；实机至少停留 3 秒后再点一次。
- 验证：1.20.1 实机打开菜单停留 3 秒，仍能正常选中「以太网」；当前回归单测 223/223 通过。
