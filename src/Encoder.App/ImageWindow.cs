namespace Encoder.App;

internal sealed class ImageWindow : Form
{
    private readonly PictureBox picture;

    internal string EntryPath { get; }

    internal ImageWindow(string entryPath, Bitmap image)
    {
        EntryPath = entryPath;
        Text = entryPath[(entryPath.LastIndexOf('/') + 1)..] + " – " + Program.Name;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(850, 620);
        MinimumSize = new Size(320, 240);
        BackColor = Color.FromArgb(15, 23, 38);
        ShowInTaskbar = false;
        KeyPreview = true;
        picture = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = image };
        Controls.Add(picture);
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
                Close();
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Image? image = picture.Image;
            picture.Image = null;
            image?.Dispose();
        }
        base.Dispose(disposing);
    }
}
