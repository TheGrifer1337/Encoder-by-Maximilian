using System.Diagnostics;
using System.Drawing.Imaging;
using Microsoft.Web.WebView2.WinForms;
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

            CreateTestVideo(Path.Combine(nested, "Kurzvideo.mp4"));
            CreateTestVideo(Path.Combine(nested, "Kurzvideo.mov"));
            const string portraitName = "Hochkant.mp4";
            const string rotatedName = "Hochkant mit Drehung.mov";
            CreateTestVideo(Path.Combine(nested, portraitName), "540x960");
            string unrotated = Path.Combine(temp, "Querformat.mov");
            CreateTestVideo(unrotated, "960x540");
            RunFfmpeg("-display_rotation:v:0", "90", "-i", unrotated, "-c", "copy", Path.Combine(nested, rotatedName));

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
                        var updateStatus = ControlsIn(window).OfType<Label>().Single(label => label.Name == "UpdateStatus");
                        var updateButton = FindButton(window, "Nach Updates suchen");
                        Check(updateButton.Visible && updateButton.Enabled, "Update-Knopf ist bei gesperrtem Tresor verfügbar.");
                        updateStatus.Text = "";
                        updateButton.PerformClick();
                        Check(updateStatus.Text == "Updates sind nach der Installation verfügbar.",
                            "Ein Klick auf den Update-Knopf startet die Prüfung.");

                        await Unlock(window);
                        Check(updateButton.Visible, "Update-Knopf bleibt nach dem Entsperren sichtbar.");
                        OpenFolder(window, "Fotos");
                        OpenFolder(window, "Unterordner");
                        Check(List(window).Items.Count == 6, "Ordner zeigt Bilder und alle Videos an.");
                        FindButton(window, "Nach oben").PerformClick();
                        Check(List(window).Items.Count == 1, "Zurück zum übergeordneten Ordner.");
                        OpenFolder(window, "Unterordner");

                        var view = ControlsIn(window).OfType<ComboBox>().Single(box => box.Name == "MediaSize");
                        view.SelectedIndex = 3;
                        await CheckWeb(window, "document.querySelectorAll('figure img').length===2 && " +
                            "Array.from(document.querySelectorAll('button[title^=Hochkant] canvas')).length===2 && " +
                            "Array.from(document.querySelectorAll('button[title^=Hochkant] canvas')).every(c=>c.height>c.width) && " +
                            "document.querySelector('main').style.getPropertyValue('--tile')==='225'",
                            "Bild- und Video-Miniaturen in der großen Ansicht");
                        view.SelectedIndex = 1;
                        await CheckWeb(window, "document.querySelector('main').style.getPropertyValue('--tile')==='100'",
                            "Kleine Symbolgröße");
                        view.SelectedIndex = 0;
                        Select(window, "Kurzvideo.mp4");
                        FindButton(window, "Öffnen").PerformClick();
                        var player = window.OwnedForms.OfType<VideoWindow>().Single();
                        await CheckWeb(player, "document.querySelector('video').readyState >= 2 && " +
                            "document.querySelector('video').videoWidth === 128", "MP4 wird direkt im Programm dekodiert");
                        Select(window, "Kurzvideo.mov");
                        FindButton(window, "Öffnen").PerformClick();
                        var mov = window.OwnedForms.OfType<VideoWindow>().Single(form => form != player);
                        await CheckWeb(mov, "document.querySelector('video').readyState >= 2 && " +
                            "document.querySelector('video').videoWidth === 128", "MOV mit H.264 wird dekodiert");
                        await CheckPortrait(window, portraitName);
                        await CheckPortrait(window, rotatedName);
                        var originalBounds = mov.Bounds;
                        var web = ControlsIn(mov).OfType<WebView2>().Single().CoreWebView2;
                        await web.ExecuteScriptAsync("document.getElementById('fullscreen').click()");
                        await CheckWeb(mov, "document.getElementById('fullscreen').getAttribute('aria-pressed')==='true'",
                            "Die Vollbild-Schaltfläche aktiviert den Vollbildmodus");
                        Check(mov.FormBorderStyle == FormBorderStyle.None && mov.Bounds == Screen.FromControl(mov).Bounds,
                            "Das MOV-Fenster füllt den Bildschirm randlos aus.");
                        await web.ExecuteScriptAsync("document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape'}))");
                        await CheckWeb(mov, "document.getElementById('fullscreen').getAttribute('aria-pressed')==='false'",
                            "Escape beendet den Vollbildmodus");
                        Check(mov.FormBorderStyle == FormBorderStyle.Sizable && mov.Bounds == originalBounds,
                            "Das MOV-Fenster erhält seine ursprüngliche Größe zurück.");
                        await web.ExecuteScriptAsync("document.getElementById('fullscreen').click()");
                        await CheckWeb(mov, "document.getElementById('fullscreen').getAttribute('aria-pressed')==='true'",
                            "Vollbild kann erneut geöffnet werden");

                        ImageWindow[] beforeLock = OpenImages(window);
                        FindButton(window, "Sperren").PerformClick();
                        Check(beforeLock.All(image => image.IsDisposed) && window.OwnedForms.Length == 0,
                            "Sperren schließt und entsorgt beide Bildfenster.");
                        Check(player.IsDisposed && mov.IsDisposed, "Sperren schließt auch das Vollbildvideo.");
                        Check(Locked(window), "Sperren zeigt das Passwortfeld und keinen Ordnerinhalt.");

                        await Unlock(window);
                        OpenFolder(window, "Fotos");
                        OpenFolder(window, "Unterordner");
                        ImageWindow[] beforeExit = OpenImages(window);
                        Select(window, "Kurzvideo.mp4");
                        FindButton(window, "Öffnen").PerformClick();
                        var videoAtExit = window.OwnedForms.OfType<VideoWindow>().Single();
                        window.Close();
                        Check(beforeExit.All(image => image.IsDisposed), "Programmende schließt und entsorgt beide Bildfenster.");
                        Check(videoAtExit.IsDisposed, "Programmende schließt auch das Videofenster.");
                        finished = true;
                    }
                    catch (Exception ex) { failure = ex; }
                    finally
                    {
                        if (!window.IsDisposed)
                            window.Close();
                    }
                };
                using var watchdog = new System.Windows.Forms.Timer { Interval = 90_000 };
                watchdog.Tick += (_, _) =>
                {
                    failure = new TimeoutException("Der Fenstertest wurde nicht innerhalb von 90 Sekunden abgeschlossen.");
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
                Check(reopened.Entries.Count == 8, "Schließen und Sperren erhalten den Tresorinhalt.");
            Console.WriteLine("MP4- und MOV-Wiedergabe einschließlich Hochkantformat, Drehmetadaten, Miniaturen und Vollbild sind geprüft.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally { Directory.Delete(temp, true); }
    }

    private static void CreateTestVideo(string path, string size = "128x96") =>
        RunFfmpeg("-f", "lavfi", "-i", $"testsrc2=s={size}:r=24:d=2",
            "-c:v", "libx264", "-pix_fmt", "yuv420p", path);

    private static void RunFfmpeg(params string[] args)
    {
        var arguments = new ProcessStartInfo("ffmpeg") { UseShellExecute = false };
        arguments.ArgumentList.Add("-v");
        arguments.ArgumentList.Add("error");
        foreach (string argument in args)
            arguments.ArgumentList.Add(argument);
        using var ffmpeg = Process.Start(arguments)!;
        if (!ffmpeg.WaitForExit(15000) || ffmpeg.ExitCode != 0)
            throw new InvalidOperationException("Testvideo konnte nicht erzeugt werden.");
    }

    private static async Task CheckPortrait(MainWindow window, string name)
    {
        Select(window, name);
        FindButton(window, "Öffnen").PerformClick();
        var portrait = window.OwnedForms.OfType<VideoWindow>().Single(form => form.Text.StartsWith(name, StringComparison.Ordinal));
        try
        {
            portrait.ClientSize = new Size(480, 340);
            const string fits = "(()=>{const v=document.querySelector('video'); const r=v.getBoundingClientRect(); " +
                "return v.readyState>=2 && v.videoWidth===540 && v.videoHeight===960 && " +
                "getComputedStyle(v).objectFit==='contain' && r.left>=0 && r.top>=0 && " +
                "r.right<=innerWidth+1 && r.bottom<=innerHeight+1 && " +
                "document.documentElement.scrollHeight<=innerHeight+1})()";

            await CheckWeb(portrait, fits, $"{name} passt vollständig ins Videofenster.");
            var web = ControlsIn(portrait).OfType<WebView2>().Single().CoreWebView2;
            await web.ExecuteScriptAsync("const clip=document.querySelector('video'); clip.muted=true; clip.currentTime=0.5; clip.play()");
            await CheckWeb(portrait, "document.querySelector('video').currentTime>0.6",
                $"{name} kann nach dem Springen abgespielt werden.");
            await web.ExecuteScriptAsync("document.getElementById('fullscreen').click()");
            await CheckWeb(portrait, "document.getElementById('fullscreen').getAttribute('aria-pressed')==='true' && " + fits,
                $"{name} passt vollständig ins Vollbild.");
            Check(portrait.Bounds == Screen.FromControl(portrait).Bounds,
                "Das Hochkantvideo wird in einem randlosen Vollbildfenster angezeigt.");
        }
        finally { portrait.Close(); }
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
            if (ControlsIn(window).OfType<ComboBox>().SingleOrDefault(box => box.Name == "MediaSize") is ComboBox view)
            {
                view.SelectedIndex = 0;
                return;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException("Für den entsperrten Tresor wird kein Ordnerbrowser angezeigt.");
    }

    private static void OpenFolder(MainWindow window, string name)
    {
        Select(window, name);
        FindButton(window, "Öffnen").PerformClick();
    }

    private static ImageWindow[] OpenImages(MainWindow window)
    {
        foreach (ListViewItem item in List(window).Items.Cast<ListViewItem>().Where(item => item.Text.EndsWith(".png")))
        {
            item.Selected = true;
            FindButton(window, "Öffnen").PerformClick();
        }

        ImageWindow[] viewers = window.OwnedForms.OfType<ImageWindow>().ToArray();
        Check(viewers.Length == 2 && viewers.All(image => image.Visible), "Beide Bilder öffnen sich im Tresor.");
        return viewers;
    }

    private static void Select(MainWindow window, string name) =>
        List(window).Items.Cast<ListViewItem>().Single(item => item.Text == name).Selected = true;

    private static async Task CheckWeb(Form window, string expression, string scenario)
    {
        for (int attempt = 0; attempt < 120; attempt++)
        {
            if (ControlsIn(window).OfType<WebView2>().FirstOrDefault()?.CoreWebView2 is { } core &&
                core.Source == "https://encoder-vault.invalid/index.html")
            {
                if (await core.ExecuteScriptAsync("(()=>{try{return " + expression + "}catch{return false}})()") == "true")
                    return;
            }
            await Task.Delay(100);
        }
        throw new TimeoutException(scenario);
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
