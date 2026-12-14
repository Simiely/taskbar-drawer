# AGENTS.md · 项目规则

> 📌 **文档基线**：2026-12-14 · `f78eed2`（1.25.9：场景认回修复 + 更新弹窗 + 启动优化 + 路由/恢复可测化）← 前序：b66f922
> **更新文档 / 代码后，请更新此行**（日期 + 新 commit hash），并在 CHANGELOG 追加版本。

> 生成文件，勿手改。改规则请改 `schema/agents.template.md`，再运行 `python tools/repo-kit/generate.py --root . --write`。

只写代码里看不出来的信息。

## 技术栈

- .NET 8（`net8.0-windows`）/ C# 12 / x64 / WPF 纯代码 UI（无 XAML）
- WinForms 仅用于托盘 `NotifyIcon`；csproj 移除了 `System.Windows.Forms`、`System.Drawing` 的隐式 using，避免与 WPF 类型撞名（文件里用 `using Forms = System.Windows.Forms;`）
- 单文件、框架依赖发布（`--self-contained false`），依赖 .NET 8 Desktop Runtime
- 附件 `attachments/TaskbarDrop`：WinForms + UIAutomationClient 的独立小工具（`net8.0-windows`），不参与主程序编译，随 Release 单独发布 zip；拖放能力已并入主程序（1.22.0 内置覆盖层），独立版保留为可选小工具
- `app.manifest`：`asInvoker` + PerMonitorV2

## 关键坑（前 5 条必读，全文见 [docs/design/pitfalls.md](docs/design/pitfalls.md)）

1. **#1 任务栏 topmost 与 z 序**：胶囊是贴 `Shell_TrayWnd` 的 topmost 小窗，会被任务栏顶下去；被压住只 `SetWindowPos(HWND_TOPMOST, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE)` 抬 z 序，几何变了才全量重排。驱动必须是事件（前台 + Explorer 位置）+ 120 ms 守卫，纯轮询会让遮挡持续一个周期。**托盘菜单/弹层打开期间禁止抬升**：统计条三条 Raise（120 ms / 每秒 / 2 s）统一走 `RaiseStatsIfAllowed`，`TrayPopupWatcher` 命中时胶囊整体隐藏；只降 z 序会被守卫抬回来（1.22.4）。
2. **#6 多屏按屏隔离，fail-closed**：所有收纳 / 展开 / 单窗口入口的显示器参数必填；屏幕未知时直接提示返回，不能当成「所有屏」。归屏统一 `DisplayRules.BelongsTo`，场景归属用 `StashGroup.Screen`，不按可见成员实测。
3. **#11 弹窗不是窗口，按窗口簇处理**：owner 非 0、工具窗、`WS_EX_APPWINDOW` 的语义在 `WindowEnumerator.ExclusionReason()` 一处判定；准入只看 `GA_ROOTOWNER`，收纳时同簇弹窗要一起藏，否则留孤儿对话框。
4. **#21 同应用辅助窗口不触发单窗口**：微信图片查看器、飞书媒体中心这类同 pid / 兄弟进程窗口不是场景成员；父链到 shell 必须截断，辅助窗口打开时宿主窗口也不能最小化；排除列表只对「不属于场景」的窗口生效。
5. **#25 场景重启要认领**：运行时组只在内存，启动时必须按 `saved-groups.json` 认领桌面已开窗口，否则单窗口模式会把同场景窗口当外人、胶囊误显示已收起。

其余 20 条（原编号，全文见上页）：2 关闭只按句柄 · 3 收起是 `SW_HIDE` 不是最小化 · 4 运行时组只是运行态 · 5 外围状态兜底（热键 / recovery / 提权重启） · 7 窗口落点兜底 · 8 恢复按「最像的窗口」配对 · 9 诊断日志 · 10 场景回到屏幕要收尾 · 12 可点控件必须是真 `Button` · 13 事件驱动但没事件的不硬塞 · 14 窗口身份不用标题 · 15 状态机不直接调 Win32 · 16 版本号单一源 · 17 弹窗成前台不收场景 · 18 本程序弹窗时暂停单窗口 · 19 移除窗口要两侧一起摘 · 20 重开是新句柄要认领 · 22 网速只统计一块网卡 · 23 托盘图标固定 · 24 竖排胶囊 / 监控定稿（尺寸统一 DIP，DPI 取任务栏窗口，1.22.3）

## 约定

