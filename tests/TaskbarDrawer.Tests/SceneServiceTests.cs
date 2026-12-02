using TaskbarDrawer.Core;
using Xunit;

namespace TaskbarDrawer.Tests;

public sealed class SceneServiceTests
{
    [Fact]
    public void ReclaimVisibleScenes_启动时把可见快照窗口接回空组()
    {
        var gateway = new FakeWindowGateway();
        gateway.Add(101, "窗口甲");
        gateway.Add(102, "窗口乙");
        var stash = new StashAllService(icons: null, gateway: gateway);

        var saved = new SavedGroup
        {
            Id = "saved-1",
            Name = "场景",
            Badge = SceneBadge.Default,
            Windows = new List<SavedWindow>
            {
                SavedWindow(101, "窗口甲"),
                SavedWindow(102, "窗口乙")
            }
        };

        var service = new SceneService(null!, stash, () => new List<WindowCandidate>
        {
            new() { Handle = new IntPtr(101), Title = "窗口甲" },
            new() { Handle = new IntPtr(102), Title = "窗口乙" }
        });

        int adopted = service.ReclaimVisibleScenes(
            new[] { (saved, FakeWindowGateway.Display1) });

        Assert.Equal(2, adopted);
        int groupId = stash.GroupIdOf(new IntPtr(101));
        Assert.NotEqual(0, groupId);
        Assert.Equal(groupId, stash.GroupIdOf(new IntPtr(102)));
        Assert.Equal(groupId, stash.GroupIdOfSaved("saved-1"));
        Assert.True(stash.Groups().Single(g => g.Id == groupId).Expanded);
        // 启动认领只接入，不移动窗口。
        Assert.Empty(gateway.Applied);
    }

    private static SavedWindow SavedWindow(int handle, string title) => new()
    {
        ExePath = @"C:\app.exe",
        Title = title,
        Left = handle,
        Top = 0,
        Width = 800,
        Height = 600,
        MonitorDevice = FakeWindowGateway.Display1
    };
}
