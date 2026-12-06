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

            CreateTestPdf(Path.Combine(nested, "Unterlagen.pdf"));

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
                        Check(List(window).Items.Count == 7, "Ordner zeigt Bilder, Videos und PDF an.");
                        FindButton(window, "Nach oben").PerformClick();
                        Check(List(window).Items.Count == 1, "Zurück zum übergeordneten Ordner.");
                        OpenFolder(window, "Unterordner");

                        var search = ControlsIn(window).OfType<TextBox>().Single(box => box.Name == "VaultSearch");
                        search.Text = "unterlagen.PDF";
                        Check(List(window).Items.Count == 1 && List(window).Items[0].Text.EndsWith("Unterlagen.pdf"),
                            "Die Tresorsuche findet die Datei unabhängig von Groß- und Kleinschreibung.");
                        List(window).Items[0].Selected = true;
                        FindButton(window, "Öffnen").PerformClick();
                        var pdf = window.OwnedForms.OfType<PdfWindow>().Single();
                        var pdfTools = ControlsIn(pdf).OfType<ToolStrip>().Single();
                        var nextPage = pdfTools.Items.OfType<ToolStripButton>().Single(button => button.Text == "Weiter");
                        var pdfStatus = pdfTools.Items.OfType<ToolStripLabel>().Single();
                        await CheckUntil(() =>
                        {
                            if (pdfStatus.Text.Contains("konnte nicht", StringComparison.Ordinal))
                                throw new InvalidOperationException(pdfStatus.Text);
                            return nextPage.Enabled && ControlsIn(pdf).OfType<PictureBox>().Single().Image is not null;
                        }, "Das PDF wird direkt aus dem Tresor gerendert.");
                        nextPage.PerformClick();
                        await CheckUntil(() => pdfTools.Items.OfType<ToolStripLabel>().Single().Text == "Seite 2 von 2",
                            "Die zweite PDF-Seite ist sichtbar.");
                        pdf.Close();
                        search.Clear();

                        var view = ControlsIn(window).OfType<ComboBox>().Single(box => box.Name == "MediaSize");
                        view.SelectedIndex = 3;
                        await CheckWeb(window, "document.querySelectorAll('button[title^=Hochkant]').length===2",
                            "Beide Hochkantvideos stehen in der Galerie.");
                        var galleryWeb = ControlsIn(window).OfType<WebView2>().Single().CoreWebView2;
                        await galleryWeb.ExecuteScriptAsync("document.querySelectorAll('button[title^=Hochkant]')[1].scrollIntoView({block:'nearest'})");
                        await CheckWeb(window, "document.querySelectorAll('figure img').length===2 && " +
                            "Array.from(document.querySelectorAll('button[title^=Hochkant] canvas')).length===2 && " +
                            "Array.from(document.querySelectorAll('button[title^=Hochkant] canvas')).every(c=>c.height>c.width) && " +
                            "document.querySelector('main').style.getPropertyValue('--tile')==='225'",
                            "Bild- und Video-Miniaturen in der großen Ansicht", attempts: 230);
                        await galleryWeb.ExecuteScriptAsync("document.querySelector('button[title=\"Bild A.png\"]')" +
                            ".dispatchEvent(new MouseEvent('dblclick',{bubbles:true}))");
                        await CheckUntil(() => window.OwnedForms.OfType<ImageWindow>().Any(),
                            "Doppelklick auf ein Galeriebild öffnet die Großansicht.");
                        var imageViewer = window.OwnedForms.OfType<ImageWindow>().Single();
                        var displayed = ControlsIn(imageViewer).OfType<PictureBox>().Single();
                        Image first = displayed.Image!;
                        PressArrow(imageViewer, Keys.Left);
                        Check(ReferenceEquals(displayed.Image, first), "Vor dem ersten Bild bleibt die Ansicht stehen.");
                        PressArrow(imageViewer, Keys.Right);
                        Check(imageViewer.Text.StartsWith("Bild B.png", StringComparison.Ordinal) &&
                            !ReferenceEquals(displayed.Image, first) && window.OwnedForms.OfType<ImageWindow>().Single() == imageViewer,
                            "Rechts öffnet das nächste Bild im selben Fenster.");
                        PressArrow(imageViewer, Keys.Left);
                        Check(imageViewer.Text.StartsWith("Bild A.png", StringComparison.Ordinal),
                            "Links öffnet das vorherige Bild.");
                        PressArrow(imageViewer, Keys.Right);
                        PressArrow(imageViewer, Keys.Right);
                        var galleryPlayer = window.OwnedForms.OfType<VideoWindow>().Single();
                        string firstVideoTitle = galleryPlayer.Text;
                        Check(imageViewer.IsDisposed, "Rechts wechselt vom letzten Bild zum ersten Video.");
                        await CheckWeb(galleryPlayer, "document.querySelector('video').readyState >= 2",
                            "Das erste Video wird beim Blättern geladen.");
                        await SendPlayerArrow(galleryPlayer, "ArrowRight");
                        await CheckUntil(() => galleryPlayer.Text != firstVideoTitle,
                            "Rechts im Web-Videoplayer öffnet das nächste Video im selben Fenster.");
                        await CheckWeb(galleryPlayer, "document.querySelector('video').readyState >= 2",
                            "Das nächste Video wird beim Blättern geladen.");
                        await SendPlayerArrow(galleryPlayer, "ArrowLeft");
                        await CheckUntil(() => galleryPlayer.Text == firstVideoTitle,
                            "Links im Web-Videoplayer kehrt zum ersten Video zurück.");
                        await CheckWeb(galleryPlayer, "document.querySelector('video').readyState >= 2",
                            "Das vorherige Video wird beim Blättern geladen.");
                        await SendPlayerArrow(galleryPlayer, "ArrowLeft");
                        await CheckUntil(() => galleryPlayer.IsDisposed &&
                            window.OwnedForms.OfType<ImageWindow>().SingleOrDefault()?.Text.StartsWith("Bild B.png", StringComparison.Ordinal) == true,
                            "Links im ersten Video kehrt zum vorherigen Bild zurück.");
                        window.OwnedForms.OfType<ImageWindow>().Single().Close();

                        view.SelectedIndex = 1;
                        await CheckWeb(window, "document.querySelector('main').style.getPropertyValue('--tile')==='100'",
                            "Kleine Symbolgröße");
                        view.SelectedIndex = 0;
                        Select(window, "Kurzvideo.mp4");
                        FindButton(window, "Öffnen").PerformClick();
                        var player = window.OwnedForms.OfType<VideoWindow>().Single();
                        await CheckWeb(player, "document.querySelector('video').readyState >= 2 && " +
                            "document.querySelector('video').videoWidth === 128", "MP4 wird direkt im Programm dekodiert");
                        var videoWeb = ControlsIn(player).OfType<WebView2>().Single().CoreWebView2;
                        await videoWeb.ExecuteScriptAsync("document.getElementById('loop').click(); " +
                            "const zoomControl=document.getElementById('zoom'); zoomControl.value=200; " +
                            "zoomControl.dispatchEvent(new Event('input')); document.getElementById('rotate').click()");
                        await CheckWeb(player, "document.querySelector('video').loop && " +
                            "document.getElementById('zoomValue').value==='200 %' && " +
                            "document.querySelector('video').dataset.rotation==='90' && " +
                            "document.querySelector('video').style.transform.includes('scale(2)')",
                            "Videoplayer aktiviert Dauerschleife, Zoom und Drehung.");
                        await videoWeb.ExecuteScriptAsync("const looping=document.querySelector('video'); " +
                            "looping.muted=true; looping.currentTime=looping.duration-.12; looping.play()");
                        await CheckWeb(player, "(()=>{const v=document.querySelector('video');return !v.paused && v.currentTime<1})()",
                            "Das Video springt in der Dauerschleife zum Anfang zurück.");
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
                        var zoomed = beforeLock[0];
                        var photo = ControlsIn(zoomed).OfType<PictureBox>().Single();
                        int fitWidth = photo.Width;
                        ControlsIn(zoomed).OfType<ToolStrip>().Single().Items.OfType<ToolStripButton>()
                            .Single(button => button.Text == "+").PerformClick();
                        Check(photo.Width > fitWidth, "Foto kann vergrößert werden.");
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
                using var watchdog = new System.Windows.Forms.Timer { Interval = 110_000 };
                watchdog.Tick += (_, _) =>
                {
                    failure = new TimeoutException("Der Fenstertest wurde nicht innerhalb von 110 Sekunden abgeschlossen.");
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
                Check(reopened.Entries.Count == 9, "Schließen und Sperren erhalten den Tresorinhalt.");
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

    private static void CreateTestPdf(string path)
    {
        const string pageStream = "0 0 1 rg 15 15 100 100 re f";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 /Resources << >> >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R >>",
            $"<< /Length {pageStream.Length} >>\nstream\n{pageStream}\nendstream"
        ];
        using var buffer = new MemoryStream();
        void Write(string value) => buffer.Write(System.Text.Encoding.ASCII.GetBytes(value));
        Write("%PDF-1.4\n");
        var offsets = new List<long>();
        foreach (string value in objects)
        {
            offsets.Add(buffer.Position);
            Write($"{offsets.Count} 0 obj\n{value}\nendobj\n");
        }
        long xref = buffer.Position;
        Write($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (long offset in offsets)
            Write($"{offset:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllBytes(path, buffer.ToArray());
    }

    private static async Task CheckUntil(Func<bool> condition, string description)
    {
        for (int attempt = 0; attempt < 120; attempt++)
        {
            if (condition())
                return;
            await Task.Delay(100);
        }
        throw new TimeoutException(description);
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

    private static void PressArrow(ImageWindow window, Keys key)
    {
        const int WmKeyDown = 0x0100;
        var message = Message.Create(window.Handle, WmKeyDown, (IntPtr)(int)key, IntPtr.Zero);
        Check(window.PreProcessMessage(ref message), $"Die Bildansicht verarbeitet {key}.");
    }

    private static Task SendPlayerArrow(VideoWindow window, string key) =>
        ControlsIn(window).OfType<WebView2>().Single().CoreWebView2.ExecuteScriptAsync(
            $"setTimeout(() => document.dispatchEvent(new KeyboardEvent('keydown',{{key:'{key}',cancelable:true}})), 0)");

    private static async Task CheckWeb(Form window, string expression, string scenario, int attempts = 120)
    {
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (ControlsIn(window).OfType<WebView2>().FirstOrDefault()?.CoreWebView2 is { } core &&
                core.Source == "https://encoder-vault.invalid/index.html")
            {
                if (await core.ExecuteScriptAsync("(()=>{try{return " + expression + "}catch{return false}})()") == "true")
                    return;
            }
            await Task.Delay(100);
        }
        if (ControlsIn(window).OfType<WebView2>().FirstOrDefault()?.CoreWebView2 is { } diagnostic)
        {
            string details = await diagnostic.ExecuteScriptAsync(
                "JSON.stringify({view:document.querySelector('main')?.getAttribute('style'), " +
                "cards:[...document.querySelectorAll('button[title]')].map(e=>[e.title,!!e.querySelector('canvas'),!!e.querySelector('img')]), " +
                "video:document.querySelector('video')?.readyState,error:document.querySelector('video')?.error?.code})");
            Console.Error.WriteLine(details);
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
