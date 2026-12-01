using Encoder.Core;

namespace Encoder.App;

internal sealed class VideoWindow : Form
{
    private readonly VaultMedia media;
    private Rectangle windowedBounds;
    private FormWindowState windowedState;
    private bool fullscreen;

    internal VideoWindow(Vault vault, VaultEntry entry)
    {
        Text = entry.Path[(entry.Path.LastIndexOf('/') + 1)..] + " – " + Program.Name;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 600);
        MinimumSize = new Size(380, 260);
        ShowInTaskbar = false;
        media = new VaultMedia(vault, [entry], 0, player: true);
        media.FullscreenRequested += requested => SetFullscreen(requested ?? !fullscreen);
        Controls.Add(media);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F11 || (keyData == Keys.Escape && fullscreen))
        {
            SetFullscreen(keyData == Keys.F11 && !fullscreen);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void SetFullscreen(bool enabled)
    {
        if (fullscreen == enabled || IsDisposed || Disposing)
            return;

        if (enabled)
        {
            Rectangle screen = Screen.FromControl(this).Bounds;
            windowedState = WindowState;
            windowedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = screen;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = windowedBounds;
            WindowState = windowedState;
        }

        fullscreen = enabled;
        media.UpdateFullscreenButton(enabled);
    }
}
