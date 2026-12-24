using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

sealed record AppSource(int Pid, long Started, string Name, string Title, string Status)
{
    internal delegate void Parent(int pid, int parent);
    internal delegate void Session(int pid, int active, int muted);
    internal delegate void Packet(IntPtr data, int count);
    [DllImport("audio.dll")] static extern int listSources(Parent parent, Session session);
    [DllImport("audio.dll")] internal static extern int listenToPid(int pid, SafeWaitHandle stop, SafeProcessHandle process, Packet send);
    [DllImport("kernel32.dll", SetLastError=true)] static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);

    sealed class Snapshot
    {
        readonly Dictionary<int,int> parents = new();
        readonly List<(int pid,bool active,bool muted)> sessions = new();
        public Snapshot()
        {
            listSources((pid, owner) => parents[pid]=owner,
                (pid, active, muted) => sessions.Add((pid,active!=0,muted!=0)));
        }
        public int Owner(int pid, HashSet<int> windows, Dictionary<int,AppSource> apps)
        {
            int original=pid;
            for(int i=0;i<32 && pid>0;i++)
            {
                if(windows.Contains(pid) && (apps==null || pid==original ||
                    (apps.TryGetValue(original,out var child) &&
                    string.Equals(child.Name,apps[pid].Name,StringComparison.OrdinalIgnoreCase) &&
                    apps[pid].Started<=child.Started))) return pid;
                if(!parents.TryGetValue(pid,out pid)) break;
            }
            return original;
        }
        public Dictionary<int,string> States(HashSet<int> windows, Dictionary<int,AppSource> apps=null) =>
            sessions.GroupBy(s=>Owner(s.pid,windows,apps)).ToDictionary(g=>g.Key,g=>
                g.Any(x=>x.active && !x.muted) ? "Playing" : g.Any(x=>x.active) ? "Muted" : "Idle");
    }

    public static AppSource[] List()
    {
        using var self=Process.GetCurrentProcess();
        int session=self.SessionId;
        var apps=new Dictionary<int,AppSource>();
        foreach(var proc in Process.GetProcesses())
        {
            using(proc) try
            {
                if(proc.Id==self.Id || proc.SessionId!=session || proc.ProcessName=="llama-server") continue;
                var title=proc.MainWindowTitle;
                apps[proc.Id]=new(proc.Id,proc.StartTime.ToFileTimeUtc(),proc.ProcessName,title,"Idle");
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
        var windows=apps.Values.Where(x=>x.Title.Length>0).Select(x=>x.Pid).ToHashSet();
        var states=new Snapshot().States(windows,apps);
        return apps.Values.Where(x=>windows.Contains(x.Pid)||states.ContainsKey(x.Pid))
            .Select(x=>x with {Status=states.GetValueOrDefault(x.Pid,"Idle")})
            .OrderByDescending(x=>x.Status=="Playing").ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase)
            .ThenBy(x=>x.Pid).ToArray();
    }

    public void Listen(CancellationToken token, Action<short[]> input, Action<string> status)
    {
        using var process=OpenProcess(0x101000,false,Pid); // SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION
        if(process.IsInvalid) throw new InvalidOperationException("Cannot access this app. Check that it is still open.");
        using var check=Process.GetProcessById(Pid);
        if(check.StartTime.ToFileTimeUtc()!=Started || check.HasExited)
            throw new InvalidOperationException("The selected app restarted. Select it again.");
        using var stop=new ManualResetEvent(false);
        using var registration=token.Register(()=>stop.Set());
        long nextCheck=0;
        bool muted=false;
        var selected=new HashSet<int>{Pid};
        int result=listenToPid(Pid,stop.SafeWaitHandle,process,(ptr,n)=>{
            if(token.IsCancellationRequested)return;
            if(Environment.TickCount64>=nextCheck)
            {
                nextCheck=Environment.TickCount64+500;
                bool nowMuted=new Snapshot().States(selected).GetValueOrDefault(Pid)=="Muted";
                if(n==0||nowMuted!=muted)status(nowMuted?"Muted in Windows":"Listening");
                muted=nowMuted;
            }
            if(n==0)return;
            short[] block=new short[n];
            if(ptr!=IntPtr.Zero && !muted)Marshal.Copy(ptr,block,0,n);
            input(block);
        });
        Marshal.ThrowExceptionForHR(result);
    }
}

