using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Xml.Linq;
using MemoryCare.Extreme;

// Real Explorer copy in the marked disposable guest. No existing files are used.
internal sealed class VmExplorerCopy : IDisposable {
    const int Count=6000;
    readonly string root,source,target;AutomationElement window;int pid,pausedCount;long creation;bool paused;IntPtr copyHandle;
    [StructLayout(LayoutKind.Explicit,Size=40)] struct KeyInput{[FieldOffset(0)]public uint Type;[FieldOffset(8)]public ushort Key;[FieldOffset(12)]public uint Flags;[FieldOffset(8)]public int MouseX;[FieldOffset(12)]public int MouseY;[FieldOffset(20)]public uint MouseFlags;}
    [DllImport("user32.dll",SetLastError=true)]static extern uint SendInput(uint count,KeyInput[] inputs,int size);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]static extern bool AttachThreadInput(uint source,uint target,bool attach);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")]static extern uint SetThreadExecutionState(uint flags);
    [DllImport("user32.dll")]static extern int GetSystemMetrics(int index);
    delegate bool WindowCallback(IntPtr window,IntPtr unused);
    [DllImport("user32.dll")]static extern bool EnumWindows(WindowCallback callback,IntPtr unused);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder name,int length);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,StringBuilder text,int length);
    [StructLayout(LayoutKind.Sequential)]struct Rectangle{public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rectangle rectangle);
    internal static XElement WindowSnapshot(){
        var pids=ExtremeWindows.Processes(ExtremeWindows.Services()).Where(p=>p.Verified&&p.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)&&p.Session==Process.GetCurrentProcess().SessionId&&p.Sid==ExtremeWindows.CurrentSid).Select(p=>p.Pid).ToArray();
        var result=new XElement("ExplorerWindows");EnumWindows(delegate(IntPtr handle,IntPtr unused){int pid;GetWindowThreadProcessId(handle,out pid);if(!pids.Contains(pid))return true;var name=new StringBuilder(256);GetClassName(handle,name,name.Capacity);var title=new StringBuilder(1024);GetWindowText(handle,title,title.Capacity);Rectangle rect;bool known=GetWindowRect(handle,out rect);var item=new XElement("Window",new XAttribute("pid",pid),new XAttribute("class",name.ToString()),new XAttribute("title",title.ToString()),new XAttribute("visible",IsWindowVisible(handle)),new XAttribute("rectangleKnown",known),new XAttribute("width",rect.Right-rect.Left),new XAttribute("height",rect.Bottom-rect.Top));
            if(name.ToString()=="OperationStatusWindow"||name.ToString()=="#32770")try{var operation=AutomationElement.FromHandle(handle);foreach(AutomationElement child in operation.FindAll(TreeScope.Descendants,Condition.TrueCondition))item.Add(new XElement("Control",new XAttribute("type",child.Current.ControlType.ProgrammaticName),new XAttribute("name",child.Current.Name),new XAttribute("offscreen",child.Current.IsOffscreen)));}catch(ElementNotAvailableException){}
            result.Add(item);return true;},IntPtr.Zero);return result;
    }
    internal static XElement DismissCancellationPrompt(){
        var allowed=ExtremeWindows.Processes(ExtremeWindows.Services()).Where(p=>p.Verified&&p.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)&&p.Session==Process.GetCurrentProcess().SessionId&&p.Sid==ExtremeWindows.CurrentSid).Select(p=>p.Pid).ToArray();
        int dismissed=0;
        EnumWindows(delegate(IntPtr handle,IntPtr unused){
            int pid;GetWindowThreadProcessId(handle,out pid);if(!allowed.Contains(pid)||!IsWindowVisible(handle))return true;
            var name=new StringBuilder(256);GetClassName(handle,name,name.Capacity);var text=new StringBuilder(1024);GetWindowText(handle,text,text.Capacity);
            if(name.ToString()!="#32770"||text.ToString()!="这将取消所有正在进行的传输。")return true;
            var dialog=AutomationElement.FromHandle(handle);var no=dialog.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),new PropertyCondition(AutomationElement.NameProperty,"否(N)")));
            if(no==null)throw new InvalidOperationException("Exact preserve-transfer response was not available; no input sent.");
            ((InvokePattern)no.GetCurrentPattern(InvokePattern.Pattern)).Invoke();dismissed++;return true;
        },IntPtr.Zero);
        Thread.Sleep(300);return new XElement("PreserveTransfersPromptResponse",new XAttribute("dismissed",dismissed),new XAttribute("choice","No: preserve transfers"));
    }
    VmExplorerCopy(string root){this.root=root;string suffix=Guid.NewGuid().ToString("N").Substring(0,8);source=Path.Combine(root,"CopySource-"+suffix);target=Path.Combine(root,"CopyTarget-"+suffix);}
    static AutomationElement[] CopyWindows(){return AutomationElement.RootElement.FindAll(TreeScope.Children,new PropertyCondition(AutomationElement.ClassNameProperty,"OperationStatusWindow")).Cast<AutomationElement>().ToArray();}
    internal static VmExplorerCopy Start(string root){
        if(!ExtremeVmGate.Allowed())throw new InvalidOperationException("Marked test guest required.");
        if(SetThreadExecutionState(2)==0)throw new InvalidOperationException("Guest display could not be awakened for the input test.");Thread.Sleep(300);
        if(CopyWindows().Length!=0)throw new InvalidOperationException("An existing shell file operation is present; test refused.");
        var copy=new VmExplorerCopy(root);
        try {
            Directory.CreateDirectory(copy.source);Directory.CreateDirectory(copy.target);
            var bytes=new byte[4096];for(int i=0;i<bytes.Length;i++)bytes[i]=(byte)(i%251);
            for(int i=0;i<Count;i++){bytes[0]=(byte)(i%251);File.WriteAllBytes(Path.Combine(copy.source,i.ToString("D5")+".bin"),bytes);}
            Exception launchError=null;
            var launch=new Thread(()=>{try{OpenFolder(copy.source);Shortcut(0x41);Shortcut(0x43);Thread.Sleep(300);OpenFolder(copy.target);Shortcut(0x56);}catch(Exception error){launchError=error;}});
            launch.SetApartmentState(ApartmentState.STA);launch.IsBackground=true;launch.Start();
            var timer=Stopwatch.StartNew();AutomationElement pause=null;
            while(timer.ElapsedMilliseconds<25000){
                if(launchError!=null)throw launchError;
                var windows=CopyWindows();if(windows.Length>1)throw new InvalidOperationException("More than one copy window appeared; do not automate unrelated operations.");
                if(windows.Length==1){copy.window=windows[0];pause=Button(copy.window,false);if(pause!=null)break;}
                Thread.Sleep(50);
            }
            if(pause==null)throw new InvalidOperationException("No real Explorer copy pause control appeared; coverage incomplete.");
            copy.pid=copy.window.Current.ProcessId;
            var identity=ExtremeWindows.Processes(ExtremeWindows.Services()).SingleOrDefault(p=>p.Pid==copy.pid);
            if(identity==null||!identity.Verified||identity.Session!=Process.GetCurrentProcess().SessionId||identity.Sid!=ExtremeWindows.CurrentSid||!identity.Image.Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Copy dialog is not owned by the current user's Explorer.");
            copy.creation=identity.Creation;((InvokePattern)pause.GetCurrentPattern(InvokePattern.Pattern)).Invoke();copy.paused=true;
            timer.Restart();while(timer.ElapsedMilliseconds<10000&&Button(copy.window,true)==null)Thread.Sleep(100);
            if(Button(copy.window,true)==null)throw new InvalidOperationException("Copy did not reach a real paused state.");
            Thread.Sleep(1000);int first=copy.Copied();Thread.Sleep(1000);int second=copy.Copied();
            if(first<=0||first>=Count||first!=second)throw new InvalidOperationException("Cannot prove the copy is incomplete and paused.");
            copy.pausedCount=second;copy.copyHandle=new IntPtr(copy.window.Current.NativeWindowHandle);ShowWindow(copy.copyHandle,6);Thread.Sleep(300);
            if(!IsIconic(copy.copyHandle))throw new InvalidOperationException("Copy dialog did not minimize; minimized-copy coverage missing.");
            new XDocument(new XElement("ExplorerCopy",new XAttribute("source",copy.source),new XAttribute("target",copy.target),new XAttribute("files",Count),new XAttribute("copied",second),new XAttribute("pid",copy.pid),new XAttribute("creation",copy.creation),new XAttribute("paused",true),new XAttribute("minimized",true))).Save(Path.Combine(root,"explorer-copy-start.xml"));
            return copy;
        }catch{copy.Dispose();throw;}
    }
    static AutomationElement Button(AutomationElement window,bool resume){
        foreach(AutomationElement button in window.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button))){string name=button.Current.Name;if(resume?(name.Contains("继续")||name.Contains("恢复")||name.IndexOf("Resume",StringComparison.OrdinalIgnoreCase)>=0):(name.Contains("暂停")||name.IndexOf("Pause",StringComparison.OrdinalIgnoreCase)>=0))return button;}
        return null;
    }
    int Copied(){return Directory.GetFiles(target,"*.bin",SearchOption.AllDirectories).Length;}
    internal XElement Observe(){
        bool alive=ExtremeWindows.Alive(pid,creation),dialog=false,minimized=copyHandle!=IntPtr.Zero&&IsIconic(copyHandle),resume=false;
        try{resume=Button(window,true)!=null;dialog=window.Current.ProcessId==pid&&(resume||minimized);}catch(ElementNotAvailableException){}
        int count=Copied();return new XElement("PausedExplorerCopy",new XAttribute("pid",pid),new XAttribute("sameProcessAlive",alive),new XAttribute("resumeControlAccessible",resume),new XAttribute("minimized",minimized),new XAttribute("copied",count),new XAttribute("samePausedCount",count==pausedCount),new XAttribute("passed",alive&&dialog&&count==pausedCount&&count>0&&count<Count));
    }
    internal XElement Finish(){
        var during=Observe();if(!(bool)during.Attribute("passed"))throw new InvalidOperationException("Paused copy did not survive the mode.");
        Resume();var timer=Stopwatch.StartNew();while(timer.Elapsed<TimeSpan.FromMinutes(3)&&Copied()!=Count)Thread.Sleep(500);
        bool valid=Copied()==Count;
        foreach(string original in Directory.GetFiles(source,"*.bin")){string destination=Path.Combine(target,Path.GetFileName(original));if(!File.Exists(destination)||!File.ReadAllBytes(original).SequenceEqual(File.ReadAllBytes(destination))){valid=false;break;}}
        var result=new XElement("ExplorerCopyCompletion",during,new XAttribute("files",Copied()),new XAttribute("byteIdentical",valid),new XAttribute("passed",valid));new XDocument(result).Save(Path.Combine(root,"explorer-copy-complete.xml"));return result;
    }
    internal XElement InjectDesktopCrash(){
        if(!ExtremeVmGate.Allowed())throw new InvalidOperationException("Marked guest required for fault injection.");
        var before=Observe();if(!(bool)before.Attribute("passed"))throw new InvalidOperationException("Copy protection must be observed before fault injection.");
        if(!WindowSnapshot().Elements("Window").Any(w=>(int)w.Attribute("pid")==pid&&(string)w.Attribute("class")=="Progman"))throw new InvalidOperationException("Copy owner is not the verified desktop Explorer; fault coverage refused.");
        using(var process=Process.GetProcessById(pid)){
            if(process.StartTime.ToUniversalTime().ToFileTimeUtc()!=creation)throw new InvalidOperationException("Original Explorer identity changed.");
            process.Kill();if(!process.WaitForExit(5000))throw new InvalidOperationException("Injected Explorer exit was not observed.");
        }
        paused=false;
        bool missing=!ExtremeWindows.ExplorerRunning(Process.GetCurrentProcess().SessionId,ExtremeWindows.CurrentSid);
        var result=new XElement("InjectedExplorerFault",new XAttribute("pid",pid),new XAttribute("creation",creation),new XAttribute("originalProcessExited",!ExtremeWindows.Alive(pid,creation)),new XAttribute("desktopMissing",missing),new XAttribute("sourceFilesPresent",Directory.GetFiles(source,"*.bin").Length==Count),before);
        new XDocument(result).Save(Path.Combine(root,"explorer-fault.xml"));if(!missing)throw new InvalidOperationException("Desktop did not disappear; missing-desktop recovery coverage incomplete.");return result;
    }
    void Resume(){if(!paused)return;try{if(copyHandle!=IntPtr.Zero){ShowWindow(copyHandle,9);Thread.Sleep(300);}var resume=Button(window,true);if(resume!=null){((InvokePattern)resume.GetCurrentPattern(InvokePattern.Pattern)).Invoke();paused=false;}}catch(ElementNotAvailableException){paused=false;}}
    public void Dispose(){Resume();}
    [ThreadStatic]static IntPtr activeFolder;
    static void OpenFolder(string path){
        using(Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+path+"\""){UseShellExecute=false})){}
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));var timer=Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<15000){
            foreach(dynamic browser in shell.Windows())try{
                string location=(string)browser.LocationURL;Uri uri;
                if(!Uri.TryCreate(location,UriKind.Absolute,out uri)||!uri.IsFile||!uri.LocalPath.TrimEnd('\\').Equals(path.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))continue;
                IntPtr handle=new IntPtr((long)browser.HWND);int processId;GetWindowThreadProcessId(handle,out processId);
                var identity=ExtremeWindows.Processes(ExtremeWindows.Services()).SingleOrDefault(p=>p.Pid==processId);
                if(identity==null||!identity.Verified||identity.Session!=Process.GetCurrentProcess().SessionId||identity.Sid!=ExtremeWindows.CurrentSid||!identity.Image.Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Folder view owner is not verified Explorer.");
                var folder=AutomationElement.FromHandle(handle);ShowWindow(handle,9);
                int foregroundPid;uint foreground=GetWindowThreadProcessId(GetForegroundWindow(),out foregroundPid),current=GetCurrentThreadId();bool attached=foreground!=0&&foreground!=current&&AttachThreadInput(current,foreground,true);
                try{SetForegroundWindow(handle);}finally{if(attached)AttachThreadInput(current,foreground,false);}
                var view=folder.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.ClassNameProperty,"UIItemsView"));if(view==null)throw new InvalidOperationException("Explorer item view not found.");
                if(GetForegroundWindow()!=handle)throw new InvalidOperationException("Explorer folder did not receive focus; no input sent.");
                var bounds=view.Current.BoundingRectangle;int width=GetSystemMetrics(0),height=GetSystemMetrics(1);int x=(int)(bounds.Left+bounds.Width/2),y=(int)(bounds.Top+bounds.Height/2);
                if(bounds.IsEmpty||x<0||y<0||x>=width||y>=height)throw new InvalidOperationException("Guest item view is outside the verified screen.");
                var click=new[]{new KeyInput{MouseX=x*65535/(width-1),MouseY=y*65535/(height-1),MouseFlags=0x8001},new KeyInput{MouseFlags=2},new KeyInput{MouseFlags=4}};
                if(SendInput((uint)click.Length,click,Marshal.SizeOf(typeof(KeyInput)))!=click.Length)throw new InvalidOperationException("Guest folder focus click was not accepted.");Thread.Sleep(250);
                if(GetForegroundWindow()!=handle)throw new InvalidOperationException("Guest Explorer focus changed.");activeFolder=handle;return;
            }catch(COMException){}
            Thread.Sleep(100);
        }
        throw new TimeoutException("Real Explorer folder view not available.");
    }
    static void Shortcut(ushort key){
        if(activeFolder==IntPtr.Zero||GetForegroundWindow()!=activeFolder)throw new InvalidOperationException("Test Explorer focus changed; no keys sent.");
        var inputs=new[]{new KeyInput{Type=1,Key=0x11},new KeyInput{Type=1,Key=key},new KeyInput{Type=1,Key=key,Flags=2},new KeyInput{Type=1,Key=0x11,Flags=2}};
        if(SendInput((uint)inputs.Length,inputs,Marshal.SizeOf(typeof(KeyInput)))!=inputs.Length)throw new InvalidOperationException("Guest-only keyboard input was not fully accepted.");Thread.Sleep(150);
    }
}
