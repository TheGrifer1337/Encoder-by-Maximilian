using System.Drawing.Imaging;
using System.Net;
using System.Text;
using System.Text.Json;
using Encoder.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Encoder.App;

internal sealed class VaultMedia : UserControl
{
    private const string Origin = "https://encoder-vault.invalid";
    private const string Page = Origin + "/index.html";
    private readonly WebView2 web = new() { Dock = DockStyle.Fill };
    private readonly Label message = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Dictionary<int, List<Stream>> streams = [];
    private readonly Vault vault;
    private readonly VaultEntry[] entries;
    private readonly string html;
    private bool closed;
    private readonly bool player;

    internal event Action<VaultEntry, bool>? EntrySelected;
    internal event Action? PreviewUnavailable;
    internal event Action<bool?>? FullscreenRequested;
    internal event Action<int>? NavigateRequested;
    internal event Action? PlayerLoaded;

    internal void UpdateFullscreenButton(bool fullscreen)
    {
        if (!closed)
            web.CoreWebView2?.PostWebMessageAsString(fullscreen ? "fullscreen:on" : "fullscreen:off");
    }

    internal VaultMedia(Vault vault, VaultEntry[] entries, int size, bool player = false)
    {
        this.vault = vault;
        this.entries = entries;
        this.player = player;
        html = player ? PlayerPage : BuildGallery(entries, size);
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(27, 40, 60);
        ForeColor = Color.WhiteSmoke;
        web.Visible = false;
        message.Text = player ? "Video wird geöffnet …" : "Miniaturen werden geladen …";
        Controls.Add(web);
        Controls.Add(message);
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            var options = new CoreWebView2EnvironmentOptions(
                "--disable-background-networking --disk-cache-size=1 --media-cache-size=1");
            var directory = Path.Combine(Program.Data, "MediaRuntime");
            var environment = await CoreWebView2Environment.CreateAsync(null, directory, options);
            if (closed)
                return;
            var controller = environment.CreateCoreWebView2ControllerOptions();
            controller.IsInPrivateModeEnabled = true;
            await web.EnsureCoreWebView2Async(environment, controller);
            if (closed)
                return;

            var core = web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != Page;
            core.FrameNavigationStarting += (_, args) => args.Cancel = true;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.DownloadStarting += (_, args) => { args.Cancel = true; args.Handled = true; };
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += ResourceRequested;
            core.WebMessageReceived += MessageReceived;
            core.NavigationCompleted += (_, args) =>
            {
                if (!closed && !args.IsSuccess)
                    ShowUnavailable("Die Medienansicht konnte nicht geladen werden.");
                if (!closed && args.IsSuccess && player)
                {
                    PlayerLoaded?.Invoke();
                    if (Form.ActiveForm == FindForm())
                        web.Focus();
                }
            };
            web.Visible = true;
            message.Visible = false;
            core.Navigate(Page);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!closed)
                ShowUnavailable(ex is WebView2RuntimeNotFoundException
                    ? "Für diese Medienansicht wird Microsoft Edge WebView2 Runtime benötigt."
                    : "Die Medienansicht konnte nicht gestartet werden.");
        }
    }

    private void ShowUnavailable(string text)
    {
        web.Visible = false;
        message.Text = text;
        message.Visible = true;
        PreviewUnavailable?.Invoke();
    }

    private void MessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (closed || args.Source != Page)
            return;
        string message = args.TryGetWebMessageAsString();
        if (player)
        {
            if (message == "fullscreen:toggle")
                FullscreenRequested?.Invoke(null);
            else if (message == "fullscreen:exit")
                FullscreenRequested?.Invoke(false);
            else if (message is "navigate:left" or "navigate:right")
                NavigateRequested?.Invoke(message == "navigate:left" ? -1 : 1);
            return;
        }
        string[] fields = message.Split(':');
        if (fields.Length != 2 || !int.TryParse(fields[0], out int index) || (uint)index >= (uint)entries.Length)
            return;
        if (fields[1] == "thumbdone")
        {
            if (streams.Remove(index, out var finished))
                foreach (Stream stream in finished)
                    stream.Dispose();
            return;
        }
        EntrySelected?.Invoke(entries[index], fields[1] == "open");
    }

    private void ResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (sender is not CoreWebView2 core)
            return;
        var env = core.Environment;
        const string noCache = "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff";
        CoreWebView2WebResourceResponse Response(int status, Stream? body = null, string extra = "") =>
            env.CreateWebResourceResponse(body ?? Stream.Null, status, ((HttpStatusCode)status).ToString(),
                extra.Length == 0 ? noCache : noCache + "\r\n" + extra);
        args.Response = Response(404);
        if (closed || args.Request.Method != "GET" || !args.Request.Uri.StartsWith(Origin + "/", StringComparison.Ordinal))
            return;

        if (args.Request.Uri == Page)
        {
            const string pageHeaders = "Content-Type: text/html; charset=utf-8\r\n" +
                "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; " +
                "img-src 'self'; media-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            args.Response = Response(200, new MemoryStream(Encoding.UTF8.GetBytes(html), writable: false), pageHeaders);
            return;
        }

        string[] path = args.Request.Uri[(Origin.Length + 1)..].Split('/');
        if (path.Length != 2 || !int.TryParse(path[1], out int index) || (uint)index >= (uint)entries.Length)
            return;
        var entry = entries[index];
        try
        {
            if (path[0] == "thumb" && VaultImages.Supports(entry))
            {
                args.Response = Response(200, ImageThumbnail(entry), "Content-Type: image/jpeg");
                return;
            }
            if (path[0] != "video" || VideoType(entry) is not string type)
                return;

            string range = args.Request.Headers.Contains("Range") ? args.Request.Headers.GetHeader("Range") : "";
            string common = $"Content-Type: {type}\r\nAccept-Ranges: bytes";
            if (!ReadRange(range, entry.Length, out long start, out long count))
            {
                args.Response = Response(416, extra: $"{common}\r\nContent-Range: bytes */{entry.Length}");
                return;
            }
            string rangeHeader = range.Length == 0 ? "" : $"\r\nContent-Range: bytes {start}-{start + count - 1}/{entry.Length}";
            var stream = vault.OpenRead(entry, start, count);
            if (!streams.TryGetValue(index, out var responses))
                streams.Add(index, responses = []);
            responses.Add(stream);
            args.Response = Response(range.Length == 0 ? 200 : 206, stream,
                $"{common}\r\nContent-Length: {count}{rangeHeader}");
        }
        catch (Exception ex) when (VaultImages.IsReadError(ex))
        {
            args.Response = Response(404);
        }
    }

    private Stream ImageThumbnail(VaultEntry entry)
    {
        using Bitmap source = VaultImages.Load(vault, entry);
        double scale = Math.Min(1, Math.Min(320d / source.Width, 240d / source.Height));
        using var reduced = new Bitmap(source, Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
        var output = new MemoryStream();
        try { reduced.Save(output, ImageFormat.Jpeg); output.Position = 0; return output; }
        catch { output.Dispose(); throw; }
    }

    internal static string? VideoType(VaultEntry entry) => entry.Blob is null ? null :
        Path.GetExtension(entry.Path).ToLowerInvariant() switch
        {
            ".mp4" or ".m4v" => "video/mp4",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            ".ogv" => "video/ogg",
            _ => null
        };

    internal static bool ReadRange(string range, long length, out long start, out long count)
    {
        start = 0;
        count = length;
        if (range.Length == 0)
            return true;
        if (!range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || length == 0)
            return false;
        string[] limits = range[6..].Split('-');
        if (limits.Length != 2)
            return false;
        if (limits[0].Length == 0)
        {
            if (!long.TryParse(limits[1], out long suffix) || suffix <= 0)
                return false;
            count = Math.Min(suffix, length);
            start = length - count;
            return true;
        }
        if (!long.TryParse(limits[0], out start) || start < 0 || start >= length)
            return false;
        long end = length - 1;
        if (limits[1].Length > 0 && (!long.TryParse(limits[1], out end) || end < start))
            return false;
        count = Math.Min(end, length - 1) - start + 1;
        return true;
    }

    private static string BuildGallery(VaultEntry[] entries, int size)
    {
        string json = JsonSerializer.Serialize(entries.Select(e => new
        {
            Name = e.Path[(e.Path.LastIndexOf('/') + 1)..],
            Kind = e.Blob is null ? "Ordner" : VaultImages.Supports(e) ? "Bild" : VideoType(e) is not null ? "Video" : PdfWindow.Supports(e) ? "PDF" : "Datei"
        }));
        return GalleryPage.Replace("/*SIZE*/", size.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("/*ENTRIES*/", json);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closed)
        {
            closed = true;
            web.Dispose();
            foreach (Stream stream in streams.Values.SelectMany(responses => responses))
                stream.Dispose();
            streams.Clear();
        }
        base.Dispose(disposing);
    }

    private const string GalleryPage = """
        <!doctype html><html lang="de"><meta charset="utf-8">
        <style>
        body{margin:0;padding:12px;background:#1b283c;color:#eaf3fd;font:14px "Segoe UI",sans-serif}
        main{display:grid;grid-template-columns:repeat(auto-fill,minmax(calc(var(--tile) * 1px),1fr));gap:10px}
        button{min-width:0;background:#111b2b;color:inherit;border:1px solid #42536a;border-radius:8px;
               padding:5px;text-align:left;cursor:pointer;font:inherit}
        button[aria-pressed=true],button:focus-visible{outline:2px solid #77cdff;outline-offset:-2px}
        figure{height:calc(var(--tile) * .68px);margin:0;display:grid;place-items:center;overflow:hidden;
               background:#23344c;color:#aec4df;font-weight:600;position:relative}
        img,canvas{width:100%;height:100%;object-fit:contain;position:absolute;inset:0}
        .name{display:block;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;padding:5px 2px}
        </style>
        <main></main>
        <script>
        const entries=/*ENTRIES*/;
        const grid=document.querySelector('main');
        grid.style.setProperty('--tile', /*SIZE*/);
        if(!entries.length) grid.textContent='Dieser Ordner ist leer.';
        let selected=null, thumbnailRunning=false;
        const queue=[];
        function nextPreview() {
          if(thumbnailRunning || !queue.length) return;
          const [i,preview]=queue.shift();
          thumbnailRunning=true;
          const video=document.createElement('video');
          video.muted=true;
          video.preload='auto';
          let done=false;
          const finish=()=>{
            if(done) return;
            done=true;
            clearTimeout(watchdog);
            video.removeAttribute('src');
            video.load();
            window.chrome.webview.postMessage(i+':thumbdone');
            thumbnailRunning=false;
            nextPreview();
          };
          const watchdog=setTimeout(finish,8000);
          video.addEventListener('error',finish,{once:true});
          video.addEventListener('loadeddata',()=>{
            if(done) return;
            const canvas=document.createElement('canvas');
            const scale=Math.min(1,320/video.videoWidth,240/video.videoHeight);
            canvas.width=Math.max(1,Math.round(video.videoWidth*scale));
            canvas.height=Math.max(1,Math.round(video.videoHeight*scale));
            canvas.getContext('2d').drawImage(video,0,0,canvas.width,canvas.height);
            preview.replaceChildren(canvas);
            finish();
          },{once:true});
          video.src='/video/'+i;
          video.play().catch(()=>{});
        }
        const observer=new IntersectionObserver(records=>{
          for(const record of records) if(record.isIntersecting){
            observer.unobserve(record.target);
            queue.push([record.target.dataset.index,record.target]);
          }
          nextPreview();
        },{rootMargin:'120px'});
        entries.forEach((entry,i)=>{
          const card=document.createElement('button');
          card.type='button';
          card.title=entry.Name;
          card.setAttribute('aria-pressed','false');
          card.setAttribute('aria-label',entry.Kind+': '+entry.Name);
          const preview=document.createElement('figure');
          preview.textContent=entry.Kind;
          if(entry.Kind==='Bild'){
            const img=document.createElement('img');
            img.alt='';
            img.loading='lazy';
            img.addEventListener('error',()=>img.remove(),{once:true});
            img.src='/thumb/'+i;
            preview.append(img);
          } else if(entry.Kind==='Video'){
            preview.dataset.index=i;
            observer.observe(preview);
          }
          const name=document.createElement('span');
          name.className='name';
          name.textContent=entry.Name;
          const select=()=>{
            if(selected) selected.setAttribute('aria-pressed','false');
            selected=card;
            card.setAttribute('aria-pressed','true');
            window.chrome.webview.postMessage(i+':select');
          };
          card.addEventListener('click',select);
          card.addEventListener('dblclick',()=>window.chrome.webview.postMessage(i+':open'));
          card.addEventListener('keydown',e=>{
            if(e.key==='Enter'){e.preventDefault();select();window.chrome.webview.postMessage(i+':open');}
          });
          card.append(preview,name);
          grid.append(card);
        });
        </script></html>
        """;

    private const string PlayerPage = """
        <!doctype html><html lang="de"><meta charset="utf-8">
        <style>
        html,body{height:100%;margin:0;background:#101726;color:white;font:14px "Segoe UI",sans-serif}
        body{display:grid;grid-template-rows:minmax(0,1fr) auto;overflow:hidden}
        #stage{position:relative;overflow:hidden;touch-action:none}
        #stage.zoomed{cursor:grab} #stage.dragging{cursor:grabbing}
        video{position:absolute;left:50%;top:50%;width:100%;height:100%;object-fit:contain;pointer-events:none}
        video[hidden]{display:none}
        #error{position:absolute;inset:0;margin:0;padding:20px;align-content:center;text-align:center}
        #fullscreen{position:absolute;top:10px;right:10px;z-index:1}
        #controls{padding:7px;display:flex;flex-wrap:wrap;align-items:center;gap:7px;background:#1b283c}
        button{padding:5px 8px;color:white;background:#172439;border:1px solid #6b819d;border-radius:6px;cursor:pointer;font:inherit}
        button:focus-visible,input:focus-visible{outline:2px solid #77cdff}
        button:disabled,input:disabled{opacity:.55}
        #seek{flex:1 1 95px;min-width:55px} #volume{width:63px} #zoom{width:86px}
        label{display:flex;align-items:center;gap:3px;white-space:nowrap} #time{white-space:nowrap}
        </style>
        <div id="stage">
          <button id="fullscreen" type="button" aria-pressed="false">Vollbild</button>
          <video playsinline preload="auto" disablepictureinpicture disableremoteplayback></video>
          <p id="error" hidden>Dieses Video konnte nicht abgespielt werden. Prüfe, ob Windows den Codec unterstützt.</p>
        </div>
        <div id="controls">
          <button id="play" type="button" disabled>Abspielen</button>
          <input id="seek" type="range" min="0" max="0" step="0.05" value="0" aria-label="Wiedergabeposition" disabled>
          <span id="time">0:00 / 0:00</span>
          <label>Lautstärke <input id="volume" type="range" min="0" max="1" step="0.05" value="1"></label>
          <label><input id="loop" type="checkbox"> Dauerschleife</label>
          <button id="rotate" type="button" disabled>90° drehen</button>
          <label>Zoom <input id="zoom" type="range" min="100" max="400" step="25" value="100" disabled><output id="zoomValue">100 %</output></label>
          <button id="reset" type="button">Einpassen</button>
        </div>
        <script>
        const byId=id=>document.getElementById(id);
        const video=document.querySelector('video');
        const stage=byId('stage'), fullscreen=byId('fullscreen'), play=byId('play');
        const seek=byId('seek'), zoom=byId('zoom'), rotate=byId('rotate');
        const host=window.chrome.webview;
        let angle=0, x=0, y=0, drag=null;
        const clamp=(n,limit)=>Math.max(-limit,Math.min(limit,n));

        function layout(){
          if(!video.videoWidth || !stage.clientWidth || !stage.clientHeight) return;
          const turned=angle%180!==0;
          const width=turned?video.videoHeight:video.videoWidth;
          const height=turned?video.videoWidth:video.videoHeight;
          const fit=Math.min(stage.clientWidth/width,stage.clientHeight/height);
          const factor=Number(zoom.value)/100;
          x=clamp(x,Math.max(0,(width*fit*factor-stage.clientWidth)/2));
          y=clamp(y,Math.max(0,(height*fit*factor-stage.clientHeight)/2));
          video.style.width=video.videoWidth*fit+'px';
          video.style.height=video.videoHeight*fit+'px';
          video.style.transform='translate(-50%,-50%) translate('+x+'px,'+y+'px) rotate('+angle+'deg) scale('+factor+')';
          video.dataset.rotation=String(angle);
          byId('zoomValue').value=zoom.value+' %';
          stage.classList.toggle('zoomed',factor>1);
        }

        function stamp(seconds){
          if(!Number.isFinite(seconds)) return '0:00';
          const value=Math.floor(seconds);
          const minutes=Math.floor(value/60);
          return minutes+':'+String(value%60).padStart(2,'0');
        }
        function syncTime(){
          seek.value=video.currentTime;
          byId('time').textContent=stamp(video.currentTime)+' / '+stamp(video.duration);
        }
        function syncPlay(){play.textContent=video.paused?'Abspielen':'Pause'}
        function togglePlay(){
          if(video.paused) video.play().catch(syncPlay);
          else video.pause();
        }

        new ResizeObserver(layout).observe(stage);
        video.addEventListener('loadedmetadata',()=>{
          play.disabled=zoom.disabled=rotate.disabled=false;
          if(Number.isFinite(video.duration)){seek.max=video.duration;seek.disabled=false}
          syncTime();
          layout();
        });
        video.addEventListener('timeupdate',syncTime);
        video.addEventListener('play',syncPlay);
        video.addEventListener('pause',syncPlay);
        video.addEventListener('ended',syncPlay);
        play.addEventListener('click',togglePlay);
        seek.addEventListener('input',()=>video.currentTime=Number(seek.value));
        byId('volume').addEventListener('input',event=>video.volume=Number(event.target.value));
        byId('loop').addEventListener('change',event=>video.loop=event.target.checked);
        zoom.addEventListener('input',layout);
        rotate.addEventListener('click',()=>{angle=(angle+90)%360;x=y=0;layout()});
        byId('reset').addEventListener('click',()=>{zoom.value=100;x=y=0;layout()});
        stage.addEventListener('pointerdown',event=>{
          if(event.target===fullscreen || Number(zoom.value)===100 || event.button!==0) return;
          drag={id:event.pointerId,x:event.clientX-x,y:event.clientY-y};
          stage.setPointerCapture(event.pointerId);
          stage.classList.add('dragging');
        });
        stage.addEventListener('pointermove',event=>{
          if(!drag || event.pointerId!==drag.id) return;
          x=event.clientX-drag.x; y=event.clientY-drag.y; layout();
        });
        stage.addEventListener('lostpointercapture',()=>{drag=null;stage.classList.remove('dragging')});

        fullscreen.addEventListener('click',()=>host.postMessage('fullscreen:toggle'));
        host.addEventListener('message',event=>{
          if(event.data==='fullscreen:on' || event.data==='fullscreen:off'){
            const active=event.data==='fullscreen:on';
            fullscreen.setAttribute('aria-pressed',String(active));
            fullscreen.textContent=active?'Vollbild verlassen':'Vollbild';
          }
        });
        document.addEventListener('keydown',event=>{
          if(!event.altKey && !event.ctrlKey && !event.metaKey && !event.shiftKey &&
             (event.key==='ArrowLeft' || event.key==='ArrowRight')){
            event.preventDefault();
            if(!event.repeat) host.postMessage(event.key==='ArrowLeft'?'navigate:left':'navigate:right');
            return;
          }
          if(event.repeat) return;
          if(event.key==='F11'){
            event.preventDefault();
            host.postMessage('fullscreen:toggle');
          } else if(event.key==='Escape'){
            host.postMessage('fullscreen:exit');
          } else if(event.code==='Space' && !event.target.matches('button,input') && !play.disabled){
            event.preventDefault();
            togglePlay();
          }
        });
        video.addEventListener('error',()=>{
          video.hidden=true;
          byId('error').hidden=false;
          play.disabled=zoom.disabled=rotate.disabled=seek.disabled=true;
        });
        video.src='/video/0';
        </script></html>
        """;
}
