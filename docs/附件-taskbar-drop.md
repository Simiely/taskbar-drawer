---
id: docs.taskbar-drop
title: 附件：TaskbarDrop（任务栏拖放）
summary: 仓库附属工具：把文件拖到任务栏图标上用对应应用打开，含源码位置、构建发布、数据与边界。
type: reference
kind: note
status: active
owner: "@simiely"
tier: normal
topics: [development]
source_type: code
source: attachments/TaskbarDrop/README.md
last_reviewed: 2026-12-02
related: []
---
# 附件：TaskbarDrop（任务栏拖放）

把文件拖到任务栏的应用图标上松手，直接用该应用打开。支持 Windows 11 原生任务栏、StartAllBack 经典任务栏与多显示器。

> 1.22.0 起，拖放打开已并入主程序（主面板「拖放打开」，默认开）；本附件保留为独立小工具与历史版本。

## 为什么作为附件

TaskbarDrop 与主程序共用“任务栏按钮识别”这套场景，但入口与生命周期完全不同：它是独立常驻的小工具，不参与主程序编译，也不写主程序的 `settings.json` / `saved-groups.json`。因此随仓库一起维护、单独发布，不单独建库；等拖放能力正式并入 TaskbarDrawer 后，这里只保留历史版本。

## 目录与构建

源码在 [attachments/TaskbarDrop](../attachments/TaskbarDrop/README.md)，按职责拆分：名称匹配、AutomationId 解析、快捷方式、进程匹配、UWP 执行别名、启动与编排。

```powershell
dotnet build attachments/TaskbarDrop/TaskbarDrop.csproj -c Release
dotnet publish attachments/TaskbarDrop/TaskbarDrop.csproj -c Release -r win-x64 `
  --self-contained false -p:PublishSingleFile=true -o publish
```

`tools/release.ps1` 会额外产出 `dist/TaskbarDrop-<版本>-win-x64.zip`，与主程序包一起挂到同一个 Release。

## 数据与日志

绿色便携：`settings.json` 与 `logs\app-yyyyMMdd.log` 都在 exe 旁边。日志默认关闭，托盘菜单可开；按天滚动，保留 7 天。

## 边界

- UWP / 商店应用只支持带执行别名的应用（如记事本、Windows 终端），“照片”“设置”等暂不支持
- 管理员权限更高的程序可能收不到文件（UIPI）
- 程序目录需要可写；放在 `Program Files` 下时按不可写处理

## 与主程序的关系

1.22.0 起拖放能力已并入主程序：入口在主面板「拖放打开」，与主程序共用任务栏识别、日志和生命周期；竖排经典任务栏通过 MSAA 补按钮，再按 `shell:AppsFolder` → 执行别名解析。两者互斥：独立版运行时主程序内置拖放不启动。

附件仍保留独立构建与发布，供只需要小工具的场景使用；融合实现见 [交接](handoff.md)。
