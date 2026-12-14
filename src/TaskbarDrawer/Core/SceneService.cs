using TaskbarDrawer.Interop;

namespace TaskbarDrawer.Core;

/// <summary>
/// 场景的唯一写入口与生命周期。场景的名字 / 标识 / 关联同时存在于快照（<see cref="SavedGroup"/>）
/// 和运行时组（<see cref="StashGroup"/>），所有修改都必须走这里：
/// 只改一边会让胶囊、面板和下次启动后的场景对不上。
/// 生命周期只有四个动词：New / Restore / Stash / Dissolve。
/// </summary>
public sealed class SceneService
{
    private readonly WorkspaceService _workspace;
    private readonly StashAllService _stash;
    private readonly Func<List<WindowCandidate>> _enumerateVisible;

    public SceneService(WorkspaceService workspace, StashAllService stash,
        Func<List<WindowCandidate>> enumerateVisible = null)
    {
        _workspace = workspace;
        _stash = stash;
        // 场景认回关心的是「这个程序回来了」，不是「窗口此刻是否最小化」：
        // 重开后被最小化（或自启就最小化）的程序，若按 includeMinimized:false 枚举，
        // 会永远认不回来，表现为成员「掉出组」。
        _enumerateVisible = enumerateVisible ?? (() => WindowEnumerator.Enumerate(includeMinimized: true));
    }

    /// <summary>
    /// 把运行时组保存成新场景并建立关联（<see cref="StashGroup.SavedId"/>）。
    /// 读不到程序路径时把窗口交回桌面，不留下没有快照的孤儿组；返回 null 表示没存成。
    /// </summary>
    public SavedGroup New(int groupId)
    {
        var saved = _workspace.SaveFrom(_stash, groupId, null);
        if (saved == null)
        {
            _stash.Release(groupId);
            return null;
        }

        _stash.LinkSaved(groupId, saved.Id, saved.Name, saved.Badge);
        return saved;
    }

    /// <summary>展开仍保留的运行时组（场景没有被关闭）。</summary>
    public int Restore(int groupId, string source = "panel")
    {
        // 先认回「关掉又重开」的程序，再展开：它们不在运行时组里，但快照里还留着位置。
        // 这样用户重新打开程序、再点胶囊时，新窗口也能一起回到场景，而不是留在外面。
        int reclaimed = ReclaimVisible(groupId);
        return reclaimed + _stash.ExpandGroup(groupId, source);
    }

    /// <summary>
    /// 场景成员的程序被关掉又重新打开：把新窗口认回原来的场景（只处理正在屏幕上的组）。
    /// 由全局「窗口显示」事件调用；返回 true 表示已经接入。
    ///
    /// 场景收起时不在这里接入：把用户刚打开的程序立刻藏起来更吓人；
    /// 收起状态下的认领放在展开时做（<see cref="Restore"/> → <see cref="ReclaimVisible"/>）。
    /// </summary>
    public bool TryReattach(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _stash.GroupIdOf(hwnd) != 0) return false;
        if (WindowEnumerator.ExclusionReason(hwnd) != null) return false;

        // 先对账一次：旧句柄可能刚销毁、事件还没合并，留着它会把「缺了谁」算错。
        _stash.Prune();

