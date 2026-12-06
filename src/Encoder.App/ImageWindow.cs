namespace Encoder.App;

internal sealed class ImageWindow : Form
{
    private readonly Panel canvas = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly PictureBox picture = new() { SizeMode = PictureBoxSizeMode.StretchImage };
    private readonly ToolStripLabel scale = new("100 %");
    private readonly ToolStripButton smaller = new("−") { ToolTipText = "Verkleinern", Enabled = false };
    private readonly ToolStripButton larger = new("+") { ToolTipText = "Vergrößern" };
    private int zoom = 100;

    internal event Action<int>? Navigate;

    internal ImageWindow(string entryPath, Bitmap image)
    {
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(850, 620);
        MinimumSize = new Size(320, 240);
        BackColor = Color.FromArgb(15, 23, 38);
        ShowInTaskbar = false;
        KeyPreview = true;
        DisplayImage(entryPath, image);
        canvas.Controls.Add(picture);
        var fit = new ToolStripButton("Einpassen");
        var toolbar = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden };
        toolbar.Items.AddRange([smaller, scale, larger, fit]);
        Controls.Add(canvas);
        Controls.Add(toolbar);
        smaller.Click += (_, _) => SetZoom(zoom - 25);
        larger.Click += (_, _) => SetZoom(zoom + 25);
        fit.Click += (_, _) => SetZoom(100);
        Shown += (_, _) => LayoutImage();
        canvas.Resize += (_, _) => LayoutImage();
        canvas.MouseWheel += (_, e) =>
        {
            if ((ModifierKeys & Keys.Control) == 0)
                return;
            if (e is HandledMouseEventArgs handled)
                handled.Handled = true;
            SetZoom(zoom + Math.Sign(e.Delta) * 25);
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
                Close();
        };
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Left or Keys.Right)
        {
            Navigate?.Invoke(keyData == Keys.Left ? -1 : 1);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    internal void DisplayImage(string entryPath, Bitmap image)
    {
        Image? previous = picture.Image;
        picture.Image = image;
        previous?.Dispose();
        Text = entryPath[(entryPath.LastIndexOf('/') + 1)..] + " – " + Program.Name;
        SetZoom(100);
    }

    private void SetZoom(int value)
    {
        zoom = Math.Clamp(value, 100, 400);
        scale.Text = $"{zoom} %";
        smaller.Enabled = zoom > 100;
        larger.Enabled = zoom < 400;
        if (zoom == 100)
            canvas.AutoScrollPosition = Point.Empty;
        LayoutImage();
    }

    private void LayoutImage()
    {
        if (picture.Image is not Image image || canvas.ClientSize.Width <= 0 || canvas.ClientSize.Height <= 0)
            return;

        double fit = Math.Min((double)canvas.ClientSize.Width / image.Width,
            (double)canvas.ClientSize.Height / image.Height);
        var size = new Size(Math.Max(1, (int)Math.Floor(image.Width * fit * zoom / 100)),
            Math.Max(1, (int)Math.Floor(image.Height * fit * zoom / 100)));
        canvas.AutoScrollMinSize = zoom == 100 ? Size.Empty : size;
        var origin = canvas.AutoScrollPosition;
        picture.Bounds = new Rectangle(
            new Point(origin.X + Math.Max(0, (canvas.ClientSize.Width - size.Width) / 2),
                origin.Y + Math.Max(0, (canvas.ClientSize.Height - size.Height) / 2)), size);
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
