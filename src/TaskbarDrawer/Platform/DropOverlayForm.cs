#nullable enable
using System.Drawing;
using System.Windows.Forms;
using TaskbarDrawer.Core.Drop;

namespace TaskbarDrawer.Platform;

internal sealed class DropOverlayForm : Form
{
    private readonly Action<DragEventArgs> dropHandler;

    public DropOverlayForm(Rectangle bounds, Action<DragEventArgs> dropHandler)
    {
        this.dropHandler = dropHandler;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        BackColor = Color.Black;
        AllowDrop = true;

        DragEnter += (_, e) => e.Effect = SupportsFiles(e) ? DragDropEffects.Copy : DragDropEffects.None;
        DragOver += (_, e) => e.Effect = SupportsFiles(e) ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) => dropHandler(e);
    }

    private static bool SupportsFiles(DragEventArgs e) =>
        e.Data?.GetDataPresent(DataFormats.FileDrop) == true;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00080000 /*layered*/ | 0x00000080 /*toolwindow*/ | 0x08000000 /*noactivate*/;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // 近乎全透明：平时用户完全看不到，但仍是可见窗口，拖拽时可被 OLE 命中
        Native.SetLayeredWindowAttributes(Handle, 0, 2, Native.LWA_ALPHA);
    }
}