using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Encoder.Core;
using Microsoft.Win32;

namespace Encoder.App;

internal sealed class MainWindow : Form
{
    private static readonly Color Background = Color.FromArgb(15, 23, 38);
    private static readonly Color Surface = Color.FromArgb(27, 40, 60);
    private static readonly Color Foreground = Color.FromArgb(234, 243, 253);
    private static readonly Color Muted = Color.FromArgb(160, 181, 207);
    private static readonly Color Accent = Color.FromArgb(119, 205, 255);
    private readonly Panel content = new() { Dock = DockStyle.Fill };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 32, Padding = new(16, 5, 0, 0) };
    private readonly CancellationTokenSource closing = new();
    private readonly System.Windows.Forms.Timer autoLock = new() { Interval = 5000 };
    private readonly ReleaseUpdate updates;
    private TreeView? tree;
    private Label? details;
    private PictureBox? picture;
    private Vault? vault;
    private bool busy;
    private bool lockPending;
    private long lastActivity;
    private Form? passwordDialog;

    public MainWindow(ReleaseUpdate updates)
    {
        this.updates = updates;
        Text = Program.Name;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(860, 550);
        ClientSize = new Size(1040, 670);
        BackColor = Background;
        ForeColor = Foreground;
        AutoScaleMode = AutoScaleMode.Dpi;

        var header = new Panel { Dock = DockStyle.Top, Height = 94, Padding = new(20, 12, 20, 10) };
        var logo = new PictureBox { Dock = DockStyle.Left, Width = 62, SizeMode = PictureBoxSizeMode.CenterImage };
        if (Icon is not null)
            logo.Image = new Icon(Icon, new Size(48, 48)).ToBitmap();
        header.Controls.Add(LabelText(Program.Name, 22, FontStyle.Bold, DockStyle.Top, 42));
        header.Controls.Add(logo);
        status.ForeColor = Muted;
        Controls.Add(content);
        Controls.Add(status);
        Controls.Add(header);
        ShowLocked();
        Shown += async (_, _) => status.Text = await this.updates.Check(closing.Token);
        FormClosing += (_, e) =>
        {
            if (busy && e.CloseReason == CloseReason.UserClosing)
                e.Cancel = true;
        };
        FormClosed += (_, _) =>
        {
            closing.Cancel();
            autoLock.Dispose();
            SystemEvents.SessionSwitch -= SessionSwitch;
            ClearImage();
            vault?.Dispose();
            logo.Image?.Dispose();
        };
        autoLock.Tick += (_, _) =>
        {
            if (vault is not null && (IdleMilliseconds() > 300_000 ||
                Environment.TickCount64 - lastActivity > 300_000))
                Lock();
        };
        autoLock.Start();
        SystemEvents.SessionSwitch += SessionSwitch;
    }

    private void SessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.RemoteDisconnect)
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(new Action(Lock));
    }

    private void ShowLocked()
    {
        ResetContent();
        bool exists = Vault.Exists(Program.VaultPath) || Directory.Exists(Program.VaultPath);
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3, Padding = new(16)
        };
        card.ColumnStyles.Add(new(SizeType.Percent, 50));
        card.ColumnStyles.Add(new(SizeType.Absolute, 435));
        card.ColumnStyles.Add(new(SizeType.Percent, 50));
        card.RowStyles.Add(new(SizeType.Percent, 47));
        card.RowStyles.Add(new(SizeType.Absolute, 275));
        card.RowStyles.Add(new(SizeType.Percent, 53));

        var form = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Surface, Padding = new(26, 20, 20, 15)
        };
        form.Controls.Add(LabelText(exists ? "Tresor entsperren" : "Tresor einrichten", 18, FontStyle.Bold));
        form.Controls.Add(LabelText(exists ? "Gib dein Tresor-Passwort ein." :
            "Wähle ein Passwort mit mindestens 14 Zeichen.", 10));
        var password = PasswordBox();
        form.Controls.Add(password);
        TextBox? repeat = null;
        if (!exists)
        {
            repeat = PasswordBox();
            repeat.PlaceholderText = "Passwort wiederholen";
            form.Controls.Add(repeat);
        }
        var unlock = Button(exists ? "Entsperren" : "Tresor erstellen", async (_, _) =>
        {
            string secret = password.Text;
            if (repeat is not null && secret != repeat.Text)
            {
                ShowError("Die beiden Passwörter stimmen nicht überein.");
                return;
            }
            password.Clear();
            repeat?.Clear();
            await Run(async () =>
            {
                vault = await Task.Run(() => exists ? Vault.Open(Program.VaultPath, secret) :
                    Vault.Create(Program.VaultPath, secret));
                ShowUnlocked();
            });
        }, primary: true);
        form.Controls.Add(unlock);
        AcceptButton = unlock;
        if (!exists)
            form.Controls.Add(Button("Aus Sicherung wiederherstellen", async (_, _) => await Restore()));
        card.Controls.Add(form, 1, 1);
        content.Controls.Add(card);
        password.Select();
    }

    private void ShowUnlocked()
    {
        ResetContent();
        lastActivity = Environment.TickCount64;
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 57, WrapContents = false, AutoScroll = true,
            Padding = new(12, 6, 8, 4)
        };
        toolbar.Controls.Add(Button("Dateien hinzufügen", async (_, _) =>
        {
            using var picker = new OpenFileDialog { Multiselect = true, Title = "Dateien für den Tresor wählen", AddToRecent = false };
            if (picker.ShowDialog(this) == DialogResult.OK)
                await Import(picker.FileNames);
        }, primary: true));
        toolbar.Controls.Add(Button("Ordner hinzufügen", async (_, _) =>
        {
            using var picker = new FolderBrowserDialog { Description = "Ordner für den Tresor wählen", UseDescriptionForTitle = true };
            if (picker.ShowDialog(this) == DialogResult.OK)
                await Import([picker.SelectedPath]);
        }));
        toolbar.Controls.Add(Button("Exportieren", async (_, _) => await Export()));
        toolbar.Controls.Add(Button("Entfernen", async (_, _) => await RemoveEntry()));
        toolbar.Controls.Add(Button("Sicherung erstellen", async (_, _) => await Backup()));
        toolbar.Controls.Add(Button("Sperren", (_, _) => Lock()));

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill, BackColor = Background, Size = new Size(900, 400),
            SplitterDistance = 400, SplitterWidth = 7, Panel1MinSize = 245, Panel2MinSize = 245
        };
        tree = new TreeView
        {
            Dock = DockStyle.Fill, BackColor = Surface, ForeColor = Foreground,
            BorderStyle = BorderStyle.None, HideSelection = false, ItemHeight = 28, AccessibleName = "Tresorinhalt"
        };
        picture = new PictureBox { Dock = DockStyle.Fill, BackColor = Surface, SizeMode = PictureBoxSizeMode.Zoom };
        details = LabelText("Wähle eine Datei für die Vorschau.", 11, FontStyle.Regular, DockStyle.Top, 44);
        details.Padding = new(12, 9, 0, 0);
        details.AutoEllipsis = true;
        details.ForeColor = Muted;
        split.Panel1.Controls.Add(tree);
        split.Panel2.Controls.Add(picture);
        split.Panel2.Controls.Add(details);
        content.Controls.Add(split);
        content.Controls.Add(toolbar);

        tree.AfterSelect += (_, _) => Preview();
        tree.NodeMouseDoubleClick += async (_, e) =>
        {
            if (e.Node.Tag is VaultEntry { Blob: not null } entry && !ImageSupported(entry))
                await Export();
        };
        content.AllowDrop = true;
        tree.AllowDrop = true;
        picture.AllowDrop = true;
        tree.DragEnter += VaultDragEnter;
        picture.DragEnter += VaultDragEnter;
        tree.DragDrop += VaultDragDrop;
        picture.DragDrop += VaultDragDrop;
        RefreshTree();
    }

    private void ResetContent()
    {
        ClearImage();
        while (content.Controls.Count > 0)
            content.Controls[0].Dispose();
        tree = null;
        picture = null;
        details = null;
        AcceptButton = null;
    }

    private void RefreshTree()
    {
        if (tree is null || vault is null)
            return;
        ClearImage();
        tree.BeginUpdate();
        try
        {
            tree.Nodes.Clear();
            var nodes = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
            foreach (VaultEntry entry in vault.Entries.OrderBy(e => e.Path.Count(ch => ch == '/'))
                .ThenBy(e => e.Blob is not null).ThenBy(e => e.Path, StringComparer.CurrentCultureIgnoreCase))
            {
                int separator = entry.Path.LastIndexOf('/');
                var node = new TreeNode(entry.Path[(separator + 1)..]) { Tag = entry };
                if (separator < 0)
                    tree.Nodes.Add(node);
                else
                    nodes[entry.Path[..separator]].Nodes.Add(node);
                nodes.Add(entry.Path, node);
            }
        }
        finally { tree.EndUpdate(); }
        details!.Text = tree.Nodes.Count == 0
            ? "Dateien oder Ordner hinzufügen oder hierher ziehen."
            : "Wähle eine Datei für die Vorschau.";
    }

    private void Preview()
    {
        if (busy || tree?.SelectedNode?.Tag is not VaultEntry entry || vault is null)
            return;
        lastActivity = Environment.TickCount64;
        ClearImage();
        details!.Text = entry.Blob is null ? entry.Path + "  ·  Ordner" :
            $"{entry.Path}  ·  {entry.Length:N0} Bytes";
        if (!ImageSupported(entry))
            return;
        if (entry.Length > 30 * 1024 * 1024)
        {
            details.Text = "Das Bild ist für die Vorschau zu groß. Du kannst es exportieren.";
            return;
        }
        using var bytes = new MemoryStream((int)entry.Length);
        try
        {
            vault.ReadFile(entry, bytes);
            bytes.Position = 0;
            using Image image = Image.FromStream(bytes, useEmbeddedColorManagement: false, validateImageData: true);
            if ((long)image.Width * image.Height > 40_000_000)
                throw new InvalidDataException();
            picture!.Image = new Bitmap(image);
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or
            ArgumentException or ExternalException or OutOfMemoryException)
        {
            details.Text = "Für diese Datei konnte keine Bildvorschau geladen werden.";
        }
        finally { CryptographicOperations.ZeroMemory(bytes.GetBuffer()); }
    }

    private static bool ImageSupported(VaultEntry entry) => entry.Blob is not null &&
        Path.GetExtension(entry.Path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".tif" or ".tiff";

    private void ClearImage()
    {
        if (picture?.Image is not Image image)
            return;
        picture.Image = null;
        image.Dispose();
    }

    private void Lock()
    {
        passwordDialog?.Close();
        if (busy)
        {
            lockPending = true;
            return;
        }
        if (vault is null)
            return;
        vault.Dispose();
        vault = null;
        ShowLocked();
    }

    private async Task Run(Func<Task> action, string? notice = null)
    {
        if (busy)
            return;
        busy = true;
        content.Enabled = false;
        UseWaitCursor = true;
        lastActivity = Environment.TickCount64;
        try
        {
            await action();
            if (notice is not null)
                status.Text = notice;
        }
        catch (Exception ex) { ShowError(ex.Message); }
        finally
        {
            busy = false;
            UseWaitCursor = false;
            content.Enabled = true;
            lastActivity = Environment.TickCount64;
            if (lockPending)
            {
                lockPending = false;
                Lock();
            }
        }
    }

    private Task Import(string[] files) => Run(async () =>
    {
        await Task.Run(() => vault!.Add(files));
        RefreshTree();
    }, "Import abgeschlossen. Vorhandene Originale bleiben an ihrem Speicherort.");

    private async Task Export()
    {
        if (tree?.SelectedNode?.Tag is not VaultEntry entry)
        {
            ShowError("Wähle eine Datei oder einen Ordner aus.");
            return;
        }
        string name = entry.Path[(entry.Path.LastIndexOf('/') + 1)..];
        string target;
        if (entry.Blob is null)
        {
            using var picker = new FolderBrowserDialog
            {
                Description = "Zielordner für die unverschlüsselte Kopie wählen", UseDescriptionForTitle = true
            };
            if (picker.ShowDialog(this) != DialogResult.OK)
                return;
            target = Path.Combine(picker.SelectedPath, name);
        }
        else
        {
            using var picker = new SaveFileDialog { Title = "Unverschlüsselte Kopie speichern", FileName = name,
                OverwritePrompt = false, AddExtension = false, AddToRecent = false };
            if (picker.ShowDialog(this) != DialogResult.OK)
                return;
            target = picker.FileName;
        }

        if (vault is null)
            return;
        if (File.Exists(target) || Directory.Exists(target))
        {
            ShowError("Am Ziel gibt es bereits eine Datei oder einen Ordner mit diesem Namen.");
            return;
        }
        await Run(() => Task.Run(() => vault!.Export(entry, target)),
            "Unverschlüsselte Kopie exportiert. Sie ist im Explorer sichtbar.");
    }

    private async Task RemoveEntry()
    {
        if (tree?.SelectedNode?.Tag is not VaultEntry entry)
        {
            ShowError("Wähle eine Datei oder einen Ordner aus.");
            return;
        }
        if (MessageBox.Show(this, "Diesen Eintrag samt Unterordnern endgültig aus dem Tresor entfernen?\n\n" + entry.Path,
            Program.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes ||
            vault is null)
            return;
        await Run(async () =>
        {
            await Task.Run(() => vault!.Remove(entry));
            RefreshTree();
        }, "Eintrag aus dem Tresor entfernt.");
    }

    private async Task Backup()
    {
        using var picker = new SaveFileDialog
        {
            Title = "Verschlüsselte Sicherung speichern", Filter = "Encoder-Sicherung (*.encvault)|*.encvault",
            FileName = $"Encoder-Sicherung-{DateTime.Now:yyyy-MM-dd-HHmm}.encvault",
            OverwritePrompt = false, DefaultExt = "encvault", AddToRecent = false
        };
        if (picker.ShowDialog(this) != DialogResult.OK || vault is null)
            return;
        await Run(() => Task.Run(() => vault!.Backup(picker.FileName)), "Verschlüsselte Sicherung erstellt.");
    }

    private async Task Restore()
    {
        using var picker = new OpenFileDialog
        {
            Title = "Encoder-Sicherung öffnen", Filter = "Encoder-Sicherung (*.encvault)|*.encvault",
            AddToRecent = false
        };
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;
        using var dialog = new Form
        {
            Text = "Passwort für die Sicherung", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(408, 115), Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false
        };
        var password = PasswordBox();
        password.Location = new Point(15, 14);
        var confirm = new Button { Text = "Wiederherstellen", DialogResult = DialogResult.OK,
            Location = new Point(15, 54), AutoSize = true };
        dialog.Controls.Add(password);
        dialog.Controls.Add(confirm);
        dialog.AcceptButton = confirm;
        passwordDialog = dialog;
        DialogResult result = dialog.ShowDialog(this);
        passwordDialog = null;
        string secret = password.Text;
        password.Clear();
        if (result != DialogResult.OK)
            return;
        await Run(async () =>
        {
            await Task.Run(() => Vault.Restore(Program.VaultPath, picker.FileName, secret));
            ShowLocked();
        }, "Sicherung wiederhergestellt. Entsperre sie mit dem bisherigen Tresor-Passwort.");
    }

    private void VaultDragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = !busy && vault is not null && e.Data?.GetDataPresent(DataFormats.FileDrop) == true
            ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void VaultDragDrop(object? sender, DragEventArgs e)
    {
        if (!busy && vault is not null && e.Data?.GetData(DataFormats.FileDrop) is string[] files)
            await Import(files);
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);

    private static Label LabelText(string text, int size, FontStyle weight = FontStyle.Regular,
        DockStyle dock = DockStyle.None, int height = 28) =>
        new() { Text = text, AutoSize = dock == DockStyle.None, Dock = dock, Height = height,
            ForeColor = Foreground, Font = new Font("Segoe UI", size, weight), Margin = new(0, 0, 0, 8) };

    private static TextBox PasswordBox() => new()
    {
        UseSystemPasswordChar = true, Width = 370, PlaceholderText = "Passwort", Margin = new(0, 3, 0, 8),
        MaxLength = 512, AccessibleName = "Tresor-Passwort"
    };

    private static Button Button(string text, EventHandler click, bool primary = false)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, Height = 38, Padding = new(7, 0, 7, 0),
            FlatStyle = FlatStyle.Flat, BackColor = primary ? Accent : Surface,
            ForeColor = primary ? Background : Foreground, Cursor = Cursors.Hand, Margin = new(0, 2, 8, 2)
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(63, 83, 106);
        button.Click += click;
        return button;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Tick;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    private static uint IdleMilliseconds()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.Tick) : 0;
    }
}
