using System.Runtime.InteropServices;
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
    private readonly string vaultPath;
    private readonly ReleaseUpdate updates;
    private readonly Button updateButton;
    private readonly Label updateStatus;
    private readonly Dictionary<Form, (VaultEntry Entry, string SearchTerm)> viewers = [];
    private TreeView? tree;
    private Label? details;
    private PictureBox? picture;
    private ListView? folderContents;
    private TextBox? searchBox;
    private Control? mediaPanel;
    private VaultMedia? gallery;
    private ComboBox? mediaSize;
    private Label? mediaSizeLabel;
    private VaultEntry? gallerySelection;
    private int viewMode = 2;
    private Button? up;
    private Vault? vault;
    private bool busy;
    private bool checkingUpdates;
    private bool lockPending;
    private bool closePending;
    private long lastActivity;
    private Form? modalDialog;

    public MainWindow(ReleaseUpdate updates, string vaultPath)
    {
        this.vaultPath = vaultPath;
        this.updates = updates;
        Text = Program.Name;
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Icon = (File.Exists(explorer) ? Icon.ExtractAssociatedIcon(explorer) : null)
            ?? Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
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
        var updateArea = new Panel { Dock = DockStyle.Right, Width = 365 };
        updateButton = Button("Nach Updates suchen", async (_, _) =>
        {
            if (updates.IsReady)
                Close();
            else
                await CheckForUpdates();
        }, primary: true);
        updateButton.AutoSize = false;
        updateButton.Dock = DockStyle.Top;
        updateStatus = new Label
        {
            Name = "UpdateStatus", Dock = DockStyle.Fill, ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true, Text = $"Version {Program.Version.ToString(3)}"
        };
        updateArea.Controls.Add(updateStatus);
        updateArea.Controls.Add(updateButton);
        header.Controls.Add(LabelText(Program.Name, 22, FontStyle.Bold, DockStyle.Top, 42));
        header.Controls.Add(logo);
        header.Controls.Add(updateArea);
        status.ForeColor = Muted;
        Controls.Add(content);
        Controls.Add(status);
        Controls.Add(header);
        ShowLocked();
        Shown += async (_, _) => await CheckForUpdates();
        FormClosing += (_, e) =>
        {
            CloseMedia();
            if (busy)
            {
                closePending = true;
                content.Visible = false;
                status.Text = $"{Program.Name} wird nach dem laufenden Vorgang geschlossen.";
                e.Cancel = true;
                return;
            }
            ReleaseSession();
        };
        Disposed += (_, _) =>
        {
            closing.Cancel();
            autoLock.Dispose();
            SystemEvents.SessionSwitch -= SessionSwitch;
            ReleaseSession();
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

    private async Task CheckForUpdates()
    {
        if (checkingUpdates || updates.IsReady)
            return;

        checkingUpdates = true;
        updateButton.Enabled = false;
        updateStatus.Text = "Updates werden geprüft …";
        var progress = new Progress<Version>(version =>
        {
            if (checkingUpdates && !Disposing && !IsDisposed && !updates.IsReady)
                updateStatus.Text = $"Version {version} wird heruntergeladen …";
        });
        try
        {
            string result = await updates.Check(closing.Token, progress);
            if (!Disposing && !IsDisposed)
            {
                updateStatus.Text = result;
                updateButton.Text = updates.IsReady ? "Jetzt aktualisieren" : "Nach Updates suchen";
            }
        }
        finally
        {
            checkingUpdates = false;
            if (!Disposing && !IsDisposed)
                updateButton.Enabled = true;
        }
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
        bool exists = Vault.Exists(vaultPath) || Directory.Exists(vaultPath);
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
                vault = await Task.Run(() => exists ? Vault.Open(vaultPath, secret) :
                    Vault.Create(vaultPath, secret));
                if (!lockPending && !closePending)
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
        toolbar.Controls.Add(Button("Öffnen", (_, _) => OpenEntry(SelectedEntry(), SearchTerm)));
        toolbar.Controls.Add(Button("Exportieren", async (_, _) => await Export()));
        toolbar.Controls.Add(Button("Umbenennen / Verschieben", async (_, _) => await RelocateEntry()));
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
        folderContents = new ListView
        {
            Name = "FolderContents", Dock = DockStyle.Fill, View = View.Details, BorderStyle = BorderStyle.None,
            BackColor = Surface, ForeColor = Foreground, FullRowSelect = true, MultiSelect = false,
            HideSelection = false, AccessibleName = "Ordnerinhalt"
        };
        folderContents.Columns.Add("Name", 245);
        folderContents.Columns.Add("Typ", 80);
        folderContents.Columns.Add("Größe", 110, HorizontalAlignment.Right);
        folderContents.Resize += (sender, _) =>
        {
            var list = (ListView)sender!;
            list.Columns[0].Width = Math.Max(100, list.ClientSize.Width - 210);
        };
        folderContents.ItemActivate += (_, _) => OpenEntry(SelectedEntry(), SearchTerm);

        var location = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new(8, 6, 8, 6) };
        up = Button("Nach oben", (_, _) => OpenParent());
        up.Dock = DockStyle.Left;
        details = LabelText("Tresor", 11, FontStyle.Regular, DockStyle.Fill);
        details.Padding = new(12, 0, 0, 0);
        details.TextAlign = ContentAlignment.MiddleLeft;
        details.AutoEllipsis = true;
        details.ForeColor = Muted;
        mediaSize = new ComboBox
        {
            Name = "MediaSize", Dock = DockStyle.Right, Width = 90, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Symbolgröße"
        };
        mediaSize.Items.AddRange(["Liste", "Klein", "Mittel", "Groß"]);
        mediaSize.SelectedIndex = viewMode;
        mediaSize.SelectedIndexChanged += (_, _) =>
        {
            viewMode = mediaSize.SelectedIndex;
            ShowSelection();
        };
        mediaSizeLabel = new Label
        {
            Text = "Ansicht", Dock = DockStyle.Right, Width = 62, TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Muted
        };
        location.Controls.Add(details);
        location.Controls.Add(mediaSizeLabel);
        location.Controls.Add(mediaSize);
        location.Controls.Add(up);
        searchBox = new TextBox
        {
            Name = "VaultSearch", Dock = DockStyle.Top, PlaceholderText = "Tresor durchsuchen …",
            AccessibleName = "Tresor durchsuchen", MaxLength = 255
        };
        searchBox.TextChanged += (_, _) => ShowSelection();
        searchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                searchBox.Clear();
                e.SuppressKeyPress = true;
            }
        };
        split.Panel1.Controls.Add(tree);
        split.Panel1.Controls.Add(searchBox);
        mediaPanel = split.Panel2;
        split.Panel2.Controls.Add(folderContents);
        split.Panel2.Controls.Add(picture);
        split.Panel2.Controls.Add(location);
        content.Controls.Add(split);
        content.Controls.Add(toolbar);

        tree.AfterSelect += (_, e) =>
        {
            if (e.Action is TreeViewAction.ByKeyboard or TreeViewAction.ByMouse && searchBox.TextLength != 0)
                searchBox.Clear();
            else
                ShowSelection();
        };
        tree.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Node?.Tag is VaultEntry { Blob: not null } image)
                OpenEntry(image);
        };
        tree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                OpenEntry(tree.SelectedNode?.Tag as VaultEntry);
                e.SuppressKeyPress = true;
            }
        };
        tree.AfterExpand += (_, _) => lastActivity = Environment.TickCount64;
        tree.AfterCollapse += (_, _) => lastActivity = Environment.TickCount64;
        folderContents.SelectedIndexChanged += (_, _) => lastActivity = Environment.TickCount64;

        foreach (Control dropTarget in new Control[] { tree, picture, folderContents })
        {
            dropTarget.AllowDrop = true;
            dropTarget.DragEnter += VaultDragEnter;
            dropTarget.DragDrop += VaultDragDrop;
        }
        RefreshTree();
    }

    private void ResetContent()
    {
        CloseGallery();
        ClearImage();
        var previous = content.Controls.Cast<Control>().ToArray();
        content.Controls.Clear();
        foreach (Control control in previous)
            control.Dispose();
        tree = null;
        picture = null;
        folderContents = null;
        searchBox = null;
        mediaPanel = null;
        mediaSize = null;
        mediaSizeLabel = null;
        up = null;
        details = null;
        AcceptButton = null;
    }

    private VaultEntry? SelectedEntry()
    {
        if (gallery is not null && gallerySelection is not null)
            return gallerySelection;
        if (folderContents is { Visible: true } list && list.SelectedItems.Count != 0)
            return list.SelectedItems[0].Tag as VaultEntry;
        return SearchTerm.Length == 0 ? tree?.SelectedNode?.Tag as VaultEntry : null;
    }

    private string SearchTerm => searchBox?.Text.Trim() ?? "";

    private void RefreshTree(string? focusPath = null)
    {
        if (tree is null || vault is null || lockPending || closePending)
            return;

        string selectedPath = focusPath ?? tree.SelectedNode?.Name ?? "";
        var root = new TreeNode("Tresor") { Name = "" };
        var nodes = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase) { [""] = root };
        tree.BeginUpdate();
        try
        {
            tree.Nodes.Clear();
            tree.Nodes.Add(root);
            foreach (VaultEntry entry in vault.Entries.OrderBy(e => e.Path.Count(ch => ch == '/'))
                .ThenBy(e => e.Blob is not null).ThenBy(e => e.Path, StringComparer.CurrentCultureIgnoreCase))
            {
                int separator = entry.Path.LastIndexOf('/');
                var node = new TreeNode(entry.Path[(separator + 1)..]) { Name = entry.Path, Tag = entry };
                string parent = separator < 0 ? "" : entry.Path[..separator];
                nodes[parent].Nodes.Add(node);
                nodes.Add(entry.Path, node);
            }

            root.Expand();
            while (!nodes.ContainsKey(selectedPath))
            {
                int separator = selectedPath.LastIndexOf('/');
                selectedPath = separator < 0 ? "" : selectedPath[..separator];
            }
            tree.SelectedNode = nodes[selectedPath];
            tree.SelectedNode.EnsureVisible();
        }
        finally { tree.EndUpdate(); }
        ShowSelection();
    }

    private void ShowSelection()
    {
        if (vault is null || lockPending || closePending || tree?.SelectedNode is not TreeNode node)
            return;

        lastActivity = Environment.TickCount64;
        CloseGallery();
        ClearImage();
        string query = SearchTerm;
        up!.Enabled = node.Parent is not null || query.Length != 0;
        if (query.Length != 0)
        {
            picture!.Visible = mediaSize!.Visible = mediaSizeLabel!.Visible = false;
            folderContents!.Visible = true;
            AddRows(vault.Entries.Where(item => item.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.Path, StringComparer.CurrentCultureIgnoreCase), showPath: true);
            details!.Text = $"Suchergebnisse ({folderContents.Items.Count})";
            return;
        }
        bool isDirectory = node.Tag is not VaultEntry { Blob: not null };
        mediaSize!.Visible = isDirectory;
        mediaSizeLabel!.Visible = isDirectory;
        if (node.Tag is not VaultEntry { Blob: not null } entry)
        {
            picture!.Visible = false;
            folderContents!.Visible = viewMode == 0;
            details!.Text = node.Parent is null ? "Tresor" : "Tresor / " + node.Name.Replace("/", " / ");
            if (viewMode != 0)
            {
                var entries = node.Nodes.Cast<TreeNode>().Select(child => child.Tag).OfType<VaultEntry>().ToArray();
                var view = new VaultMedia(vault, entries, viewMode switch { 1 => 100, 2 => 150, _ => 225 });
                gallery = view;
                view.EntrySelected += (selected, open) =>
                {
                    if (busy || lockPending || closePending || gallery != view)
                        return;
                    lastActivity = Environment.TickCount64;
                    gallerySelection = selected;
                    if (open)
                        OpenEntry(selected);
                };
                view.PreviewUnavailable += () =>
                {
                    if (gallery != view)
                        return;
                    BeginInvoke(() =>
                    {
                        if (gallery == view && mediaSize is not null)
                        {
                            mediaSize.SelectedIndex = 0;
                            status.Text = "Miniaturen sind momentan nicht verfügbar. Ordner können in der Liste geöffnet werden.";
                        }
                    });
                };
                mediaPanel!.Controls.Add(view);
                mediaPanel.Controls.SetChildIndex(view, 1);
                return;
            }
            AddRows(node.Nodes.Cast<TreeNode>().Select(child => child.Tag).OfType<VaultEntry>(), showPath: false);
            return;
        }

        folderContents!.Visible = false;
        picture!.Visible = true;
        details!.Text = $"{entry.Path}  ·  {entry.Length:N0} Bytes";
        if (!VaultImages.Supports(entry))
            return;

        try { picture.Image = VaultImages.Load(vault, entry); }
        catch (Exception ex) when (VaultImages.IsReadError(ex)) { details.Text = ex.Message; }
    }

    private void AddRows(IEnumerable<VaultEntry> entries, bool showPath)
    {
        var list = folderContents!;
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (VaultEntry item in entries)
            {
                string kind = item.Blob is null ? "Ordner" : VaultImages.Supports(item) ? "Bild" :
                    VaultMedia.VideoType(item) is not null ? "Video" : PdfWindow.Supports(item) ? "PDF" : "Datei";
                string size = item.Blob is null ? "" : $"{item.Length:N0} B";
                string name = showPath ? item.Path : item.Path[(item.Path.LastIndexOf('/') + 1)..];
                list.Items.Add(new ListViewItem([name, kind, size]) { Tag = item });
            }
        }
        finally { list.EndUpdate(); }
    }

    private void OpenParent()
    {
        if (SearchTerm.Length != 0)
        {
            searchBox!.Clear();
            return;
        }
        if (tree?.SelectedNode?.Parent is TreeNode parent)
        {
            tree.SelectedNode = parent;
            ((Control?)gallery ?? folderContents)?.Focus();
        }
    }

    private void OpenEntry(VaultEntry? entry, string searchTerm = "")
    {
        if (busy || lockPending || closePending || vault is null || entry is null)
            return;

        lastActivity = Environment.TickCount64;
        if (entry.Blob is not Guid id)
        {
            if (tree!.Nodes.Find(entry.Path, true).FirstOrDefault() is TreeNode folder)
            {
                searchBox?.Clear();
                tree.SelectedNode = folder;
                folder.Expand();
                ((Control?)gallery ?? folderContents)?.Focus();
            }
            return;
        }

        bool video = VaultMedia.VideoType(entry) is not null;
        bool pdf = PdfWindow.Supports(entry);
        if (!video && !pdf && !VaultImages.Supports(entry))
        {
            status.Text = "Für diesen Dateityp gibt es keine Ansicht im Tresor.";
            return;
        }

        Form? open = viewers.FirstOrDefault(viewer => viewer.Value.Entry.Blob == id).Key;
        if (open is not null)
        {
            viewers[open] = (entry, searchTerm);
            open.Activate();
            return;
        }

        try
        {
            Form window = video
                ? new VideoWindow(vault, entry)
                : pdf ? new PdfWindow(vault, entry)
                : new ImageWindow(entry.Path, VaultImages.Load(vault, entry));
            ShowViewer(window, entry, searchTerm);
        }
        catch (Exception ex) when (VaultImages.IsReadError(ex)) { ShowError(ex.Message); }
    }

    private void ShowViewer(Form window, VaultEntry entry, string searchTerm)
    {
        if (window is ImageWindow imageWindow)
            imageWindow.Navigate += direction => NavigateMedia(window, direction);
        else if (window is VideoWindow videoWindow)
            videoWindow.Navigate += direction => NavigateMedia(window, direction);
        viewers.Add(window, (entry, searchTerm));
        window.FormClosed += (_, _) => viewers.Remove(window);
        window.Activated += (_, _) => lastActivity = Environment.TickCount64;
        try { window.Show(this); }
        catch
        {
            viewers.Remove(window);
            window.Dispose();
            throw;
        }
    }

    private void NavigateMedia(Form window, int direction)
    {
        if (busy || lockPending || closePending || vault is null || !viewers.TryGetValue(window, out var viewer))
            return;

        lastActivity = Environment.TickCount64;
        var (current, searchTerm) = viewer;
        int separator = current.Path.LastIndexOf('/');
        string folderPrefix = current.Path[..(separator + 1)];
        var media = vault.Entries.Where(item => VaultImages.Supports(item) || VaultMedia.VideoType(item) is not null)
            .Where(item => searchTerm.Length != 0
                ? item.Path.Contains(searchTerm, StringComparison.OrdinalIgnoreCase)
                : item.Path.LastIndexOf('/') == separator &&
                  item.Path.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Path, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        int index = Array.FindIndex(media, item => item.Blob == current.Blob);
        if (index < 0)
            return;

        string? error = null;
        for (int next = index + direction; next >= 0 && next < media.Length; next += direction)
        {
            VaultEntry entry = media[next];
            try
            {
                if (VaultImages.Supports(entry))
                {
                    Bitmap image = VaultImages.Load(vault, entry);
                    if (window is ImageWindow imageWindow)
                        imageWindow.DisplayImage(entry.Path, image);
                    else
                        SwitchViewer(window, new ImageWindow(entry.Path, image), entry, searchTerm);
                }
                else if (window is VideoWindow videoWindow)
                    videoWindow.DisplayVideo(vault, entry);
                else
                    SwitchViewer(window, new VideoWindow(vault, entry), entry, searchTerm);
            }
            catch (Exception ex) when (VaultImages.IsReadError(ex))
            {
                error = ex.Message;
                continue;
            }
            if (viewers.ContainsKey(window))
                viewers[window] = (entry, searchTerm);
            return;
        }

        if (error is not null)
            MessageBox.Show(window, error, Program.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void SwitchViewer(Form current, Form next, VaultEntry entry, string searchTerm)
    {
        next.StartPosition = FormStartPosition.Manual;
        next.Bounds = current is VideoWindow video ? video.WindowedBounds : current.RestoreBounds;
        next.WindowState = current is VideoWindow player ? player.WindowedState : current.WindowState;
        ShowViewer(next, entry, searchTerm);
        current.Close();
    }

    private void ClearImage()
    {
        if (picture?.Image is not Image image)
            return;
        picture.Image = null;
        image.Dispose();
    }

    private void CloseGallery()
    {
        VaultMedia? open = gallery;
        gallery = null;
        gallerySelection = null;
        open?.Dispose();
    }

    private void CloseMedia()
    {
        CloseGallery();
        ClearImage();
        foreach (Form viewer in viewers.Keys.ToArray())
            viewer.Close();
        viewers.Clear();
    }

    private void ReleaseSession()
    {
        CloseMedia();
        vault?.Dispose();
        vault = null;
    }

    private void Lock()
    {
        modalDialog?.Close();
        CloseMedia();
        if (busy)
        {
            lockPending = true;
            content.Visible = false;
            status.Text = "Tresor wird nach dem laufenden Vorgang gesperrt.";
            return;
        }
        if (vault is null && !lockPending)
            return;

        lockPending = false;
        ReleaseSession();
        status.Text = "Tresor gesperrt.";
        ShowLocked();
        content.Visible = true;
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
            if (notice is not null && !lockPending && !closePending)
                status.Text = notice;
        }
        catch (Exception ex)
        {
            if (!lockPending && !closePending)
                ShowError(ex.Message);
        }
        finally
        {
            busy = false;
            UseWaitCursor = false;
            content.Enabled = true;
            lastActivity = Environment.TickCount64;
            if (closePending)
                Close();
            else if (lockPending)
                Lock();
        }
    }

    private Task Import(string[] files) => Run(async () =>
    {
        await Task.Run(() => vault!.Add(files));
        RefreshTree();
    }, "Import abgeschlossen. Vorhandene Originale bleiben an ihrem Speicherort.");

    private async Task Export()
    {
        if (SelectedEntry() is not VaultEntry entry)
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

    private async Task RelocateEntry()
    {
        if (vault is null || SelectedEntry() is not VaultEntry entry)
        {
            ShowError("Wähle eine Datei oder einen Ordner aus.");
            return;
        }

        using var dialog = new RelocateDialog(entry, vault.Entries);
        modalDialog = dialog;
        DialogResult result;
        try { result = dialog.ShowDialog(this); }
        finally { modalDialog = null; }
        if (result != DialogResult.OK || vault is null)
            return;

        string targetFolder = dialog.FolderPath;
        string targetName = dialog.EntryName;
        await Run(async () =>
        {
            string target = await Task.Run(() => vault!.Relocate(entry, targetFolder, targetName));
            CloseViewersFor(entry);
            searchBox!.Clear();
            int slash = target.LastIndexOf('/');
            RefreshTree(slash < 0 ? "" : target[..slash]);
        }, "Eintrag gespeichert.");
    }

    private async Task RemoveEntry()
    {
        if (SelectedEntry() is not VaultEntry entry)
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
            CloseViewersFor(entry);
            RefreshTree();
        }, "Eintrag aus dem Tresor entfernt.");
    }

    private void CloseViewersFor(VaultEntry entry)
    {
        foreach (var (window, (displayed, _)) in viewers.ToArray())
            if (displayed.Path.Equals(entry.Path, StringComparison.OrdinalIgnoreCase) ||
                displayed.Path.StartsWith(entry.Path + "/", StringComparison.OrdinalIgnoreCase))
                window.Close();
    }

    private async Task Backup()
    {
        using var picker = new SaveFileDialog
        {
            Title = "Verschlüsselte Sicherung speichern", Filter = "Ordnern-Sicherung (*.encvault)|*.encvault",
            FileName = $"Ordnern-Sicherung-{DateTime.Now:yyyy-MM-dd-HHmm}.encvault",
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
            Title = "Encoder-Sicherung öffnen", Filter = "Ordnern-Sicherung (*.encvault)|*.encvault",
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
        modalDialog = dialog;
        DialogResult result = dialog.ShowDialog(this);
        modalDialog = null;
        string secret = password.Text;
        password.Clear();
        if (result != DialogResult.OK)
            return;
        await Run(async () =>
        {
            await Task.Run(() => Vault.Restore(vaultPath, picker.FileName, secret));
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