sealed class AppPicker : Form
{
    static readonly Color Ink=Color.FromArgb(16,22,32), Surface=Color.FromArgb(27,36,50),
        Accent=Color.FromArgb(109,226,248), Muted=Color.FromArgb(164,182,202);
    readonly TextBox search = new(){PlaceholderText="Search apps, windows or process IDs",Dock=DockStyle.Fill,
        BorderStyle=BorderStyle.None,BackColor=Surface,ForeColor=Color.White};
    readonly ListBox list = new(){DrawMode=DrawMode.OwnerDrawFixed,IntegralHeight=false,
        Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,BackColor=Ink,ForeColor=Color.White};
    readonly Label summary = new(){ForeColor=Muted,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    readonly Button choose = new(){Text="Select source",Enabled=false};
    readonly Button refresh = new(){Text="Refresh"};
    AppSource[] apps=Array.Empty<AppSource>();
    public AppSource Selected => list.SelectedItem as AppSource;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint handle,int attr,ref int value,int length);
    public AppPicker()
    {
        Text="Translator";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        TopMost=true;
        Font=new Font("Segoe UI",10);
        BackColor=Ink; ForeColor=Color.White;
        ClientSize=new Size(650,510);
        MinimumSize=new Size(490,385);
        MinimizeBox=false;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Padding=new Padding(22,12,22,14)};
        foreach(var size in new[]{42,32,52,0,34,46})
            layout.RowStyles.Add(new RowStyle(size==0?SizeType.Percent:SizeType.Absolute,size==0?100:size));
        layout.Controls.Add(new Label{Text="Select audio source",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,
            Font=new Font("Segoe UI",17,FontStyle.Bold)});
        layout.Controls.Add(new Label{Text="Includes all audible tabs or windows in the selected app.",Dock=DockStyle.Fill,ForeColor=Muted});
        var box=new Panel{Dock=DockStyle.Fill,BackColor=Surface,Padding=new Padding(13,10,10,8),Margin=new Padding(3,0,3,12)};
        box.Controls.Add(search); layout.Controls.Add(box);
        list.ItemHeight=56;
        list.DrawItem+=(_,e)=>{
            if(e.Index<0 || e.Index>=list.Items.Count)return;
            var app=(AppSource)list.Items[e.Index];
            bool selected=(e.State&DrawItemState.Selected)!=0;
            var r=e.Bounds;
            using var brush=new SolidBrush(selected?Color.FromArgb(31,62,78):Ink);
            e.Graphics.FillRectangle(brush,r);
            if(selected) e.Graphics.FillRectangle(Brushes.Turquoise,r.X,r.Y,3,r.Height);
            void Write(string text,int x,int y,int w,Color color) =>
                TextRenderer.DrawText(e.Graphics,text,Font,new Rectangle(x,r.Top+y,w,r.Height/2),color,
                    TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
            Write(app.Name,12,1,r.Width-130,Color.White);
            Write("PID "+app.Pid+(app.Title.Length>0?"    ·    "+app.Title:""),12,r.Height/2-2,r.Width-122,Muted);
            Write(app.Status,r.Width-87,1,85,app.Status=="Playing"?Accent:Muted);
        };
        layout.Controls.Add(list);
        layout.Controls.Add(summary);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        var cancel=new Button{Text="Cancel",DialogResult=DialogResult.Cancel};
        foreach(var btn in new[]{choose,cancel,refresh})
        {
            btn.Size=new(btn==choose?134:96,34);
            btn.FlatStyle=FlatStyle.Flat; btn.FlatAppearance.BorderSize=0;
            btn.BackColor=btn==choose?Accent:Surface; btn.ForeColor=btn==choose?Ink:Color.White;
            buttons.Controls.Add(btn);
        }
        layout.Controls.Add(buttons);Controls.Add(layout);
        AcceptButton=choose;CancelButton=cancel;
        list.SelectedIndexChanged+=(_,_)=>choose.Enabled=Selected!=null;
        choose.Click+=(_,_)=>{ if(Selected!=null) DialogResult=DialogResult.OK; };
        list.MouseDoubleClick+=(_,e)=>{if(list.IndexFromPoint(e.Location)>=0) choose.PerformClick();};
        search.TextChanged+=(_,_)=>Filter();
        search.KeyDown+=(_,e)=>{ if(e.KeyCode==Keys.Down && list.Items.Count>0) {list.Focus();list.SelectedIndex=0;} };
        refresh.Click+=async(_,_)=>await Reload();
        Shown+=async(_,_)=>{ int dark=1; DwmSetWindowAttribute(Handle,20,ref dark,4); search.Focus(); await Reload(); };
    }
    async Task Reload()
    {
        summary.Text="Looking for applications…"; refresh.Enabled=false;
        try { apps=await Task.Run(AppSource.List); if(!IsDisposed)Filter(); }
        catch(Exception ex){ if(!IsDisposed)summary.Text=ex.Message; }
        finally { if(!IsDisposed)refresh.Enabled=true; }
    }
    void Filter()
    {
        list.BeginUpdate();
        list.Items.Clear(); choose.Enabled=false;
        foreach(var app in apps.Where(x=>(x.Name+" "+x.Title+" "+x.Pid).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)))
            list.Items.Add(app);
        if(list.Items.Count==1) list.SelectedIndex=0;
        summary.Text=list.Items.Count==0?"No matching apps. Try another search or refresh.":list.Items.Count+" sources    ·    Playing apps first";
        list.EndUpdate();
    }
}
