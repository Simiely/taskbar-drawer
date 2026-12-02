---
id: docs.problems.1-22-2-drop-mutex
title: 问题：内置拖放与独立版互斥单向，两套覆盖层重复处理同一次拖放（1.22.2）
summary: "内置版只在启动时探测独立版的互斥体；独立版后启动时不做反向检查，同一次 Drop 会被两边各启动一次。改为内置版持有同名互斥体，独立版后启动看到 createdNew=false 自行退出。"
symptom: "先启动 TaskbarDrawer（内置拖放开着），再手动启动独立版 TaskbarDrop，把文件拖到任务栏图标上会打开两份（或两个窗口）。"
cause: "互斥只写在 DropBridge.Start：用 Mutex.TryOpenExisting 查独立版；独立版只创建自己的 Local\\TaskbarDrop.SingleInstance，不知道内置版在跑。"
detect: "两个进程同时运行时拖一次文件；内置版日志出现「落点按钮 / 已启动」，独立版日志也出现一次；只测「先独立版、后内置版」的顺序发现不了。"
avoid: "跨进程互斥要有一方持有内核对象、另一方创建同名对象；只做「启动时探测」不算互斥，必须覆盖后启动的一方。"
recover: "1.22.2 内置版 DropBridge 改为创建并持有 Local\\TaskbarDrop.SingleInstance（initiallyOwned=false，只保活句柄）；独立版后启动时 createdNew=false 直接退出；Stop 时释放句柄。"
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
# 问题：内置拖放与独立版互斥单向（1.22.2）

**TL;DR**：内置版只在启动时探测独立版的互斥体；独立版后启动时不反向检查，同一次拖放会被两套覆盖层各处理一次。改为内置版持有同名互斥体，独立版后启动时自行退出。

- 现象：先开 TaskbarDrawer（内置拖放默认开），再手动启动独立版 TaskbarDrop，拖一个文件到任务栏图标上，目标程序被启动两次（或出现两个窗口）。
- 根因：`DropBridge.Start` 用 `Mutex.TryOpenExisting` 判断独立版是否在跑；独立版 `TaskbarDrop.exe` 只创建自己的 `Local\TaskbarDrop.SingleInstance`，不知道内置版是否已经占着。启动顺序决定谁被挡住，反过来的顺序两边都会处理 Drop。
- 解决：1.22.2 把探测改成「创建并持有同名互斥体」——`new Mutex(false, "Local\\TaskbarDrop.SingleInstance", out created)`，`created=false` 说明独立版在跑；`created=true` 则保持句柄存活，独立版之后启动时 `createdNew=false`，按它自己的单实例逻辑直接退出。`Stop()` 释放句柄。
- 预防：跨进程互斥必须由常驻的一方持有内核对象；「启动时 TryOpenExisting 探测」只覆盖一种启动顺序。
- 验证：代码审查 + `dotnet test` 285/285；互斥语义已用两个独立进程验证（同名对象存在时 `created=false`，释放后 `created=true`），装有独立版 TaskbarDrop 的环境再补一次「先内置、后独立」的端到端拖放。
