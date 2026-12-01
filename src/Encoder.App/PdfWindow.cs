using Encoder.Core;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Encoder.App;

internal sealed class PdfWindow : Form
{
    private readonly Stream input;
    private readonly InMemoryRandomAccessStream source = new();
    private readonly Stream output;
    private readonly CancellationTokenSource closing = new();
    private readonly PictureBox picture = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly ToolStripButton previous = new("Zurück") { Enabled = false };
    private readonly ToolStripButton next = new("Weiter") { Enabled = false };
    private readonly ToolStripLabel status = new("PDF wird geöffnet …");
    private PdfDocument? document;
    private uint pageIndex;
    private bool rendering;
    private bool closed;

    internal PdfWindow(Vault vault, VaultEntry entry)
    {
        if (entry.Length > 128L * 1024 * 1024)
            throw new IOException("Die PDF-Vorschau unterstützt Dateien bis 128 MiB.");

        input = vault.OpenRead(entry, 0, entry.Length);
        try { output = source.AsStreamForWrite(); }
        catch
        {
            input.Dispose();
            source.Dispose();
            throw;
        }
        Text = entry.Path[(entry.Path.LastIndexOf('/') + 1)..] + " – " + Program.Name;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(850, 680);
        MinimumSize = new Size(330, 260);
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(15, 23, 38);
        var toolbar = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden };
        toolbar.Items.AddRange([previous, next, status]);
        Controls.Add(picture);
        Controls.Add(toolbar);
        Shown += async (_, _) => await LoadDocument();
        previous.Click += async (_, _) => await ShowPage(pageIndex - 1);
        next.Click += async (_, _) => await ShowPage(pageIndex + 1);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    internal static bool Supports(VaultEntry entry) => entry.Blob is not null &&
        Path.GetExtension(entry.Path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    private async Task LoadDocument()
    {
        try
        {
            CancellationToken cancellation = closing.Token;
            await input.CopyToAsync(output, 64 * 1024, cancellation);
            await output.FlushAsync(cancellation);
            input.Dispose();
            cancellation.ThrowIfCancellationRequested();
            source.Seek(0);
            var loaded = await PdfDocument.LoadFromStreamAsync(source);
            if (closed)
                return;
            document = loaded;
            if (document.PageCount > 0)
                await ShowPage(0);
            else
                status.Text = "Das PDF enthält keine Seiten.";
        }
        catch (Exception)
        {
            if (!closed)
                status.Text = "Das PDF konnte nicht geöffnet werden. Prüfe, ob es beschädigt oder passwortgeschützt ist.";
        }
    }

    private async Task ShowPage(uint index)
    {
        if (closed || rendering || document is null || index >= document.PageCount)
            return;

        rendering = true;
        previous.Enabled = next.Enabled = false;
        try
        {
            using var page = document.GetPage(index);
            using var rendered = new InMemoryRandomAccessStream();
            double width = page.Size.Width;
            double height = page.Size.Height;
            if (width <= 0 || height <= 0 || !double.IsFinite(width) || !double.IsFinite(height))
                throw new InvalidDataException("Ungültige Seitengröße.");
            double scale = Math.Min(1600 / width, 2000 / height);
            await page.RenderToStreamAsync(rendered, new PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Max(1, Math.Round(width * scale)),
                DestinationHeight = (uint)Math.Max(1, Math.Round(height * scale))
            });
            if (closed)
                return;
            rendered.Seek(0);
            using var bytes = rendered.AsStreamForRead();
            using var image = Image.FromStream(bytes);
            var old = picture.Image;
            picture.Image = new Bitmap(image);
            old?.Dispose();
            pageIndex = index;
            status.Text = $"Seite {pageIndex + 1} von {document.PageCount}";
        }
        catch (Exception)
        {
            if (!closed)
                status.Text = "Diese PDF-Seite konnte nicht angezeigt werden.";
        }
        finally
        {
            rendering = false;
            if (!closed)
            {
                previous.Enabled = pageIndex > 0;
                next.Enabled = pageIndex + 1 < document.PageCount;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            closing.Cancel();
            picture.Image?.Dispose();
            picture.Image = null;
            document = null;
            output.Dispose();
            source.Dispose();
            input.Dispose();
            closing.Dispose();
        }
        base.Dispose(disposing);
    }
}
