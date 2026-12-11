---
id: docs.problems.1-23-6-panel-hide-side-windows
title: "问题：主面板隐藏后场景详情 / 排除管理形成孤立侧窗（1.23.6）"
summary: "1.23.0 批量收口主面板事件时误删 IsVisibleChanged 订阅；面板隐藏后不再关闭侧窗。恢复订阅并在隐藏时暂停单窗口模式、关闭场景详情与排除管理。"
symptom: "点主面板原生标题栏 ✕ / Esc 隐藏主面板后，场景详情或排除管理仍留在桌面，形成孤立侧窗。"
cause: "批量替换事件订阅时只列了 *Requested 后缀，把非后缀命名的 IsVisibleChanged 生命周期订阅一起删掉；编译无报错，只有运行时状态残留。"
detect: "打开面板 -> 打开排除管理或场景详情 -> 用原生 ✕ / Esc 隐藏面板；侧窗仍可见即复现。"
avoid: "批量替换事件订阅前，用 grep '_panel\\.' 做前后 diff；IsVisibleChanged、Closed 等生命周期订阅要在替换清单里显式列出。"
recover: "1.23.6 恢复 _panel.IsVisibleChanged 订阅；面板隐藏时 Safe('panel.hide') 暂停单窗口模式，CloseSceneEditor 与 CloseExclusionManager。"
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
source: docs/walkthrough/report-4.md
last_reviewed: 2026-12-11
related: [docs.walkthrough.report4:see-also]
---

# 1.23.6 · 主面板隐藏后孤立侧窗

## 现象

1.23.0 把主面板 21 个事件收成 `CommandRequested`。批量替换订阅时误删了 `_panel.IsVisibleChanged`。用户点原生标题栏 `✕` 或 Esc 隐藏主面板后，场景详情 / 排除管理仍然留在桌面，形成孤立侧窗；再次打开面板又可能叠出另一扇。

## 原因

原订阅属于批量替换的中间块：

```csharp
_panel.IsVisibleChanged += (_, e) => { ... CloseSceneEditor(); CloseExclusionManager(); };
```

替换区间从 `_panel.StashRequested` 到 `_panel.NetworkInterfaceChoicesProvider`，把这条非 `*Requested` 事件订阅一起吞掉。编译器不会报错，运行时也没有异常，只有 UI 状态残留。

## 解决

恢复订阅，并把动作包进 `Safe("panel.hide", ...)`：

```csharp
_panel.IsVisibleChanged += (_, e) =>
{
    if (!(bool)e.NewValue) Safe("panel.hide", () =>
    {
        _single.SuspendTemporarily(500, "收起主面板");
        CloseSceneEditor();
        CloseExclusionManager();
    });
};
```

## 预防

- 批量替换事件订阅时，先 `grep "_panel\."` 做前后 diff；不能只看 `*Requested`。
- 订阅名不是统一后缀（`IsVisibleChanged`、`Closed` 这类生命周期事件）要在替换清单里显式列出。
- 走查素材要覆盖「面板隐藏 → 侧窗关闭」这类生命周期链，不能只测点击命令。

## 相关

- `docs/walkthrough/report-4.md`
- `CHANGELOG.md` 1.23.6
