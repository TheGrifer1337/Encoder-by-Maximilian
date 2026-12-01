using System.Diagnostics;
using System.Security.Principal;

namespace Encoder.App;

internal static class Program
{
    internal const string Name = "Ordnern";
    internal const string UpdateProduct = "Encoder by Maximilian";
    internal static readonly string Data = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), UpdateProduct);
    internal static readonly string VaultPath = Path.Combine(Data, "vault");
    internal static readonly Version Version =
        typeof(Program).Assembly.GetName().Version!;

    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        try
        {
            Directory.CreateDirectory(Data);
            string sid = WindowsIdentity.GetCurrent().User!.Value;
            using var running = new Mutex(true, @"Local\EncoderByMaximilian-" + sid, out bool first);
            if (!first)
            {
                MessageBox.Show($"{Name} ist bereits geöffnet.", Name);
                return;
            }
            var update = new ReleaseUpdate();
            string? installer;
            using (new FileStream(Path.Combine(Data, ".lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            using (var window = new MainWindow(update, VaultPath))
            {
                Application.Run(window);
                installer = update.TakeReadyInstaller();
            }
            if (installer is not null)
                Process.Start(new ProcessStartInfo(installer, "/S /UPDATE") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
