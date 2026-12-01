using System.Drawing.Imaging;
using Encoder.App;
using Encoder.Core;
using Application = System.Windows.Forms.Application;

internal static class WindowsChecks
{
    private const string Password = "Zeder-glitzert-im-Schnee-65";

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string temp = Path.Combine(Path.GetTempPath(), "Encoder-Windows-" + Guid.NewGuid().ToString("N"));
        try
        {
            string root = Path.Combine(temp, "vault");
            string folder = Path.Combine(temp, "Fotos");
            string nested = Path.Combine(folder, "Unterordner");
            Directory.CreateDirectory(nested);
            using (var bitmap = new Bitmap(4, 4))
            {
                bitmap.Save(Path.Combine(nested, "Bild A.png"), ImageFormat.Png);
                bitmap.Save(Path.Combine(nested, "Bild B.png"), ImageFormat.Png);
            }

            using (Vault vault = Vault.Create(root, Password))
                vault.Add([folder]);

            Exception? failure = null;
            bool finished = false;
            using (var window = new MainWindow(new ReleaseUpdate(), root))
            {
                window.Shown += async (_, _) =>
                {
                    try
                    {
                        await Unlock(window);
                        OpenFolder(window, "Fotos");
                        OpenFolder(window, "Unterordner");
                        Check(List(window).Items.Count == 2, "Ordner zeigt seine Bilder an.");
                        FindButton(window, "Nach oben").PerformClick();
                        Check(List(window).Items.Count == 1, "Zurück zum übergeordneten Ordner.");
                        OpenFolder(window, "Unterordner");

                        ImageWindow[] beforeLock = OpenImages(window);
                        FindButton(window, "Sperren").PerformClick();
                        Check(beforeLock.All(image => image.IsDisposed) && window.OwnedForms.Length == 0,
                            "Sperren schließt und entsorgt beide Bildfenster.");
                        Check(Locked(window), "Sperren zeigt das Passwortfeld und keinen Ordnerinhalt.");

                        await Unlock(window);
                        OpenFolder(window, "Fotos");
                        OpenFolder(window, "Unterordner");
                        ImageWindow[] beforeExit = OpenImages(window);
                        window.Close();
                        Check(beforeExit.All(image => image.IsDisposed), "Programmende schließt und entsorgt beide Bildfenster.");
                        finished = true;
                    }
                    catch (Exception ex) { failure = ex; }
                    finally
                    {
                        if (!window.IsDisposed)
                            window.Close();
                    }
                };
                using var watchdog = new System.Windows.Forms.Timer { Interval = 20_000 };
                watchdog.Tick += (_, _) =>
                {
                    failure = new TimeoutException("Der Fenstertest wurde nicht innerhalb von 20 Sekunden abgeschlossen.");
                    Application.ExitThread();
                };
                watchdog.Start();
                Application.Run(window);
            }

            if (failure is not null)
                throw failure;
            Check(finished, "Fenstertest wurde abgeschlossen.");

            using (var restarted = new MainWindow(new ReleaseUpdate(), root))
                Check(Locked(restarted), "Ein neu gestarteter Tresor verlangt nach dem Passwort.");
            using (Vault reopened = Vault.Open(root, Password))
                Check(reopened.Entries.Count == 4, "Schließen und Sperren erhalten den Tresorinhalt.");
            Console.WriteLine("Ordnernavigation, parallele Bildansichten, Sperren, Programmende und Neustart sind geprüft.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally { Directory.Delete(temp, true); }
    }

    private static bool Locked(MainWindow window) =>
        ControlsIn(window).OfType<TextBox>().Any(box => box.UseSystemPasswordChar) &&
        !ControlsIn(window).OfType<ListView>().Any();

    private static async Task Unlock(MainWindow window)
    {
        ControlsIn(window).OfType<TextBox>().Single(box => box.UseSystemPasswordChar).Text = Password;
        FindButton(window, "Entsperren").PerformClick();
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (ControlsIn(window).OfType<ListView>().Any())
                return;
            await Task.Delay(50);
        }
        throw new TimeoutException("Für den entsperrten Tresor wird kein Ordnerbrowser angezeigt.");
    }

    private static void OpenFolder(MainWindow window, string name)
    {
        ListView list = List(window);
        list.Items.Cast<ListViewItem>().Single(item => item.Text == name).Selected = true;
        FindButton(window, "Öffnen").PerformClick();
    }

    private static ImageWindow[] OpenImages(MainWindow window)
    {
        foreach (ListViewItem item in List(window).Items)
        {
            item.Selected = true;
            FindButton(window, "Öffnen").PerformClick();
        }

        ImageWindow[] viewers = window.OwnedForms.OfType<ImageWindow>().ToArray();
        Check(viewers.Length == 2 && viewers.All(image => image.Visible), "Beide Bilder öffnen sich im Tresor.");
        return viewers;
    }

    private static ListView List(MainWindow window) =>
        ControlsIn(window).OfType<ListView>().Single();

    private static Button FindButton(Control control, string text) =>
        ControlsIn(control).OfType<Button>().Single(button => button.Text == text);

    private static IEnumerable<Control> ControlsIn(Control control) =>
        control.Controls.Cast<Control>().SelectMany(child => ControlsIn(child).Prepend(child));

    private static void Check(bool success, string scenario)
    {
        if (!success)
            throw new InvalidOperationException(scenario);
    }
}