- UI 文案、注释、提交说明都用中文
- 面向用户的名词只有两个：**场景**（一组窗口 + 保存的位置，运行态与快照共用一枚带彩色圆点的胶囊）、**单窗口模式**（每个场景算一个窗口）。不要再出现「编组 / 分组」
- 版本号在 `TaskbarDrawer.csproj` 手动 bump，`InformationalVersion` 自动拼构建时间；托盘菜单与启动 toast 都要显示它
- 所有用户入口（托盘 / 面板 / 胶囊 / 热键）都过 `AppShell.Safe()` 做局部异常隔离；只有退出路径不包
- 新增文件按 `Core`（不引用 WPF 控件）/ `UI`（WPF）/ `Interop`（P/Invoke）分层，命名空间与目录一致
- `AppShell` 是同一个 `partial class` 的三片，按「谁改什么」切：`AppShell.cs` 组合根与生命周期（**装配顺序即依赖**，见 DEVELOPMENT 2.1b）、`AppShell.Commands.cs` 命令实现（只走 `SceneService` / `StashAllService` / `WorkspaceService`，不碰控件）、`AppShell.Wiring.cs` 入口接线与窗口管理。新增一个入口 = Wiring 里接一条线 + Commands 里写命令，不要把命令写回组合根
- 界面颜色只从 `UI/Theme` 取，通用控件工厂用 `UI/Ui`；窗口里不再各自定义画刷或 `Frozen`
- 跨层事件订阅一律在订阅处包 `Safe(scope, ...)`：`Changed` 是同步广播，UI 异常不能冒进业务调用栈
- 主面板隐藏时不建 UI：`SetScenes` 只记数据，`ShowPanel` 里 `FlushSurface()` 一次补齐
- 胶囊左键语义固定写在默认规则里（运行中的场景 = 收起 / 展开切换，已关闭 = 还原）；右键菜单见 README

## 入口规则（固定，界面不可编辑）

- 入口固定两个：`Hotkey` / `SceneChip`，代码写死、界面不可增删。托盘菜单与主面板按钮仍是直接命令，不走规则——给它们套一层只有坏处
- 规则是**树**不是图：`RuleStep` 用 `Then` / `Else` 表达分支，顺序就是 `List<RuleStep>`。所以不可能成环，也不需要环检测
- 默认手感：热键三段式（新建场景 → 全收起 → 展开最近的场景）；场景胶囊 = 运行中切换、已关闭则还原。想改手感就改 `RuleSet.CreateDefault()`
- 条件的 `OnlyTriggers` 必须和「事实在哪里算」一致：`hasUntracked` / `hasExpandedScene` 只在热键入口算过，放进胶囊流不会报错，但条件永远为 false
- 条件在执行前一次性算成 `RuleFacts`，执行过程中不再反复问系统（一次点击只枚举一次窗口）
- 新增一种卡片动两处：`RuleCatalog.All` 加定义 + `AppShell.CreateRuleRunner` 绑处理函数
- 运行期护栏：`RuleRunner.MaxSteps = 64`、`MaxDepth = 8`、逐卡 try/catch——一张卡失败只丢这一步
- 没有配置文件：规则只存在于 `RuleSet.CreateDefault()`，改手感必须改代码重新编译。不要再引入 `rules.json`、配置迁移或清洗逻辑

## 常用命令

```powershell
dotnet build src/TaskbarDrawer/TaskbarDrawer.csproj -c Release

dotnet test tests/TaskbarDrawer.Tests/TaskbarDrawer.Tests.csproj -c Release

dotnet publish src/TaskbarDrawer/TaskbarDrawer.csproj -c Release -r win-x64 `
  --self-contained false -p:PublishSingleFile=true -o publish

dotnet build attachments/TaskbarDrop/TaskbarDrop.csproj -c Release

.\publish\TaskbarDrawer.exe --probe
```

```bash
python tools/repo-kit/check_repo.py --root .
python tools/repo-kit/generate.py --root . --check
```

## 当前规模

- 页面：32（critical=0）
- 按 type：explanation=23, reference=9
- 词表版本：2.9.1

## 详细规则

- 进度、待办与发布路径在 [docs/handoff.md](docs/handoff.md)，开工前先读；规则与坑仍以本文件为准
- 再扩写超过 150 词时按 knowledge-base 单项目规范拆到 `docs/`，用 @引用 加载

## 相关知识点

- 隐藏 vs 最小化：[[K-0042]]
- 作用范围不确定时 fail-closed：[[K-0043]]
- 状态机不直接调系统 API：[[K-0044]]
- 版本号单一事实源：[[K-0045]]
- 窗口位置恢复前夹回可见区域：[[K-0046]]
