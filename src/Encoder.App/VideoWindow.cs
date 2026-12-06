using Encoder.Core;

namespace Encoder.App;

internal sealed class VideoWindow : Form
{
    private VaultMedia? media;
    private Rectangle windowedBounds;
    private FormWindowState windowedState;
    private bool fullscreen;

    internal event Action<int>? Navigate;
    internal Rectangle WindowedBounds => fullscreen ? windowedBounds : RestoreBounds;
    internal FormWindowState WindowedState => fullscreen ? windowedState : WindowState;

    internal VideoWindow(Vault vault, VaultEntry entry)
    {
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 600);
        MinimumSize = new Size(380, 260);
        ShowInTaskbar = false;
        DisplayVideo(vault, entry);
    }

    internal void DisplayVideo(Vault vault, VaultEntry entry)
    {
        media?.Dispose();
        Text = entry.Path[(entry.Path.LastIndexOf('/') + 1)..] + " – " + Program.Name;
        var player = new VaultMedia(vault, [entry], 0, player: true);
        media = player;
        player.FullscreenRequested += requested => SetFullscreen(requested ?? !fullscreen);
        player.NavigateRequested += direction => BeginInvoke(() =>
        {
            if (!IsDisposed && media == player)
                Navigate?.Invoke(direction);
        });
        player.PlayerLoaded += () => player.UpdateFullscreenButton(fullscreen);
        Controls.Add(player);
        player.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Left or Keys.Right)
        {
            Navigate?.Invoke(keyData == Keys.Left ? -1 : 1);
            return true;
        }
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
        media?.UpdateFullscreenButton(enabled);
    }
}
