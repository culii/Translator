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
    readonly TextBox search = new(){PlaceholderText="Search by app or window title",Dock=DockStyle.Fill};
    readonly ListView list = new(){View=View.Details,FullRowSelect=true,HideSelection=false,MultiSelect=false,Dock=DockStyle.Fill};
    readonly Button choose = new(){Text="Select",Enabled=false,Width=94,Height=32};
    readonly Button refresh = new(){Text="Refresh",Width=94,Height=32};
    AppSource[] apps=Array.Empty<AppSource>();
    public AppSource Selected { get; private set; }
    public AppPicker()
    {
        Text="Select application";
        StartPosition=FormStartPosition.CenterParent;
        Font=new Font("Segoe UI",10);
        ClientSize=new Size(740,430);
        MinimumSize=new Size(530,340);
        MinimizeBox=false;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(12)};
        foreach(var size in new[]{36,0,36,40})layout.RowStyles.Add(new RowStyle(size==0?SizeType.Percent:SizeType.Absolute,size==0?100:size));
        list.Columns.Add("Application",155);
        list.Columns.Add("Audio",86);
        list.Columns.Add("Window",374);
        list.Columns.Add("PID",72);
        list.Resize+=(_,_)=>list.Columns[2].Width=Math.Max(145,list.ClientSize.Width-337);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};
        var cancel=new Button{Text="Cancel",Width=94,Height=32,DialogResult=DialogResult.Cancel};
        buttons.Controls.AddRange(new Control[]{choose,cancel,refresh});
        layout.Controls.Add(search);layout.Controls.Add(list);
        layout.Controls.Add(new Label{Text="All audible streams in the selected app can be translated, including other tabs.",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft});
        layout.Controls.Add(buttons);Controls.Add(layout);
        AcceptButton=choose;CancelButton=cancel;
        list.SelectedIndexChanged+=(_,_)=>choose.Enabled=list.SelectedItems.Count==1;
        choose.Click+=(_,_)=>{
            if(list.SelectedItems.Count!=1)return;
            Selected=(AppSource)list.SelectedItems[0].Tag;
            DialogResult=DialogResult.OK;
        };
        list.DoubleClick+=(_,_)=>choose.PerformClick();
        search.TextChanged+=(_,_)=>Filter();
        refresh.Click+=async(_,_)=>await Reload();
        Shown+=async(_,_)=>await Reload();
    }
    async Task Reload()
    {
        refresh.Enabled=false;
        try { apps=await Task.Run(AppSource.List); if(!IsDisposed)Filter(); }
        catch(Exception ex){ if(!IsDisposed)MessageBox.Show(this,ex.Message,"Could not list applications"); }
        finally { if(!IsDisposed)refresh.Enabled=true; }
    }
    void Filter()
    {
        list.BeginUpdate();
        list.Items.Clear();
        choose.Enabled=false;
        foreach(var app in apps.Where(x=>(x.Name+" "+x.Title+" "+x.Pid).Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)))
            list.Items.Add(new ListViewItem(new[]{app.Name,app.Status,app.Title,app.Pid.ToString()}){Tag=app});
        list.EndUpdate();
    }
}
