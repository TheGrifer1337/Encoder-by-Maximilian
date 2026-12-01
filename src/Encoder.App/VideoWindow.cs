using Encoder.Core;

namespace Encoder.App;

internal sealed class VideoWindow : Form
{
    internal VideoWindow(Vault vault, VaultEntry entry)
    {
        Text = entry.Path[(entry.Path.LastIndexOf('/') + 1)..] + " – " + Program.Name;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 600);
        MinimumSize = new Size(380, 260);
        ShowInTaskbar = false;
        Controls.Add(new VaultMedia(vault, [entry], 0, player: true));
    }
}
