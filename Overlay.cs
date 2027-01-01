using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

partial class Live
{
    static readonly Color Ink = Color.FromArgb(18,24,35), Accent = Color.FromArgb(109,226,248);
    readonly System.Windows.Forms.Timer pulse = new() { Interval = 75 };
    int shade = Math.Clamp(Preference("Shade",36),0,90);
    int fontSize = Math.Clamp(Preference("Font",25),18,36);
    bool autoCheck = Preference("Updates",1) != 0;
    static int Preference(string name,int fallback)
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Translator",name,fallback) is int n ? n : fallback; }
        catch { return fallback; }
    }
    static void Save(string name,int value)
    {
        try { Registry.SetValue(@"HKEY_CURRENT_USER\Software\Translator",name,value); } catch { }
    }
    bool toolbar;
    bool diagnostics = Preference("Diagnostics",0) != 0;
    int hover = -1;
    long hideAt;
    string lastView;
    ContextMenuStrip menu;
    int Px(int size) => (int)Math.Round(size * DeviceDpi / 96.0);
    protected override CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= 0x80000; return p; }
    }
    void InitOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var r = Screen.PrimaryScreen.WorkingArea;
        int w = Math.Min(Px(960),r.Width - 32);
        Bounds = new(r.Left+(r.Width-w)/2,r.Bottom-Px(212),w,Px(174));
        MinimumSize = new(Px(440),Px(135));
        pulse.Tick += (_,_) => RefreshView();
        Shown += (_,_) => { RefreshView(); pulse.Start(); };
        FormClosed += (_,_) => { pulse.Dispose(); menu?.Dispose(); };
        KeyDown += (_,e) => {
            if (e.KeyCode == Keys.Space && connected) Reset(false);
            if (e.Control && e.KeyCode == Keys.O) Pick();
            if (e.KeyCode == Keys.F10) Options();
        };
        MouseDown += (_,e) => {
            if (e.Button == MouseButtons.Right) { Options(); return; }
            if (e.Button != MouseButtons.Left) return;
            switch (Hit(e.Location))
            {
                case 0: Pick(); break;
                case 1: Reset(false); break;
                case 2: Options(); break;
                case 3: Close(); break;
                default:
                    ReleaseCapture();
                    SendMessage(Handle,0xA1,e.X > Width-Px(22) && e.Y > Height-Px(22) ? 17 : 2,0);
                    break;
            }
        };
    }
    void Reset(bool clear)
    {
        if (!connected) return;
        lock(samples)
        {
            if (!clear) paused = !paused;
            ResetRecognition(clear);
            caption.Text = paused ? "Paused" : clear ? "Learning voices…" : "Listening…";
        }
    }
    const string SettingsKey = @"HKEY_CURRENT_USER\Software\Translator";
    static string Fingerprint(AppSource app)
    {
        try {
            using var proc = System.Diagnostics.Process.GetProcessById(app.Pid);
            if (proc.StartTime.ToFileTimeUtc()!=app.Started) return null;
            string path=proc.MainModule.FileName.ToUpperInvariant();
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)));
        } catch { return null; }
    }
    async Task RestoreSource()
    {
        int id = epoch;
        try {
            if (Registry.GetValue(SettingsKey,"Source","") is not string key || key.Length!=64) return;
            var matches=await Task.Run(()=>AppSource.List().Where(a=>Fingerprint(a)==key).Take(2).ToArray());
            if (!ended && Visible && !connected && epoch==id && matches.Length==1) StartSource(matches[0]);
        } catch { /* Picker remains available when an app cannot be queried. */ }
    }
    void Pick()
    {
        using var picker = new AppPicker();
        var screen = Screen.FromControl(this).WorkingArea;
        picker.StartPosition = FormStartPosition.Manual;
        picker.Location = new(screen.Left+(screen.Width-picker.Width)/2,screen.Top+(screen.Height-picker.Height)/2);
        Hide();
        try {
            if (picker.ShowDialog() == DialogResult.OK && picker.Selected is AppSource app) {
                try { Registry.SetValue(SettingsKey,"Source",Fingerprint(app) ?? ""); } catch { }
                StartSource(app);
            }
        } finally { Show(); Activate(); lastView = null; RefreshView(); }
    }
    void Options()
    {
        if (menu?.Visible == true) return;
        menu?.Dispose();
        menu = new ContextMenuStrip { BackColor=Ink, ForeColor=Color.White, Font=new Font("Segoe UI",10),
            Renderer=new DarkMenu(), ShowImageMargin=false, Padding=new Padding(5) };
        ToolStripMenuItem Add(string title, Action action, bool available=true)
        {
            var item = new ToolStripMenuItem(title,null,(_,_)=>action()) { Enabled=available, Padding=new Padding(7,5,7,5) };
            menu.Items.Add(item); return item;
        }
        string Flag(bool on) => on ? "    ✓" : "";
        Add((connected?"Select new source":"Select source")+"     Ctrl+O",Pick);
        Add("Reset voices",()=>Reset(true),connected);
        Add("Stop capture",()=>StopSource(),connected);
        menu.Items.Add(new ToolStripSeparator());
        var input = Add("Input language",()=>{});
        foreach (var choice in Enum.GetValues<InputMode>()) {
            string title = choice switch {
                InputMode.English => "English → English",
                InputMode.Mandarin => "Mandarin → English",
                _ => "Auto"
            };
            input.DropDownItems.Add(title+Flag(choice==mode),null,(_,_)=>SetMode(choice));
        }
        Add("Mandarin context revisions"+Flag(ContextActive),ToggleContext,mode!=InputMode.English);
        Add("Show diagnostics"+Flag(diagnostics),()=>{diagnostics=!diagnostics; Save("Diagnostics",diagnostics?1:0);});
        Add("Background in gaps"+Flag(backgroundAllowed),()=>{ backgroundAllowed=!backgroundAllowed; ambient=""; });
        var opacity = Add("Backdrop    "+shade+"%",()=>{});
        foreach (int n in new[]{0,15,25,36,50,70,90})
            opacity.DropDownItems.Add(n+"%"+Flag(n==shade),null,(_,_)=>Save("Shade",shade=n));
        var size = Add("Subtitle size",()=>{});
        foreach (int n in new[]{18,22,25,30,36})
            size.DropDownItems.Add(n+" px"+Flag(n==fontSize),null,(_,_)=>Save("Font",fontSize=n));
        foreach (var sub in new[]{input,opacity,size}) {
            sub.DropDown.BackColor=Ink; sub.DropDown.ForeColor=Color.White; sub.DropDown.Renderer=menu.Renderer;
        }
        menu.Items.Add(new ToolStripSeparator());
        Add(updateTitle,()=>_ = CheckUpdates(true),!checking);
        Add("Check at startup"+Flag(autoCheck),()=>{ autoCheck=!autoCheck; Save("Updates",autoCheck?1:0); });
        Add("Translator "+Updates.Current.ToString(3)+"    ·    Context "+ContextStatus,()=>
            MessageBox.Show(this,Text,"Translator details"));
        menu.Show(PointToScreen(new(Width-Px(35),Px(38))),ToolStripDropDownDirection.BelowLeft);
    }
    sealed class DarkMenu : ToolStripProfessionalRenderer
    {
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            using var fill = new SolidBrush(e.Item.Selected ? Color.FromArgb(41,61,78) : Ink);
            e.Graphics.FillRectangle(fill,new Rectangle(Point.Empty,e.Item.Size));
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        { e.ArrowColor=Accent; base.OnRenderArrow(e); }
    }
    Rectangle Box(int i) => i == 0 ? new(Px(10),Px(5),Math.Min(Px(252),Width-Px(250)),Px(32))
        : new(Width-Px(10+38*(4-i)),Px(5),Px(36),Px(32));
    int Hit(Point p)
    {
        if (toolbar) for (int i=0;i<4;i++) if ((connected || i!=1) && Box(i).Contains(p)) return i;
        return -1;
    }
    void RefreshView()
    {
        if (!Visible || ended || WindowState == FormWindowState.Minimized) return;
        var p = PointToClient(Cursor.Position);
        if (ClientRectangle.Contains(p)) hideAt = Environment.TickCount64 + 900;
        toolbar = !connected || paused || menu?.Visible == true || Environment.TickCount64 < hideAt;
        hover = Hit(p);
        Cursor = hover >= 0 ? Cursors.Hand : p.X>Width-Px(22) && p.Y>Height-Px(22) ? Cursors.SizeNWSE : Cursors.SizeAll;
        string gap = backgroundAllowed && !paused && connected && Environment.TickCount64 - Interlocked.Read(ref lastSpeech)>2300 ? ambient : "";
        if (caption.Tag?.Speaker <= -2 && backgroundAllowed && background && Environment.TickCount64 - backgroundAt < 2700) gap="";
        if (caption.Tag?.Speaker <= -2 && (!backgroundAllowed || !background || Environment.TickCount64 - backgroundAt > 3700))
        {
            caption.Tag=null; caption.ForeColor=Color.White; caption.Text="";
        }
        if (!connected || paused || !backgroundAllowed || Interlocked.Read(ref lastMain)>noticeEnd ||
            Environment.TickCount64-backgroundAt>3600) notice="";
        if (notice.Length > 0) gap=notice;
        string stats=diagnostics && !toolbar ? Stats() : "";
        var key = $"{Size}|{DeviceDpi}|{toolbar}|{hover}|{caption.Text}|{history.Text}|{known}|{sourceName}|{shade}|{fontSize}|{gap}|{updateTitle}|{paused}|{stats}";
        if (lastView == key) return;
        lastView = key;
        using var bitmap = RenderOverlay(gap);
        Present(bitmap);
    }

    string Stats()
    {
        string contextInfo = ContextActive && revisionMs>0 && state=="ready" ? revisionMs+" ms" : ContextStatus;
        string route = timing == "" ? mode.ToString() : timing;
        string core = $"{route} · {backend} · Context {contextInfo}";
        if (Width>=Px(670)) core += $" · Voice {voices.Milliseconds} ms";
        return Width>=Px(840) ? $"{core} · {audioStatus} · {sourceName}" : core;
    }
    Bitmap RenderOverlay(string gap)
    {
        var image = new Bitmap(Width,Height,PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        void Panel(Rectangle r,int radius,Color colour)
        {
            int d=Px(radius*2);
            using var path=new GraphicsPath();
            path.AddArc(r.Left,r.Top,d,d,180,90); path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            path.CloseFigure();
            using var brush=new SolidBrush(colour);
            g.FillPath(brush,path);
        }
        void Words(string value, Rectangle rect,int size,Color colour,bool wrap=false,bool icons=false)
        {
            if (!Subtitles.Displayable(value)) return;
            using var family=new FontFamily(icons?"Segoe MDL2 Assets":"Segoe UI");
            using var fmt=new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
                Trimming=StringTrimming.EllipsisCharacter, FormatFlags=wrap ? StringFormatFlags.LineLimit : StringFormatFlags.NoWrap };
            var style=icons ? FontStyle.Regular : FontStyle.Bold;
            if (wrap) while (size>15) {
                using var f=new Font(family,Px(size),style,GraphicsUnit.Pixel);
                if (g.MeasureString(value,f,rect.Width).Height<=rect.Height) break;
                size--;
            }
            using var path=new GraphicsPath();
            path.AddString(value,family,(int)style,Px(size),rect,fmt);
            using var stroke=new Pen(Color.FromArgb(200,3,9,18),Px(wrap?4:2)) { LineJoin=LineJoin.Round };
            using var brush=new SolidBrush(colour);
            g.DrawPath(stroke,path); g.FillPath(brush,path);
        }
        Panel(new(0,Px(44),Width,Height-Px(44)),16,Color.FromArgb(Math.Max(1,shade*255/100),8,15,25));
        bool prior = history.Text.Length>0 && gap=="" && Height>=Px(158);
        if (prior) Words(history.Text,new(Px(18),Px(50),Width-Px(36),Px(29)),17,Color.FromArgb(205,history.ForeColor));
        int top=prior?Px(80):Px(49);
        bool quiet = gap!="" || caption.Tag?.Speaker==-2;
        Words(gap!=""?(notice.Length>0?"Background   "+notice:gap=="Chatter"?"Background chatter":"♪   "+gap):caption.Text,new(Px(14),top,Width-Px(28),Height-top-Px(5)),
            quiet?19:fontSize,quiet?Color.LightSteelBlue:caption.ForeColor,true);
        if (toolbar)
        {
            Panel(new(0,0,Width,Px(42)),14,Color.FromArgb(165,Ink));
            if (hover>=0) Panel(Box(hover),9,Color.FromArgb(55,Accent));
            Words(connected?"Select new source   ›":"Select source   ›",Box(0),15,Accent);
            if (connected && Width>Px(610)) Words(sourceName,new(Px(264),Px(5),Width-Px(516),Px(32)),14,Color.White);
            if (connected) {
                for (int i=0;i<4;i++)
                    Words(VoiceBank.Name(i),new(Width-Px(239-i*26),Px(5),Px(26),Px(32)),14,
                        i<known?Colours[i]:Color.SlateGray);
                Words(paused?"\uE768":"\uE769",Box(1),15,Color.White,false,true);
            }
            Words("\uE712",Box(2),18,Color.White,false,true);
            Words("\uE8BB",Box(3),13,Color.White,false,true);
            if (available != null) g.FillEllipse(Brushes.Cyan,Box(2).Right-Px(8),Px(8),Px(6),Px(6));
            using var edge=new Pen(Color.FromArgb(145,Color.White),Px(2));
            for (int i=8;i<=14;i+=6) g.DrawLine(edge,Width-Px(i+4),Height-Px(5),Width-Px(5),Height-Px(i+4));
        }
        else if (diagnostics)
        {
            Panel(new(0,Px(6),Width,Px(32)),12,Color.FromArgb(144,Ink));
            Words(Stats(),new(Px(9),Px(6),Width-Px(18),Px(32)),Width<Px(600)?12:14,Color.FromArgb(211,232,246));
        }
        return image;
    }

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern nint SendMessage(nint window,int message,nint wp,nint lp);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(nint window,nint dest,
        ref Point pos,ref Size size,nint source,ref Point origin,uint key,ref uint blend,uint flags);
    void Present(Bitmap bitmap)
    {
        var dc=CreateCompatibleDC(0);
        var handle=bitmap.GetHbitmap(Color.FromArgb(0));
        var old=SelectObject(dc,handle);
        try {
            var pos=Location; var size=bitmap.Size; var origin=Point.Empty;
            uint blend=0x01FF0000;
            if (!UpdateLayeredWindow(Handle,0,ref pos,ref size,dc,ref origin,0,ref blend,2)) lastView=null;
        }
        finally { SelectObject(dc,old); DeleteObject(handle); DeleteDC(dc); }
    }
}
