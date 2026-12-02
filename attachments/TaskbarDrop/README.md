# TaskbarDrop（任务栏拖放）

把文件拖到任务栏的应用图标上松手，直接用该应用打开。支持 Windows 11 原生任务栏与 StartAllBack 经典任务栏，多显示器可用。

这是 taskbar-drawer 仓库的**附件工具**，独立构建、独立发布，不参与主程序编译，也尚未接入主程序功能。拖放能力融合进 TaskbarDrawer 的待办见 [docs/handoff.md](../../docs/handoff.md)。

## 目录

- 程序源码：`*.cs`（按职责拆分：名称匹配 / 标识解析 / 快捷方式 / 进程匹配 / UWP / 启动 / 编排）
- 图标：`Assets/taskbar-drop.svg`（设计源）与 `Assets/taskbar-drop.ico`（16~256 多尺寸）
- 发布说明模板：`使用说明.template.txt`

## 构建

```powershell
dotnet build attachments/TaskbarDrop/TaskbarDrop.csproj -c Release

dotnet publish attachments/TaskbarDrop/TaskbarDrop.csproj -c Release -r win-x64 `
  --self-contained false -p:PublishSingleFile=true -o publish
```

产物是单个 `TaskbarDrop.exe`（约 245 KB，需要 .NET 8 Desktop Runtime）。

## 发布

仓库根目录执行 `tools/release.ps1` 时会一并生成 `dist/TaskbarDrop-<版本>-win-x64.zip`（exe + 使用说明 + LICENSE），并挂到同一个 Release。

## 数据与日志

绿色便携，全部写在 exe 所在目录：

- 设置：`settings.json`
- 日志：`logs\app-yyyyMMdd.log`，默认关闭，托盘菜单可开；按天滚动，保留 7 天

## 已知限制

- UWP / 商店应用只支持带执行别名的应用（如记事本、Windows 终端）；“照片”“设置”等暂不支持
- 管理员权限更高的程序可能收不到文件（UIPI）
- 程序目录需要可写，放在 `Program Files` 下时请改用便携目录