        foreach (var summary in _stash.Groups())
        {
            if (!summary.Expanded || string.IsNullOrEmpty(summary.SavedId)) continue;
            var saved = _workspace.Find(summary.SavedId);
            if (saved == null) continue;

            var missing = MissingOf(summary, saved);
            if (missing.Count == 0) continue;
            if (AdoptInto(summary, missing, hwnd) >= 0) return true;
        }
        return false;
    }

    /// <summary>
    /// 把桌面上已经开着、属于这个场景但不在运行时组里的同程序窗口认回来。
    /// 展开场景时调用：用户关掉程序、重新打开、再点胶囊，新窗口也能一起回到场景。
    /// 返回接入的窗口数。
    /// </summary>
    public int ReclaimVisible(int groupId)
    {
        _stash.Prune();
        var summary = _stash.Groups().FirstOrDefault(g => g.Id == groupId);
        if (summary == null || string.IsNullOrEmpty(summary.SavedId)) return 0;
        var saved = _workspace.Find(summary.SavedId);
        if (saved == null) return 0;

        var missing = MissingOf(summary, saved);
        if (missing.Count == 0) return 0;

        int adopted = 0;
        foreach (var window in _enumerateVisible())
        {
            if (_stash.GroupIdOf(window.Handle) != 0) continue;
            if (AdoptInto(summary, missing, window.Handle) < 0) continue;
            adopted++;
            if (missing.Count == 0) break;
        }
        return adopted;
    }

    /// <summary>
    /// 启动时把桌面上已经开着、属于已保存场景的窗口认回运行时组。
    /// 运行时组只在内存里：程序重启后组是空的，不认领的话单窗口模式会把同场景的窗口
    /// 当成「别的窗口」最小化，胶囊也会误显示成已收起。只接入，不移动、不隐藏。
    /// </summary>
    public int ReclaimVisibleScenes()
    {
        var scenes = new List<(SavedGroup Saved, string Screen)>();
        foreach (var summary in _workspace.Summaries())
        {
            var saved = _workspace.Find(summary.Id);
            if (saved == null || saved.Windows.Count == 0) continue;
            // 已经有运行时组就交给 TryReattach / ReclaimVisible；这里只补重启后组为空的场景。
            if (_stash.GroupIdOfSaved(saved.Id) != 0) continue;
            scenes.Add((saved, _workspace.MonitorOfSaved(saved)));
        }
        return ReclaimVisibleScenes(scenes);
    }

    /// <summary>启动认领的可测试入口：不依赖 WorkspaceService，传入快照与归属屏即可。</summary>
    internal int ReclaimVisibleScenes(IReadOnlyList<(SavedGroup Saved, string Screen)> scenes)
    {
        _stash.Prune();
        int adopted = 0;
        foreach (var (saved, screen) in scenes)
        {
            var missing = saved.Windows.ToList();
            foreach (var window in _enumerateVisible())
            {
                if (_stash.GroupIdOf(window.Handle) != 0) continue;
                int index = MatchMissing(missing, window.Handle);
                if (index < 0) continue;
                string title = missing[index].Title;
                if (!_stash.Adopt(window.Handle, saved.Id, saved.Name, saved.Badge, screen)) continue;
                missing.RemoveAt(index);
                adopted++;
                Diagnostics.Info("scene",
                    $"启动认回场景窗口 scene={saved.Id}「{saved.Name}」 " +
                    $"hwnd=0x{window.Handle.ToInt64():X} 「{title}」");
                if (missing.Count == 0) break;
            }
        }
        return adopted;
    }

    /// <summary>
    /// 快照里没有对应运行成员的项。收起中的成员也算「还开着」——
    /// 判断的是「这个程序在不在组里」，不是「窗口现在可不可见」。
    /// </summary>
    private List<SavedWindow> MissingOf(StashGroupSummary summary, SavedGroup saved)
    {
        var live = _stash.Items
            .Where(i => i.GroupId == summary.Id && NativeMethods.IsWindow(i.Handle))
            .Select(WindowIdentity.Candidate)
            .ToArray();
        return SceneReattach.Missing(saved.Windows, live);
    }

    /// <summary>
    /// 把 hwnd 认成 missing 里的某一项：摆回保存位置 → 接入运行时组。
    /// 返回命中项的下标（-1 = 这个窗口不属于这个场景）。
    /// </summary>
    private int AdoptInto(StashGroupSummary summary, List<SavedWindow> missing, IntPtr hwnd)
    {
        int index = MatchMissing(missing, hwnd);
        if (index < 0) return -1;

        var target = missing[index];
        // 先摆回保存位置再接入：Adopt 会按此刻的位置记下 Placement，收起 / 展开才不会漂。
        _workspace.PlaceWindow(hwnd, target);
        if (!_stash.Adopt(hwnd, summary.SavedId, summary.Name, summary.Badge,
                _stash.MonitorOfGroup(summary.Id))) return -1;

        missing.RemoveAt(index);
        Diagnostics.Info("scene",
            $"自动认回重新打开的程序 group={summary.Id}「{summary.Name}」 hwnd=0x{hwnd.ToInt64():X} " +
            $"「{target.Title}」 rect={target.Left},{target.Top},{target.Left + target.Width},{target.Top + target.Height}");
        return index;
    }

    /// <summary>把窗口和快照里缺的成员做匹配；命中返回下标，-1 表示不属于这个场景。</summary>
    private int MatchMissing(List<SavedWindow> missing, IntPtr hwnd)
    {
        var snapshot = _stash.CaptureSnapshot(hwnd);
        if (snapshot == null || string.IsNullOrWhiteSpace(snapshot.ProcessPath)) return -1;

        var candidate = new SceneReattach.Candidate
        {
            Handle = hwnd,
            Title = snapshot.Title,
            ClassName = NativeMethods.ClassName(hwnd),
            ProcessPath = snapshot.ProcessPath,
            Rect = snapshot.Placement.rcNormalPosition
        };
        return SceneReattach.Match(missing, candidate);
    }

    /// <summary>
    /// 打开已关闭的场景：已经在跑的窗口摆回保存位置，缺失的程序启动后接管。
    /// 回调由上层提供：启动的窗口在后台线程出现，摆位完成后要回到 UI 线程接入运行时组。
    /// </summary>
    public (int moved, int launched, int busy, int failed) Restore(
        SavedGroup group,
        IReadOnlySet<long> managed,
        Func<IntPtr, bool> adopt,
        Action<IntPtr> adoptLater,
        Action onComplete = null)
        => _workspace.Restore(group, managed, adopt, adoptLater, onComplete);

    /// <summary>收起场景（快照与运行时组都保留）；monitorDevice 非空时只收这块屏幕上的成员。</summary>
    public int Stash(int groupId, string monitorDevice = null, string source = "panel")
        => _stash.StashGroup(groupId, monitorDevice, source);

    /// <summary>
    /// 解除场景。keepSnapshot = true：关闭窗口、快照保留（之后还能按原位打开）；
    /// false：窗口交回桌面并删除快照。两种情况的用户可见差异只在这里表达一次。
    /// </summary>
    public SceneDissolveResult Dissolve(string savedId, bool keepSnapshot)
    {
        var saved = _workspace.Find(savedId);
        if (saved == null) return new SceneDissolveResult { Found = false };

        var badge = SceneBadge.Coerce(saved.Badge);
        int groupId = _stash.GroupIdOfSaved(savedId);

        if (keepSnapshot)
        {
            // 没有运行时组 = 窗口已经自己关了：快照本来就在，不需要再关一次。
            if (groupId == 0)
            {
                return new SceneDissolveResult
                {
                    Found = true,
                    Name = saved.Name,
                    Badge = badge,
                    MonitorDevice = _workspace.MonitorOfSaved(saved)
                };
            }

            // 关之前按当前位置再存一次，下次打开才是用户最后摆放的样子。
            _workspace.UpdateSnapshot(saved, _stash, groupId);
            string monitor = _stash.MonitorOfGroup(groupId) ?? _workspace.MonitorOfSaved(saved);
            var closeHandles = _workspace.Close(_stash, groupId);
            return new SceneDissolveResult
            {
                Found = true,
                Name = saved.Name,
                Badge = badge,
                MonitorDevice = monitor,
                GroupId = groupId,
                ClosedHandles = closeHandles
            };
        }

        int released = groupId != 0 ? _stash.Release(groupId) : 0;
        bool deleted = _workspace.Delete(savedId);
        return new SceneDissolveResult
        {
            Found = true,
            Name = saved.Name,
            Badge = badge,
            MonitorDevice = _workspace.MonitorOfSaved(saved),
            GroupId = groupId,
            Released = released,
            SnapshotDeleted = deleted
        };
    }

    /// <summary>
    /// 场景详情：快照 + 「每一项此刻是否打开」。
    /// 打开状态只有运行时组知道，所以要在这层把两边对起来再交给界面——
    /// 详情窗靠它区分「已打开 / 未打开」，用户才判断得出该不该移除。
    /// </summary>
    public SavedGroupDetail Detail(string savedId)
    {
        if (_workspace.Find(savedId) == null) return null;

        int groupId = _stash.GroupIdOfSaved(savedId);
        var open = new HashSet<string>(StringComparer.Ordinal);
        if (groupId != 0)
        {
            var members = _stash.Items.Where(i => i.GroupId == groupId).ToArray();
            // 位次必须对整组成员一起算（含收起中的），只算展开的会让序号前移、认错窗口。
            var ordinals = WindowIdentity.AssignOrdinals(members.Select(WindowIdentity.Candidate).ToArray());

            foreach (var item in members)
            {
                if (item.Hidden) continue;   // 收起中的成员不算「已打开」

                // 旧键（exe + 标题）照旧放进去：旧快照只有这一种键。
                string legacy = SceneEdit.Key(item.ProcessPath, item.Title);
                if (legacy.Length > 0) open.Add(legacy);

                // 新键：AppId + 窗口类名 + 位次。标题变了也能认出来。
                string appId = WindowIdentity.AppId(null, item.ProcessPath);
                string className = NativeMethods.ClassName(item.Handle);
                if (!ordinals.TryGetValue(item.Handle.ToInt64(), out int ordinal)) continue;
                string identity = WindowIdentity.WindowKey(appId, className, ordinal);
                if (identity.Length > 0) open.Add(identity);
            }
        }

        return _workspace.Detail(savedId, open);
    }

    /// <summary>重命名场景：快照与运行中的胶囊同时改。</summary>
    public bool Rename(string savedId, string name)
    {
        if (!_workspace.Rename(savedId, name)) return false;
        _stash.RenameSaved(savedId, name.Trim());
        return true;
    }

    /// <summary>改场景标识：快照落盘，已展开成员窗口的任务栏图标同步重画。</summary>
    public bool SetBadge(string savedId, SceneBadge badge)
    {
        var normalized = SceneBadge.Coerce(badge);
        if (!_workspace.SetBadge(savedId, normalized)) return false;
        _stash.SetBadge(savedId, normalized);
        return true;
    }

    /// <summary>调色板改色 / 恢复默认：快照与运行时组用同一张映射表，避免链式替换。</summary>
    public void RemapBadgeColors(Func<string, string> remap)
    {
        _workspace.RemapBadgeColors(remap);
        _stash.RemapBadgeColors(remap);
    }

    /// <summary>关闭没有关联快照的旧运行时组（正常路径走 Dissolve）；保留 SceneService 唯一写入口。</summary>
    public IReadOnlyList<IntPtr> CloseLegacy(int groupId) => _workspace.Close(_stash, groupId);

    /// <summary>
    /// 从场景移除一个窗口：快照删一项；场景正在运行时同时从运行时组摘掉，
    /// 收起中的窗口会放回桌面（不能让它既不可见又不在任务栏）。
    /// </summary>
    public SceneEditResult RemoveWindow(string savedId, int index)
    {
        var result = _workspace.RemoveWindow(savedId, index);
        if (!result.Ok) return result;

        bool detached = _stash.Detach(savedId, result.Removed, out bool restored);
        return new SceneEditResult
        {
            Ok = true,
            Title = result.Title,
            Count = result.Count,
            Removed = result.Removed,
            Detached = detached,
            Restored = restored
        };
    }

    /// <summary>
    /// 把若干窗口追加进场景：写入快照；场景正在运行时立刻接入运行时组，
    /// 不用等关闭再打开。属于其它场景 / 另一块屏幕的窗口会被跳过并计数。
    /// </summary>
    public SceneAppendResult AppendWindows(string savedId, IReadOnlyList<long> handles)
    {
        var saved = _workspace.Find(savedId);
        if (saved == null) return new SceneAppendResult { Error = "场景已经不存在" };
        if (handles == null || handles.Count == 0) return new SceneAppendResult { Error = "没有选择要追加的窗口" };

        int targetGroup = _stash.GroupIdOfSaved(savedId);
        string sceneMonitor = targetGroup != 0
            ? _stash.MonitorOfGroup(targetGroup)
            : _workspace.MonitorOfSaved(saved);

        var incoming = new List<(IntPtr Handle, SavedWindow Window)>();
        int otherScene = 0;
        int otherScreen = 0;

        foreach (long raw in handles.Distinct())
        {
            var hwnd = new IntPtr(raw);
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) continue;

            int owner = _stash.GroupIdOf(hwnd);
            if (owner != 0 && owner != targetGroup)
            {
                otherScene++;
                continue;
            }

            string windowMonitor = NativeMethods.MonitorDeviceOf(hwnd);
            if (sceneMonitor != null && windowMonitor != null &&
                !string.Equals(sceneMonitor, windowMonitor, StringComparison.Ordinal))
            {
                otherScreen++;
                continue;
            }

            var captured = _workspace.CaptureWindow(_stash, hwnd);
            if (captured == null) continue;

            incoming.Add((hwnd, captured));
        }

        if (incoming.Count == 0)
        {
            string reason = otherScene > 0
                ? "这些窗口属于其它场景，不能直接追加"
                : otherScreen > 0
                    ? "不能把另一块屏幕上的窗口加进来"
                    : "这些窗口已经关闭或暂时无法追加";
            return new SceneAppendResult { Error = reason };
        }

        var merge = _workspace.AppendWindows(savedId, incoming.Select(i => i.Window).ToArray());

        // 追加前先记住场景是不是收着的：接入第一个窗口之后整组就会变成「已展开」，
        // 那时再判断已经晚了（见下面 StashSingle 的原因）。
        bool collapsed = targetGroup != 0 &&
                         _stash.Groups().FirstOrDefault(g => g.Id == targetGroup)?.Expanded == false;

        int adopted = 0;
        if (targetGroup != 0)
        {
            foreach (var item in incoming)
            {
                if (_stash.GroupIdOf(item.Handle) != 0) continue;
                if (!_stash.Adopt(item.Handle, savedId, saved.Name, saved.Badge, sceneMonitor)) continue;

                adopted++;
                // 场景本来收着：新成员也收进收纳区。否则胶囊会翻成「已展开」，
                // 而其它成员还在收纳区，此时点胶囊是「收起」而不是「展开」，语义就乱了。
                if (collapsed) _stash.StashSingle(item.Handle);
            }
        }

        if (!merge.Ok && adopted == 0)
            return new SceneAppendResult { Error = merge.Error };

        return new SceneAppendResult
        {
            Ok = true,
            Added = merge.Added,
            Adopted = adopted
        };
    }
}

/// <summary>解除场景的结果；界面据此决定提示文案，不用再自己判断快照 / 运行时组的状态。</summary>
public sealed class SceneDissolveResult
{
    public bool Found { get; init; }
    public string Name { get; init; }
    public SceneBadge Badge { get; init; }

    /// <summary>提示出现在哪块屏幕（场景归属屏）。</summary>
    public string MonitorDevice { get; init; }

    /// <summary>关联的运行时组号；0 = 没有打开的窗口。</summary>
    public int GroupId { get; init; }

    /// <summary>
    /// 关闭窗口模式里真正投出 WM_CLOSE 的句柄。异步关闭要过一会儿才知道结果，
    /// 所以这里交句柄、由界面层延时复核实际关掉了几个（见 <see cref="CloseReport"/>）。
    /// </summary>
    public IReadOnlyList<IntPtr> ClosedHandles { get; init; } = Array.Empty<IntPtr>();

    /// <summary>删除场景模式里交回桌面的窗口数。</summary>
    public int Released { get; init; }

    public bool SnapshotDeleted { get; init; }
}
