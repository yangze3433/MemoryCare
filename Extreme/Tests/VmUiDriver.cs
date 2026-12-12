using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Xml.Linq;
using MemoryCare.Extreme;

// Drives the real VM-only GUI using accessibility controls. No production bypass.
internal static class VmUiDriver {
    static readonly string Installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"MemoryCare","MemoryCare.Extreme.exe");
    static readonly string Settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MemoryCare");
    internal static int CheckTestMode(string root){
        if(Directory.EnumerateFileSystemEntries(root).Any()||RecoverySetup.HasPending())throw new InvalidOperationException("Fresh results and restored guest required.");
        RecoverySetup.RemoveTasksIfSafe();
        string exe=Installed;
        using(var process=Process.Start(new ProcessStartInfo(exe){UseShellExecute=false}))try{
            AutomationElement main=null;Wait(()=>{process.Refresh();if(process.HasExited)throw new InvalidOperationException("GUI exited.");if(process.MainWindowHandle==IntPtr.Zero)return false;main=AutomationElement.FromHandle(process.MainWindowHandle);return main!=null;},30000);
            var launch=Find(main,"测试模式",ControlType.Button);Wait(()=>launch.Current.IsEnabled,30000);Click(launch);AutomationElement window=null;
            Wait(()=>{window=AutomationElement.RootElement.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty,process.Id),new PropertyCondition(AutomationElement.NameProperty,"测试模式 · MemoryCare")));return window!=null;},15000);
            window.SetFocus();ConfirmAction(process,Find(window,"测试勾选的内存项目",ControlType.Button),"内存接口测试");
            Wait(()=>{var labels=window.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text));return labels.Cast<AutomationElement>().Any(c=>c.Current.Name.StartsWith("测试结束：",StringComparison.Ordinal));},180000);
            var allControls=window.FindAll(TreeScope.Descendants,Condition.TrueCondition).Cast<AutomationElement>().ToArray();
            File.WriteAllLines(Path.Combine(root,"test-mode-ui.txt"),allControls.Select(c=>c.Current.ControlType.ProgrammaticName+" | "+c.Current.Name));
            string summary=allControls.Where(c=>c.Current.ControlType==ControlType.Text).Select(c=>c.Current.Name).First(n=>n.StartsWith("测试结束：",StringComparison.Ordinal));
            var match=System.Text.RegularExpressions.Regex.Match(summary,@"请求完成 (\d+)，失败 (\d+)");bool globals=match.Success&&int.Parse(match.Groups[1].Value)>=7&&int.Parse(match.Groups[2].Value)==0;
            string[] names={"应用工作集","修改后的页面列表","待机列表 · 优先级 0","待机列表 · 全部","系统文件缓存工作集","修改后的文件缓存","注册表缓存","合并内存列表"};
            bool eight=names.All(name=>allControls.Any(c=>c.Current.Name.StartsWith(name,StringComparison.Ordinal)));
            var evidence=new XElement("MemoryOperations",new XElement("Summary",summary),names.Select(name=>new XElement("Item",new XAttribute("name",name),new XAttribute("visible",allControls.Any(c=>c.Current.Name.StartsWith(name,StringComparison.Ordinal))))));
            ConfirmAction(process,Find(window,"检查 / 修复恢复入口",ControlType.Button),"准备恢复入口");
            Wait(()=>window.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text)).Cast<AutomationElement>().Any(c=>c.Current.Name.StartsWith("三项恢复入口已通过检查",StringComparison.Ordinal)),45000);
            dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));scheduler.Connect();dynamic folder=scheduler.GetFolder(@"\MemoryCareRecovery");string helper=(string)folder.GetTask("SystemRecovery").Definition.Actions.Item(1).Path;string[] problems=RecoverySetup.TaskProblems(helper,ExtremeWindows.CurrentSid);bool recovery=problems.Length==0;
            OpenWithRisk(process,Find(window,"打开极限模式测试",ControlType.Button));Wait(()=>ModeWindow(process)!=null,10000);bool extreme=ModeWindow(process)!=null;
            ((WindowPattern)ModeWindow(process).GetCurrentPattern(WindowPattern.Pattern)).Close();Wait(()=>ModeWindow(process)==null||ModeWindow(process).Current.IsOffscreen,10000);
            bool exit=process.CloseMainWindow()&&process.WaitForExit(15000)&&process.ExitCode==0;bool passed=eight&&globals&&recovery&&extreme&&exit;
            string hash;using(var sha=System.Security.Cryptography.SHA256.Create())using(var input=File.OpenRead(exe))hash=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
            new XDocument(new XElement("Verification",new XAttribute("scenario","test-mode"),new XAttribute("passed",passed),new XAttribute("guiSha256",hash),new XAttribute("eightRows",eight),new XAttribute("sevenGlobalRequestsCompleted",globals),new XAttribute("recoveryTasksPreparedAndVerified",recovery),new XAttribute("extremeEntryAvailable",extreme),new XAttribute("cleanExit",exit),evidence,new XElement("RecoveryProblems",problems.Select(p=>new XElement("Problem",p))))).Save(Path.Combine(root,"verification.xml"));return passed?0:1;
        }catch(Exception error){try{var windows=AutomationElement.RootElement.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ProcessIdProperty,process.Id));foreach(AutomationElement element in windows)File.AppendAllText(Path.Combine(root,"test-mode-state.txt"),element.Current.Name+Environment.NewLine);File.AppendAllText(Path.Combine(root,"test-mode-state.txt"),error.ToString());}catch{}throw;}
        finally{if(!process.HasExited)process.Kill();}
    }
    static AutomationElement RiskWindow(Process process){return AutomationElement.RootElement.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty,process.Id),new PropertyCondition(AutomationElement.NameProperty,"极限模式风险提示")));}
    static void OpenWithRisk(Process process,AutomationElement entry){Click(entry);AutomationElement risk=null;Wait(()=>{risk=RiskWindow(process);return risk!=null;},15000);Click(Find(risk,"已了解风险，打开极限模式",ControlType.Button));Wait(()=>RiskWindow(process)==null,10000);}
    internal static void RecoverFromRisk(Process process,string root){
        try{
        var main=AutomationElement.FromHandle(process.MainWindowHandle);Click(Find(main,"极限模式",ControlType.Button));AutomationElement risk=null;Wait(()=>{risk=RiskWindow(process);return risk!=null;},15000);
        string id=(string)XDocument.Load(Path.Combine(root,"entered.xml")).Root.Attribute("id");var store=new JournalStore(RecoverySetup.JournalPath(id),RecoverySetup.CreateSecureFile);
        Click(Find(risk,"取消",ControlType.Button));Wait(()=>RiskWindow(process)==null,10000);bool activeAfterCancel;using(store.Lock())activeAfterCancel=store.Load().Phase==ModePhase.Active;
        if(!activeAfterCancel)throw new InvalidOperationException("Cancelling risk changed the active mode.");
        Click(Find(main,"极限模式",ControlType.Button));Wait(()=>{risk=RiskWindow(process);return risk!=null;},15000);
        bool underlying=Find(ModeWindow(process),"退出 / 重试恢复",ControlType.Button).Current.IsEnabled;
        var exit=Find(risk,"退出 / 重试恢复",ControlType.Button);bool enabled=exit.Current.IsEnabled;Click(exit);
        Wait(()=>!RecoverySetup.HasPending(),90000);bool stays=RiskWindow(process)!=null;
        Click(Find(RiskWindow(process),"取消",ControlType.Button));Wait(()=>RiskWindow(process)==null,10000);
        bool passed=underlying&&enabled&&stays&&!RecoverySetup.HasPending();new XDocument(new XElement("RiskRecovery",new XAttribute("passed",passed),new XAttribute("activeAfterRiskCancel",activeAfterCancel),new XAttribute("existingExitEnabled",underlying),new XAttribute("promptExitEnabled",enabled),new XAttribute("promptRemainedOpenDuringRecovery",stays))).Save(Path.Combine(root,"risk-recovery-proof.xml"));if(!passed)throw new InvalidOperationException("Risk prompt blocked recovery.");
        }catch{try{if(!process.HasExited){process.CloseMainWindow();process.WaitForExit(90000);}}catch{}throw;}
    }
    static void ConfirmAction(Process process,AutomationElement button,string title){
        Exception failure=null;var invoke=new Thread(()=>{try{Click(button);}catch(Exception error){failure=error;}});invoke.IsBackground=true;invoke.Start();AutomationElement confirm=null;
        Wait(()=>{if(failure!=null)throw failure;var dialog=AutomationElement.RootElement.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty,process.Id),new PropertyCondition(AutomationElement.NameProperty,title)));if(dialog==null)return false;confirm=dialog.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),new PropertyCondition(AutomationElement.AutomationIdProperty,"1")));return confirm!=null;},15000);Click(confirm);
    }
    internal static int CheckSimple(string root){
        if(Directory.EnumerateFileSystemEntries(root).Any()||RecoverySetup.HasPending())throw new InvalidOperationException("Fresh results and no pending recovery required.");
        string exe=Installed;
        string preferences=Path.Combine(Settings,"preferences.xml");
        if(File.Exists(preferences)){
            var config=XDocument.Load(preferences);var automatic=config.Root.Element("Automatic");
            if(automatic!=null&&(bool?)automatic.Attribute("enabled")==true)throw new InvalidOperationException("Refuse GUI test while guest automatic cleanup is enabled.");
        }
        using(var query=new System.Management.ManagementObjectSearcher("SELECT TotalVisibleMemorySize,FreePhysicalMemory FROM Win32_OperatingSystem"))foreach(System.Management.ManagementObject os in query.Get())using(os){if(Convert.ToUInt64(os["FreePhysicalMemory"])<Convert.ToUInt64(os["TotalVisibleMemorySize"])/4)throw new InvalidOperationException("This observation needs a guest with ample memory.");}
        var before=ExtremeWindows.Services().Where(s=>s.Name==VmFixtureChecks.Worker||s.Name==VmFixtureChecks.KeptService).ToArray();
        foreach(var fixture in ExtremeWindows.Processes(ExtremeWindows.Services()).Where(p=>p.Verified&&p.Sid==ExtremeWindows.CurrentSid&&p.Session==Process.GetCurrentProcess().SessionId&&(p.Image.Equals(VmFixtureChecks.ClosedImage,StringComparison.OrdinalIgnoreCase)||p.Image.Equals(VmFixtureChecks.KeptImage,StringComparison.OrdinalIgnoreCase)))){
            if(!ExtremeWindows.Alive(fixture.Pid,fixture.Creation))throw new InvalidOperationException("Fixture identity changed before arranging its window.");
            using(var fixtureProcess=Process.GetProcessById(fixture.Pid)){Wait(()=>{fixtureProcess.Refresh();return fixtureProcess.MainWindowHandle!=IntPtr.Zero;},15000);var fixtureWindow=AutomationElement.FromHandle(fixtureProcess.MainWindowHandle);((WindowPattern)fixtureWindow.GetCurrentPattern(WindowPattern.Pattern)).SetWindowVisualState(WindowVisualState.Minimized);}
        }
        using(var process=Process.Start(new ProcessStartInfo(exe){UseShellExecute=false}))try{
            AutomationElement window=null;Wait(()=>{process.Refresh();if(process.HasExited)throw new InvalidOperationException("Simple GUI exited.");if(process.MainWindowHandle==IntPtr.Zero)return false;window=AutomationElement.FromHandle(process.MainWindowHandle);return window!=null;},30000);
            var homeAction=Find(window,"一键安全清理",ControlType.Button);bool first=!homeAction.Current.IsOffscreen&&Find(window,"首页",ControlType.Text)!=null;
            var start=Find(window,"一键安全清理",ControlType.Button);Wait(()=>start.Current.IsEnabled,30000);Thread.Sleep(2000);
            window.SetFocus();ClickNative(start,process.Id);Wait(()=>{uint foreground;GetWindowThreadProcessId(GetForegroundWindow(),out foreground);return foreground==(uint)process.Id;},10000);
            bool completed=false;Wait(()=>{var names=window.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text)).Cast<AutomationElement>().Select(c=>c.Current.Name).ToArray();completed=names.Contains("安全清理完成");return completed||names.Any(n=>n=="未完成清理，请查看原因"||n=="本次未能完成清理"||n=="部分完成，有项目未能处理"||n=="清理已停止，请查看原因。");},90000);
            if(!completed){var detail=window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"展开清理详情"));if(detail!=null){object pattern;if(detail.TryGetCurrentPattern(InvokePattern.Pattern,out pattern))((InvokePattern)pattern).Invoke();}Thread.Sleep(250);var texts=window.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text));File.WriteAllLines(Path.Combine(root,"simple-outcome-details.txt"),texts.Cast<AutomationElement>().Select(c=>c.Current.Name));}
            bool dashboards=new[]{"物理内存仪表盘","虚拟内存仪表盘","系统文件缓存仪表盘"}.All(name=>window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,name))!=null);
            bool noConfirmation=AutomationElement.RootElement.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty,process.Id),new PropertyCondition(AutomationElement.NameProperty,"清理六项")))==null;
            var after=ExtremeWindows.Services();bool services=before.Length==2&&before.All(s=>after.Any(a=>a.Name==s.Name&&a.Running==s.Running));
            bool desktop=ExtremeWindows.ExplorerRunning(Process.GetCurrentProcess().SessionId,ExtremeWindows.CurrentSid),pending=RecoverySetup.HasPending();
            bool closed=process.CloseMainWindow()&&process.WaitForExit(15000)&&process.ExitCode==0;
            bool passed=first&&completed&&dashboards&&noConfirmation&&services&&desktop&&!pending&&closed;
            string guiHash;using(var sha=System.Security.Cryptography.SHA256.Create())using(var input=File.OpenRead(exe))guiHash=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
            new XDocument(new XElement("Verification",new XAttribute("scenario","simple-click"),new XAttribute("guiSha256",guiHash),new XAttribute("passed",passed),new XAttribute("defaultSimplePage",first),new XAttribute("oneRealClick",true),new XAttribute("input","marked-VM-only mouse click"),new XAttribute("fixtureWindowsMinimizedForInput",true),new XAttribute("lowOccupancyCleanupCompleted",completed),new XAttribute("threeDashboards",dashboards),new XAttribute("noConfirmation",noConfirmation),new XAttribute("fixtureServicesUnchanged",services),new XAttribute("desktopPresent",desktop),new XAttribute("noPendingRecovery",!pending),new XAttribute("cleanExit",closed))).Save(Path.Combine(root,"verification.xml"));return passed?0:1;
        }catch(Exception error){
            try{var rootWindow=AutomationElement.FromHandle(process.MainWindowHandle);var controls=rootWindow.FindAll(TreeScope.Descendants,new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)));foreach(AutomationElement control in controls)File.AppendAllText(Path.Combine(root,"simple-ui-state.txt"),control.Current.Name+Environment.NewLine);File.AppendAllText(Path.Combine(root,"simple-ui-state.txt"),error.Message);}catch{}
            throw;
        }finally{if(!process.HasExited)process.Kill();}
    }
    [StructLayout(LayoutKind.Sequential)]struct MousePoint {public int X,Y;}
    [DllImport("user32.dll")]static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(MousePoint point);
    [DllImport("user32.dll")]static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
    static void ClickNative(AutomationElement element,int owner){
        if(!ExtremeVmGate.Allowed()||Environment.MachineName!="MEMCARE-TEST"||Process.GetCurrentProcess().SessionId<=0||element.Current.ProcessId!=owner)throw new InvalidOperationException("VM-only input identity check failed.");
        System.Windows.Point clickable;if(!element.TryGetClickablePoint(out clickable))throw new InvalidOperationException("Real GUI button has no clickable point.");
        var point=new MousePoint {X=(int)clickable.X,Y=(int)clickable.Y};uint actual;GetWindowThreadProcessId(WindowFromPoint(point),out actual);if(actual!=(uint)owner)throw new InvalidOperationException("Real GUI button is occluded by another process; no input sent.");
        if(!SetCursorPos(point.X,point.Y))throw new InvalidOperationException("Guest cursor placement failed.");mouse_event(0x0002,0,0,0,UIntPtr.Zero);mouse_event(0x0004,0,0,0,UIntPtr.Zero);
    }
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
    internal static void CheckExitWindowAfterMinimize(Process process,string root){
        try{
            var window=ModeWindow(process);IntPtr handle=new IntPtr(window.Current.NativeWindowHandle);var pattern=(WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern);
            pattern.SetWindowVisualState(WindowVisualState.Minimized);
            Thread.Sleep(500);
            Wait(()=>IsWindowVisible(handle)&&!IsIconic(handle),10000);
            bool visible=IsWindowVisible(handle)&&!IsIconic(handle)&&!process.HasExited;
            new XDocument(new XElement("ExitWindowAfterMinimize",new XAttribute("observedAfterMilliseconds",500),new XAttribute("visible",visible),new XAttribute("minimized",IsIconic(handle)),new XAttribute("passed",visible))).Save(Path.Combine(root,"gui-visibility.xml"));
            if(!visible)throw new InvalidOperationException("Exit window was hidden after minimize.");
        }catch{if(!process.HasExited)process.Kill();throw;}
    }
    internal static Process Start(string root,bool closeDuringEntry=false,bool release=false,bool chooseKeptInUi=false) {
        string folder=Path.GetDirectoryName(typeof(VmUiDriver).Assembly.Location);
        string exe=release?Installed:Path.Combine(folder,"MemoryCare.ExtremeVmTest.exe");
        string settingsDirectory=release?Settings:folder;Directory.CreateDirectory(settingsDirectory);
        var preferences=new ExtremePreferences();preferences.ApprovedServices.Add(VmFixtureChecks.Worker);
        preferences.WhiteImages.Add(typeof(VmUiDriver).Assembly.Location);
        if(!chooseKeptInUi)preferences.WhiteImages.Add(VmFixtureChecks.KeptImage);
        preferences.WhiteServices.Add(VmFixtureChecks.KeptService);
        preferences.Save(Path.Combine(settingsDirectory,"extreme-whitelist.xml"));
        var existing=new System.Collections.Generic.HashSet<string>(RecoverySetup.Journals(),StringComparer.OrdinalIgnoreCase);
        string originalPower=ExtremeWindows.ActivePowerScheme();
        string guiHash;using(var sha=System.Security.Cryptography.SHA256.Create())using(var input=File.OpenRead(exe))guiHash=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
        var process=Process.Start(new ProcessStartInfo(exe){UseShellExecute=false});
        try {
            AutomationElement window=null;Wait(()=>{process.Refresh();if(process.HasExited)throw new InvalidOperationException("GUI exited before entry.");if(process.MainWindowHandle==IntPtr.Zero)return false;window=AutomationElement.FromHandle(process.MainWindowHandle);return window!=null;},30000);
            File.AppendAllText(Path.Combine(root,"ui-driver.log"),"Main window found\r\n");
            OpenWithRisk(process,Find(window,"极限模式",ControlType.Button));
            Wait(()=>{window=ModeWindow(process);return window!=null;},15000);
            if(chooseKeptInUi){
                ((SelectionItemPattern)Find(window,"自选白名单",ControlType.TabItem).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                Click(Find(window,"批量选择运行应用",ControlType.Button));AutomationElement picker=null;
                Wait(()=>{picker=AutomationElement.RootElement.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty,process.Id),new PropertyCondition(AutomationElement.NameProperty,"选择保留的应用")));return picker!=null;},30000);
                var choice=Find(picker,Path.GetFileNameWithoutExtension(VmFixtureChecks.KeptImage),ControlType.ListItem);
                ((SelectionItemPattern)choice.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                Click(Find(picker,"添加选中的 1 项",ControlType.Button));
                AutomationElement whiteList=null;
                Wait(()=>{window=ModeWindow(process);if(window==null)return false;whiteList=window.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.NameProperty,"自选白名单中等图标"),new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.List)));return whiteList!=null;},15000);
                Wait(()=>whiteList.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.NameProperty,Path.GetFileNameWithoutExtension(VmFixtureChecks.KeptImage)),new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem)))!=null,15000);
                string saved=Path.Combine(settingsDirectory,"extreme-whitelist.xml");if(!ExtremePreferences.Load(saved).WhiteImages.Contains(VmFixtureChecks.KeptImage))throw new InvalidOperationException("Application picker did not persist the chosen image.");
                new XDocument(new XElement("ApplicationPicker",new XAttribute("saved",true),new XAttribute("image",VmFixtureChecks.KeptImage),new XAttribute("throughRealUi",true))).Save(Path.Combine(root,"whitelist-picker-proof.xml"));
            }
            var scan=Find(window,"扫描并生成只读计划",ControlType.Button);
            Wait(()=>scan.Current.IsEnabled,30000);Thread.Sleep(1000);Click(scan);
            File.AppendAllText(Path.Combine(root,"ui-driver.log"),"Scan clicked\r\n");
            AutomationElement enter=null;Wait(()=>{enter=Find(window,"进入极限模式",ControlType.Button);return enter.Current.IsEnabled;},30000);
            File.AppendAllText(Path.Combine(root,"ui-driver.log"),"Enter enabled\r\n");
            // Invocation may wait for the modal confirmation; keep the controller free.
            Exception invokeError=null;
            var invoke=new Thread(()=>{try{Click(enter);}catch(Exception e){invokeError=e;}});invoke.IsBackground=true;invoke.Start();
            AutomationElement confirm=null;
            Wait(()=>{
                if(invokeError!=null)throw invokeError;
                var dialog=AutomationElement.RootElement.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty,process.Id),new PropertyCondition(AutomationElement.NameProperty,release?"进入极限模式":"极限模式测试")));
                if(dialog==null)return false;
                confirm=dialog.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),new PropertyCondition(AutomationElement.AutomationIdProperty,"1")));
                return confirm!=null;
            },15000);
            File.AppendAllText(Path.Combine(root,"ui-driver.log"),"Confirmation found\r\n");
            Click(confirm);
            var timer=Stopwatch.StartNew();ModeSession active=null;
            while(timer.Elapsed<TimeSpan.FromMinutes(5)) {
                if(process.HasExited)throw new InvalidOperationException("GUI exited during entry.");
                if(closeDuringEntry){
                    var paths=RecoverySetup.Journals().Where(p=>!existing.Contains(p)).ToArray();
                    if(paths.Length==1)using(var service=new System.ServiceProcess.ServiceController(VmFixtureChecks.Worker)){
                        string power=ExtremeWindows.ActivePowerScheme();
                        if(service.Status==System.ServiceProcess.ServiceControllerStatus.Stopped&&power==ExtremeWindows.HighPerformance&&power!=originalPower){
                            if(Find(window,"退出 / 重试恢复",ControlType.Button).Current.IsEnabled)throw new InvalidOperationException("Entry already completed; partial-entry coverage was missed.");
                            bool desktop=ExtremeWindows.ExplorerRunning(Process.GetCurrentProcess().SessionId,ExtremeWindows.CurrentSid);long created=ExtremeWindows.Creation(process.Id);
                            if(!process.CloseMainWindow())throw new InvalidOperationException("Real GUI close request was not accepted.");
                            string id=Path.GetFileName(Path.GetDirectoryName(paths[0]));Guid.ParseExact(id,"N");
                            new XDocument(new XElement("EntryCloseRequest",new XAttribute("id",id),new XAttribute("ownerPid",process.Id),new XAttribute("ownerCreation",created),new XAttribute("powerChanged",true),new XAttribute("originalPower",originalPower),new XAttribute("powerAtRequest",power),new XAttribute("stoppedService",VmFixtureChecks.Worker),new XAttribute("entryNotComplete",true),new XAttribute("desktopPresentAtRequest",desktop),new XAttribute("closeRequestAccepted",true))).Save(Path.Combine(root,"entry-close-request.xml"));
                            return process;
                        }
                    }
                    Thread.Sleep(20);continue;
                }
                foreach(string path in RecoverySetup.Journals().Where(p=>!existing.Contains(p))) {
                    var store=new JournalStore(path,RecoverySetup.CreateSecureFile){LockTimeoutMilliseconds=closeDuringEntry?250:1000};
                    try {using(store.Lock()){
                        var session=store.Load();if(session.OwnerPid!=process.Id||session.OwnerCreation!=ExtremeWindows.Creation(process.Id)||session.Phase!=ModePhase.Active)continue;
                        if(session.Changes.All(c=>c.State!=ChangeState.Planned&&c.State!=ChangeState.Prepared))active=session;
                    }}
                    catch(JournalBusyException){}
                }
                if(active!=null) {
                    var exit=Find(window,"退出 / 重试恢复",ControlType.Button);
                    if(exit.Current.IsEnabled)break;
                    active=null;
                }
                Thread.Sleep(closeDuringEntry?20:500);
            }
            if(active==null)throw new InvalidOperationException("GUI did not finish actual entry.");
            new XDocument(new XElement("Entered",new XAttribute("id",active.Id),new XAttribute("guardPid",active.GuardPid),new XAttribute("guardCreation",active.GuardCreation),new XAttribute("realGui",true),new XAttribute("guiSha256",guiHash))).Save(Path.Combine(root,"entered.xml"));
            return process;
        }catch {
            try {
                var window=AutomationElement.FromHandle(process.MainWindowHandle);
                var controls=window.FindAll(TreeScope.Descendants,new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit),new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)));
                foreach(AutomationElement control in controls){object value;string text=control.TryGetCurrentPattern(ValuePattern.Pattern,out value)?((ValuePattern)value).Current.Value:control.Current.Name;File.AppendAllText(Path.Combine(root,"ui-state.txt"),control.Current.ControlType.ProgrammaticName+" enabled="+control.Current.IsEnabled+" "+text+Environment.NewLine);}
            }catch{}
            // Only the dedicated GUI child is targeted; its independent recovery remains.
            try{if(!process.HasExited)process.Kill();}catch{}
            process.Dispose();throw;
        }
    }
    static AutomationElement ModeWindow(Process process) {
        return AutomationElement.RootElement.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty,process.Id),new PropertyCondition(AutomationElement.NameProperty,"极限模式 · MemoryCare")));
    }
    internal static void CloseModeWindow(Process process,string root) {
        var window=ModeWindow(process);if(window==null)throw new InvalidOperationException("Independent mode window missing.");
        ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close();
        Wait(()=>{if(process.HasExited)throw new InvalidOperationException("Closing the mode window also exited the application.");var current=ModeWindow(process);return current==null||current.Current.IsOffscreen;},90000);
        process.Refresh();bool mainVisible=IsWindowVisible(process.MainWindowHandle);
        new XDocument(new XElement("ModeWindowClose",new XAttribute("applicationAlive",!process.HasExited),new XAttribute("mainWindowVisible",mainVisible),new XAttribute("passed",mainVisible))).Save(Path.Combine(root,"mode-window-close.xml"));
        if(!mainVisible)throw new InvalidOperationException("Normal window was not restored after closing the mode window.");
    }
    static AutomationElement Find(AutomationElement root,string name,ControlType type) {
        var element=root.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.NameProperty,name),new PropertyCondition(AutomationElement.ControlTypeProperty,type)));
        if(element==null)throw new InvalidOperationException("GUI control missing: "+name);return element;
    }
    static void Click(AutomationElement element) {((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();}
    static void Wait(Func<bool> ready,int milliseconds) {var timer=Stopwatch.StartNew();while(timer.ElapsedMilliseconds<milliseconds){if(ready())return;Thread.Sleep(200);}throw new TimeoutException("GUI automation condition timed out.");}
}
