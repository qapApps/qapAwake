using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

class qapAwake {
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string Command = "\"" + Application.ExecutablePath + "\"";
    static NotifyIcon tray = new NotifyIcon();
    static ContextMenuStrip menu = new ContextMenuStrip();
    static Dictionary<string,string> targets = new Dictionary<string,string>();
    static int seconds = 10, generation;
    static DateTime end, next;
    static bool busy;
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
    static extern bool GetVolumeNameForVolumeMountPoint(string root, StringBuilder name, int size);
    static string Volume(string root) {
        var b = new StringBuilder(100);
        return GetVolumeNameForVolumeMountPoint(root,b,b.Capacity) ? b.ToString() : null;
    }
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
                                            uint creation, uint flags, IntPtr template);
    static void Pulse(string root) {
        string path = root.TrimEnd((char)92) + (char)92 + ".qapAwake-" + Guid.NewGuid().ToString("N") + ".tmp";
        const uint genericWriteAndDelete = 0x40010000;
        const uint createNew = 1;
        const uint writeThroughDeleteOnCloseHidden = 0x84000002;
        using(var handle = CreateFile(path, genericWriteAndDelete, 0, IntPtr.Zero, createNew,
                                     writeThroughDeleteOnCloseHidden, IntPtr.Zero)) {
            if(handle.IsInvalid) throw new System.ComponentModel.Win32Exception();
            using(var f = new FileStream(handle,FileAccess.Write)) {
                byte[] data = BitConverter.GetBytes(DateTime.UtcNow.Ticks);
                f.Write(data, 0, data.Length);
                f.Flush(true);
            }
        }
    }
    static bool On() { return end > DateTime.UtcNow; }
    static void Set(int minutes) {
        generation++;
        end = minutes < 0 ? DateTime.MinValue : minutes == 0 ? DateTime.MaxValue : DateTime.UtcNow.AddMinutes(minutes);
        next = DateTime.MinValue;
        Tick();
    }
    static async void Tick() {
        bool active = On();
        bool error = active && targets.ContainsValue("ошибка записи");
        tray.Icon = !active ? SystemIcons.Application : error ? SystemIcons.Warning : SystemIcons.Information;
        tray.Text = "qapAwake • " + (!active ? "выкл." : error ? "ошибка записи" :
            end == DateTime.MaxValue ? "включено" : Math.Ceiling((end-DateTime.UtcNow).TotalMinutes) + " мин");
        if (!active || busy || DateTime.UtcNow < next) return;
        busy = true;
        next = DateTime.UtcNow.AddSeconds(seconds);
        int current = generation;
        try {
            foreach(string id in new List<string>(targets.Keys)) {
                if (generation != current || !On()) break;
                string status = await Task.Run(delegate {
                    try { Pulse(id); return "запись ОК"; }
                    catch(Exception) { return "ошибка записи"; }
                });
                if (current == generation && targets.ContainsKey(id)) targets[id] = status;
            }
        } finally { busy = false; }
    }
    static ToolStripMenuItem Item(ToolStripItemCollection list,string title,Action click) {
        var i = new ToolStripMenuItem(title);
        if(click != null) i.Click += delegate { click(); };
        list.Add(i);
        return i;
    }
    static void Build() {
        while(menu.Items.Count>0) menu.Items[0].Dispose();
        var rows = menu.Items;
        Item(rows,tray.Text,null).Enabled=false;
        Item(rows,On() ? "Выключить" : "Включить постоянно",delegate { Set(On() ? -1 : 0); }).Enabled=targets.Count>0;
        var times = Item(rows,"Включить на время",null);
        times.Enabled = targets.Count>0;
        foreach(int n in new int[]{30,60,120,240}) {
            int m=n;
            Item(times.DropDownItems,m==30 ? "30 минут" : m/60+" ч",delegate { Set(m); });
        }
        var intervals = Item(rows,"Интервал • "+seconds+" с",null);
        foreach(int n in new int[]{5,10,20,45}) {
            int s=n;
            Item(intervals.DropDownItems,s+" с",delegate { seconds=s; next=DateTime.MinValue; }).Checked=s==seconds;
        }
        rows.Add(new ToolStripSeparator());
        Item(rows,"Выбери диски • "+targets.Count,null).Enabled=false;
        int count=0;
        foreach(var drive in DriveInfo.GetDrives()) {
            try {
                if(drive.Name.Equals(Path.GetPathRoot(Environment.SystemDirectory),StringComparison.OrdinalIgnoreCase)
                   || (drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable)) continue;
                string id=Volume(drive.Name);
                if(id==null) continue;
                bool selected=targets.ContainsKey(id);
                Item(rows,drive.Name+(selected && On() ? "   "+targets[id] : ""),delegate {
                    generation++;
                    if(targets.ContainsKey(id)) targets.Remove(id); else targets.Add(id,"ожидание");
                    if(targets.Count==0) Set(-1);
                    next=DateTime.MinValue;
                }).Checked=selected;
                count++;
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        if(count==0) Item(rows,"Нет дополнительных дисков",null).Enabled=false;
        if(targets.Count>0) Item(rows,"Снять выбор со всех",delegate { targets.Clear(); Set(-1); });
        rows.Add(new ToolStripSeparator());
        var startup=Item(rows,"Запускать при входе",delegate {
            try {
                using(var key=Registry.CurrentUser.CreateSubKey(RunKey)) {
                    if((string)key.GetValue("qapAwake")==Command) key.DeleteValue("qapAwake");
                    else key.SetValue("qapAwake",Command);
                }
            } catch(Exception e) { MessageBox.Show(e.Message,"qapAwake"); }
        });
        try { startup.Checked=Command.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+RunKey,"qapAwake",null)); }
        catch(Exception) { startup.Enabled=false; }
        Item(rows,"Выход",delegate { Set(-1); Application.Exit(); });
    }
    [STAThread]
    static int Main(string[] args) {
        if(args.Length==1 && args[0]=="--test") {
            string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString())).FullName;
            try {
                Pulse(dir);
                if(Directory.GetFiles(dir).Length!=0) return 1;
                if(Volume(Path.GetPathRoot(dir))==null) return 3;
                Build();
                return menu.Items.Count>=8 && !On() ? 0 : 2;
            } finally { Directory.Delete(dir); }
        }
        bool first;
        using(var gate=new System.Threading.Mutex(true,@"Local\qapAwake.qap.v1",out first)) {
            if(!first) return 0;
            menu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e){ Build(); e.Cancel=false; };
            tray.ContextMenuStrip=menu;
            tray.MouseClick+=delegate(object sender,MouseEventArgs e){ if(e.Button==MouseButtons.Left) menu.Show(Cursor.Position); };
            Tick();
            tray.Visible=true;
            var timer=new Timer { Interval=1000 };
            timer.Tick+=delegate { Tick(); };
            timer.Start();
            try { Application.Run(); }
            finally { timer.Dispose(); tray.Dispose(); menu.Dispose(); }
        }
        return 0;
    }
}
