using Encoder.Core;

namespace Encoder.App;

internal sealed class RelocateDialog : Form
{
    private readonly TextBox name = new() { Dock = DockStyle.Fill, AccessibleName = "Name", MaxLength = 255 };
    private readonly ComboBox folder = new()
    {
        Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Zielordner"
    };

    internal string EntryName => name.Text;
    internal string FolderPath => ((DirectoryChoice)folder.SelectedItem!).Path;

    internal RelocateDialog(VaultEntry entry, IEnumerable<VaultEntry> entries)
    {
        Text = "Umbenennen oder verschieben";
        ClientSize = new Size(490, 170);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        Font = new Font("Segoe UI", 10);

        int slash = entry.Path.LastIndexOf('/');
        string parent = slash < 0 ? "" : entry.Path[..slash];
        name.Text = entry.Path[(slash + 1)..];
        folder.Items.Add(new DirectoryChoice(""));
        foreach (VaultEntry target in entries.Where(item => item.Blob is null)
            .OrderBy(item => item.Path, StringComparer.CurrentCultureIgnoreCase))
        {
            if (entry.Blob is null && (target.Path.Equals(entry.Path, StringComparison.OrdinalIgnoreCase) ||
                target.Path.StartsWith(entry.Path + "/", StringComparison.OrdinalIgnoreCase)))
                continue;
            folder.Items.Add(new DirectoryChoice(target.Path));
        }
        folder.SelectedIndex = 0;
        for (int i = 0; i < folder.Items.Count; i++)
            if (((DirectoryChoice)folder.Items[i]).Path.Equals(parent, StringComparison.OrdinalIgnoreCase))
                folder.SelectedIndex = i;

        var save = new Button { Text = "Speichern", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, AutoSize = true };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        actions.Controls.Add(cancel);
        actions.Controls.Add(save);

        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(12), ColumnCount = 1 };
        fields.Controls.Add(new Label { Text = "Name", AutoSize = true });
        fields.Controls.Add(name);
        fields.Controls.Add(new Label { Text = "Zielordner", AutoSize = true });
        fields.Controls.Add(folder);
        fields.Controls.Add(actions);
        Controls.Add(fields);
        AcceptButton = save;
        CancelButton = cancel;
    }

    private sealed record DirectoryChoice(string Path)
    {
        public override string ToString() => Path.Length == 0 ? "Tresor" : "Tresor / " + Path.Replace("/", " / ");
    }
}
