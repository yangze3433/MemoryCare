using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MemoryCare.Extreme {
    public static class ExtremeWindows {
        public static readonly string HighPerformance="8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        const string ShellKey=@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessTimes(IntPtr handle,out long creation,out long exit,out long kernel,out long user);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool IsProcessCritical(IntPtr handle,out bool critical);
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr handle,uint flags,StringBuilder name,ref uint length);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr handle,int kind,out byte protection,uint size,out uint returned);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool TerminateProcess(IntPtr process,uint code);
        [DllImport("kernel32.dll",SetLastError=true)] static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback,IntPtr value);
        delegate bool WindowCallback(IntPtr window,IntPtr value);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent,WindowCallback callback,IntPtr value);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string className,string title);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
        [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr window,uint objectId,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out object accessible);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
        [DllImport("user32.dll",SetLastError=true)] static extern bool PostMessage(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window,uint command);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("kernel32.dll")] static extern void SetLastError(uint error);
        [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW",SetLastError=true)] static extern IntPtr GetWindowLongPtr(IntPtr window,int index);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder name,int capacity);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,StringBuilder text,int capacity);
        [StructLayout(LayoutKind.Sequential)] struct WindowRect {public int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out WindowRect rectangle);
        [StructLayout(LayoutKind.Sequential)] struct IoCounters {public ulong ReadOperations,WriteOperations,OtherOperations,ReadBytes,WriteBytes,OtherBytes;}
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessIoCounters(IntPtr process,out IoCounters counters);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root,out IntPtr guid);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root,ref Guid guid);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool GetTokenInformation(IntPtr token,int kind,out IntPtr information,int length,out int returned);
        [DllImport("advapi32.dll",EntryPoint="GetTokenInformation",SetLastError=true)] static extern bool GetTokenElevationType(IntPtr token,int kind,out int information,int length,out int returned);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct StartupInfo {public uint Size;public string Reserved,Desktop,Title;public uint X,Y,XSize,YSize,XCount,YCount,Fill,Flags;public short Show,ReservedCount;public IntPtr ReservedBytes,Input,Output,Error;}
        [StructLayout(LayoutKind.Sequential)] struct ProcessInfo {public IntPtr Process,Thread;public uint Pid,Tid;}
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcessWithTokenW(IntPtr token,uint logonFlags,string application,StringBuilder command,uint creationFlags,IntPtr environment,string directory,ref StartupInfo startup,out ProcessInfo process);
        static void Check(bool ok) {if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error());}
        public static string CurrentSid {get {using(var id=WindowsIdentity.GetCurrent())return id.User.Value;}}
        public static bool IsAdmin {get {using(var id=WindowsIdentity.GetCurrent())return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);}}
        public static long Creation(int pid) {using(var p=Process.GetProcessById(pid))return p.StartTime.ToUniversalTime().ToFileTimeUtc();}
        public static bool Alive(int pid,long creation) {try{using(var process=Process.GetProcessById(pid))return creation>0&&!process.HasExited&&process.StartTime.ToUniversalTime().ToFileTimeUtc()==creation;}catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}catch(Win32Exception){return false;}}
        static ProcessRecord ReadIdentity(IntPtr handle,int pid) {
            var result=new ProcessRecord {Pid=pid};bool critical;byte protection;uint returned;long created,exit,kernel,user;
            if(!GetProcessTimes(handle,out created,out exit,out kernel,out user)||!IsProcessCritical(handle,out critical)||NtQueryInformationProcess(handle,61,out protection,1,out returned)<0)return result;
            var buffer=new StringBuilder(32768);uint length=(uint)buffer.Capacity;if(!QueryFullProcessImageName(handle,0,buffer,ref length))return result;
            IntPtr token;if(!OpenProcessToken(handle,8,out token))return result;
            try {using(var id=new WindowsIdentity(token)){if(id.User==null)return result;result.Sid=id.User.Value;}}
            finally {CloseHandle(token);}
            result.Image=Path.GetFullPath(buffer.ToString());result.Name=Path.GetFileName(result.Image);result.Creation=created;result.Critical=critical;result.Protected=protection!=0;
            using(var process=Process.GetProcessById(pid))result.Session=process.SessionId;
            result.Verified=true;return result;
        }
        public static List<ProcessRecord> Processes(IEnumerable<ServiceRecord> services) {
            return ReadProcesses(new HashSet<int>(services.Where(s=>s.Pid>0).Select(s=>s.Pid)));
        }
        static HashSet<int> ServiceProcessIds() {
            var result=new HashSet<int>();
            using(var query=new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Service WHERE ProcessId > 0"))
            using(var items=query.Get())foreach(ManagementObject item in items)using(item)result.Add(Convert.ToInt32(item["ProcessId"]));
            return result;
        }
        static List<ProcessRecord> ReadProcesses(ISet<int> servicePids) {
            var result=new List<ProcessRecord>();
            using(var query=new ManagementObjectSearcher("SELECT Name,ProcessId,ParentProcessId,SessionId FROM Win32_Process"))foreach(ManagementObject item in query.Get())using(item) {
                int pid=Convert.ToInt32(item["ProcessId"]);var record=new ProcessRecord {Pid=pid,ParentPid=Convert.ToInt32(item["ParentProcessId"]),Session=Convert.ToInt32(item["SessionId"]),Name=Convert.ToString(item["Name"]),ServiceHost=servicePids.Contains(pid)};
                IntPtr handle=OpenProcess(0x1000,false,pid);
                if(handle!=IntPtr.Zero)try {var verified=ReadIdentity(handle,pid);verified.ParentPid=record.ParentPid;verified.ServiceHost=record.ServiceHost;if(verified.Verified)record=verified;}catch(Win32Exception){}catch(ArgumentException){}catch(InvalidOperationException){}finally {CloseHandle(handle);}
                result.Add(record);
            }
            return result;
        }
        public static string ServiceImage(string name) {
            string escaped=name.Replace("\\","\\\\").Replace("'","\\'");
            using(var query=new ManagementObjectSearcher("SELECT PathName FROM Win32_Service WHERE Name='"+escaped+"'"))foreach(ManagementObject item in query.Get())using(item){var match=Regex.Match(Convert.ToString(item["PathName"]),"^\\s*(?:\"([^\"]+\\.exe)\"|(.+?\\.exe)(?:\\s|$))",RegexOptions.IgnoreCase);if(match.Success){string image=Environment.ExpandEnvironmentVariables(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value);if(Path.IsPathRooted(image))return Path.GetFullPath(image);}}return "";
        }
        public static List<ServiceRecord> Services() {
            var pids=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var images=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            using(var query=new ManagementObjectSearcher("SELECT Name,ProcessId,PathName FROM Win32_Service"))foreach(ManagementObject item in query.Get())using(item){string name=Convert.ToString(item["Name"]);pids[name]=Convert.ToInt32(item["ProcessId"]);var match=Regex.Match(Convert.ToString(item["PathName"]),"^\\s*(?:\"([^\"]+\\.exe)\"|(.+?\\.exe)(?:\\s|$))",RegexOptions.IgnoreCase);if(match.Success){string image=Environment.ExpandEnvironmentVariables(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value);if(Path.IsPathRooted(image))images[name]=Path.GetFullPath(image);}}
            var result=new List<ServiceRecord>();
            foreach(var service in ServiceController.GetServices())using(service) {
                var record=new ServiceRecord {Name=service.ServiceName,DisplayName=service.DisplayName};pids.TryGetValue(record.Name,out record.Pid);
                string image;if(images.TryGetValue(record.Name,out image))record.Image=image;
                record.SystemManaged=string.IsNullOrEmpty(record.Image)||record.Image.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
                try {record.PerUser=((int)service.ServiceType&64)!=0;}catch(InvalidOperationException){record.PerUser=true;}catch(Win32Exception){record.PerUser=true;}
                try {record.Running=service.Status==ServiceControllerStatus.Running;}catch(InvalidOperationException){record.Running=true;}catch(Win32Exception){record.Running=true;}
                try {record.CanStop=record.Running&&service.CanStop;}catch(InvalidOperationException){}catch(Win32Exception){}
                // Query configuration independently: inability to stop a protected service
                // does not itself mean its dependency configuration is unavailable.
                try {foreach(var dependency in service.ServicesDependedOn)using(dependency)record.Dependencies.Add(dependency.ServiceName);record.DependenciesKnown=true;record.DependencySource="SCM";}
                catch(InvalidOperationException error){record.InspectionError=error.Message;}catch(Win32Exception error){record.InspectionError=error.Message;}
                if(!record.DependenciesKnown)try {
                    using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))using(var key=machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+record.Name,false)) {
                        string[] dependencies;
                        if(key!=null&&ExtremePolicy.SimpleRegistryDependencies(key.GetValue("DependOnService",null,RegistryValueOptions.DoNotExpandEnvironmentNames),key.GetValue("DependOnGroup",null,RegistryValueOptions.DoNotExpandEnvironmentNames),out dependencies)) {
                            record.Dependencies.Clear();record.Dependencies.AddRange(dependencies);record.DependenciesKnown=true;record.DependencySource="Registry (read only)";
                        }
                    }
                }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
                result.Add(record);
            }
            return result;
        }
        public static string ActivePowerScheme() {IntPtr value;uint error=PowerGetActiveScheme(IntPtr.Zero,out value);if(error!=0)throw new Win32Exception((int)error);try{return ((Guid)Marshal.PtrToStructure(value,typeof(Guid))).ToString();}finally{LocalFree(value);}}
        public static void SetPowerScheme(string text) {var guid=Guid.Parse(text);uint error=PowerSetActiveScheme(IntPtr.Zero,ref guid);if(error!=0)throw new Win32Exception((int)error);}
        public static string ShellRestartPolicy() {using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))using(var key=machine.OpenSubKey(ShellKey)) {
            var value=key==null?null:key.GetValue("AutoRestartShell",null,RegistryValueOptions.DoNotExpandEnvironmentNames);if(value==null)return "Missing";
            if(key.GetValueKind("AutoRestartShell")!=RegistryValueKind.DWord || ((int)value!=0 && (int)value!=1))throw new InvalidOperationException("桌面自动重启策略不是受支持的默认型值，拒绝修改。");return ((int)value).ToString();
        }}
        public static void SetShellRestartPolicy(string original) {using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))using(var key=machine.OpenSubKey(ShellKey,true)) {if(key==null)throw new InvalidOperationException("找不到 Windows 登录配置。");if(original=="Missing")key.DeleteValue("AutoRestartShell",false);else key.SetValue("AutoRestartShell",int.Parse(original),RegistryValueKind.DWord);key.Flush();}}
        public static bool ExplorerRunning(int session,string sid) {
            if(Process.GetCurrentProcess().SessionId!=session)return false;
            IntPtr shell=GetShellWindow();if(shell==IntPtr.Zero)return false;int pid;GetWindowThreadProcessId(shell,out pid);
            IntPtr handle=OpenProcess(0x1000,false,pid);if(handle==IntPtr.Zero)return false;
            try {var identity=ReadIdentity(handle,pid);string expected=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");return identity.Verified&&identity.Session==session&&identity.Sid==sid&&identity.Image.Equals(expected,StringComparison.OrdinalIgnoreCase);}
            catch(InvalidOperationException){return false;}catch(Win32Exception){return false;}catch(ArgumentException){return false;}
            finally {CloseHandle(handle);}
        }
        static bool IsCloakedShellHelper(IntPtr window,string kind,int pid) {
            if(kind!="ThumbnailDeviceHelperWnd"&&kind!="ApplicationFrameWindow")return false;
            int cloaked;if(DwmGetWindowAttribute(window,14,out cloaked,4)!=0||cloaked==0)return false;
            var title=new StringBuilder(256);GetWindowText(window,title,title.Capacity);if(title.Length!=0)return false;
            if(kind=="ThumbnailDeviceHelperWnd") {
                WindowRect rect;return GetWindowRect(window,out rect)&&rect.Right-rect.Left==1&&rect.Bottom-rect.Top==1;
            }
            // An unused Explorer-owned frame has only shell title/input children.
            // A frame hosting app content or a foreign process remains protected.
            int count=0;bool shellOnly=true;
            EnumChildWindows(window,delegate(IntPtr child,IntPtr unused) {
                int owner;GetWindowThreadProcessId(child,out owner);var name=new StringBuilder(256);
                if(owner!=pid||GetClassName(child,name,name.Capacity)==0||(name.ToString()!="ApplicationFrameTitleBarWindow"&&name.ToString()!="ApplicationFrameInputSinkWindow")){shellOnly=false;return false;}
                count++;return true;
            },IntPtr.Zero);
            return shellOnly&&count>0;
        }
        static object AccessibleProperty(object accessible,string name,params object[] indexes) {
            return accessible.GetType().InvokeMember(name,BindingFlags.GetProperty,null,accessible,indexes);
        }
        static bool IsEmptyCachedCopyWindow(IntPtr window) {
            IntPtr content=FindWindowEx(window,IntPtr.Zero,"DirectUIHWND",null);
            if(content==IntPtr.Zero||FindWindowEx(window,content,"DirectUIHWND",null)!=IntPtr.Zero)return false;
            Guid iid=new Guid("618736e0-3c3d-11cf-810c-00aa00389b71");object panel;
            int error=AccessibleObjectFromWindow(content,0xFFFFFFFC,ref iid,out panel);
            if(error!=0||panel==null)throw new ChangeSkippedException("无法核实文件操作窗口内容，保留桌面。");
            try {
                // The cached empty panel contains only its Details button. A
                // transfer, pause, error, or confirmation adds other content.
                if(Convert.ToInt32(AccessibleProperty(panel,"accRole",0))!=18||Convert.ToInt32(AccessibleProperty(panel,"accChildCount"))!=1)return false;
                object button=AccessibleProperty(panel,"accChild",1);if(button==null)return false;
                try {
                    string name=Convert.ToString(AccessibleProperty(button,"accName",0));
                    return Convert.ToInt32(AccessibleProperty(button,"accRole",0))==43&&Convert.ToInt32(AccessibleProperty(button,"accChildCount"))==0&&(name=="详细信息"||name=="More details");
                }finally{Marshal.ReleaseComObject(button);}
            }finally{Marshal.ReleaseComObject(panel);}
        }
        static void RequireIdleExplorer(IntPtr handle,int pid) {
            IoCounters before,after;
            string busy=null;
            bool enumerated=EnumWindows(delegate(IntPtr window,IntPtr unused){
                int owner;GetWindowThreadProcessId(window,out owner);if(owner!=pid)return true;
                var name=new StringBuilder(256);
                if(GetClassName(window,name,name.Capacity)==0){busy="窗口状态无法核实";return false;}
                string kind=name.ToString();
                // Hidden completed windows and a positively inspected empty
                // cached panel are idle. Transfers and unknown dialogs still block.
                if(kind=="OperationStatusWindow"){
                    var title=new StringBuilder(128);GetWindowText(window,title,title.Capacity);
                    if(!IsWindowVisible(window)&&Regex.IsMatch(title.ToString(),@"^\s*(?:已完成\s*100\s*%|100\s*%\s*complete)\s*$",RegexOptions.IgnoreCase))return true;
                    if(!IsWindowVisible(window)&&(title.ToString()=="进度"||title.ToString()=="Progress")&&IsEmptyCachedCopyWindow(window))return true;
                    busy="存在文件操作窗口（"+kind+"）";return false;
                }
                if(!IsWindowVisible(window))return true;
                if(new[]{"Progman","WorkerW","Shell_TrayWnd","Shell_SecondaryTrayWnd","CabinetWClass","ExploreWClass","EdgeUiInputTopWndClass"}.Contains(kind,StringComparer.Ordinal))return true;
                if(IsCloakedShellHelper(window,kind,pid))return true;
                WindowRect rectangle;
                // Explorer also owns zero-area message/listener windows. They have
                // no interactive surface; normal dialogs still fail closed.
                if(kind!="#32770"&&GetWindowRect(window,out rectangle)&&(rectangle.Right<=rectangle.Left||rectangle.Bottom<=rectangle.Top))return true;
                busy="存在对话框或其他活动窗口（"+kind+"）";return false;
            },IntPtr.Zero);
            if(busy!=null||!enumerated)throw new ChangeSkippedException("资源管理器"+(busy??"窗口检查失败")+"，保留桌面。");
            // Accessibility inspection itself may load Explorer resources. Measure
            // activity after those synchronous queries have completed.
            if(!GetProcessIoCounters(handle,out before))throw new ChangeSkippedException("无法核实资源管理器的文件活动，保留桌面。");
            System.Threading.Thread.Sleep(300);
            if(!GetProcessIoCounters(handle,out after)||after.ReadBytes!=before.ReadBytes||after.WriteBytes!=before.WriteBytes)throw new ChangeSkippedException("资源管理器正在读写文件或活动无法核实，保留桌面。");
        }
        static bool IsApplicationWindow(IntPtr window,int expectedPid) {
            int pid;
            if(window==IntPtr.Zero||GetWindowThreadProcessId(window,out pid)==0||pid!=expectedPid||
                !IsWindowVisible(window)||!IsWindowEnabled(window)||GetWindow(window,4)!=IntPtr.Zero)return false;
            var kind=new StringBuilder(256);
            if(GetClassName(window,kind,kind.Capacity)==0||kind.ToString()=="#32770")return false;
            // WS_EX_TOOLWINDOW / WS_EX_NOACTIVATE and invisible utility surfaces.
            SetLastError(0);
            long style=GetWindowLongPtr(window,-20).ToInt64();
            if((style==0&&Marshal.GetLastWin32Error()!=0)||(style&0x08000080)!=0)return false;
            WindowRect bounds;int cloaked;
            return GetWindowRect(window,out bounds)&&bounds.Right>bounds.Left&&bounds.Bottom>bounds.Top
                &&DwmGetWindowAttribute(window,14,out cloaked,sizeof(int))==0&&cloaked==0;
        }
        static IntPtr ApplicationWindow(int pid) {
            IntPtr main;
            try {using(var process=Process.GetProcessById(pid))main=process.MainWindowHandle;}
            catch(ArgumentException){return IntPtr.Zero;}
            catch(InvalidOperationException){return IntPtr.Zero;}
            if(!IsApplicationWindow(main,pid))return IntPtr.Zero;
            bool unique=EnumWindows(delegate(IntPtr other,IntPtr unused) {
                return other==main||!IsApplicationWindow(other,pid);
            },IntPtr.Zero);
            return unique?main:IntPtr.Zero;
        }
        static void CloseMatching(ProcessRecord expected,bool force,ExtremeOptions options,ISet<int> closure) {
            IntPtr handle=OpenProcess(force?0x101001u:0x101000u,false,expected.Pid);if(handle==IntPtr.Zero)throw new ChangeSkippedException("无法取得最小的关闭权限，保持运行。");
            try {
                var actual=ReadIdentity(handle,expected.Pid);actual.ServiceHost=expected.ServiceHost;
                if(!actual.Verified||actual.Creation!=expected.Creation||!actual.Image.Equals(expected.Image,StringComparison.OrdinalIgnoreCase)||ExtremePolicy.ProcessKeepReason(actual,options,closure)!=null)throw new ChangeSkippedException("执行前身份或保护条件已变化，保持运行。");
                bool explorer=ExtremePolicy.IsSystemExplorer(actual),closeRequested=false;
                IntPtr main=IntPtr.Zero;
                if(explorer) {
                    RequireIdleExplorer(handle,actual.Pid);
                    EnumWindows(delegate(IntPtr window,IntPtr unused){
                        int pid;GetWindowThreadProcessId(window,out pid);
                        if(pid!=actual.Pid||!IsWindowVisible(window))return true;
                        var kind=new StringBuilder(256);
                        if(GetClassName(window,kind,kind.Capacity)>0&&(kind.ToString()=="CabinetWClass"||kind.ToString()=="ExploreWClass"))
                            closeRequested|=PostMessage(window,0x10,IntPtr.Zero,IntPtr.Zero);
                        return true;
                    },IntPtr.Zero);
                } else {
                    main=ApplicationWindow(actual.Pid);
                    if(!IsApplicationWindow(main,actual.Pid)||WaitForSingleObject(handle,0)!=258)
                        throw new ChangeSkippedException("没有可确认的单一可见主窗口，未发送关闭请求。");
                    if(!PostMessage(main,0x10,IntPtr.Zero,IntPtr.Zero))
                        throw new ChangeSkippedException("Windows 未接受主窗口关闭请求。");
                    closeRequested=true;
                }
                uint wait=WaitForSingleObject(handle,closeRequested?5000u:0u);
                if(wait==0)return;
                if(wait!=258)throw new Win32Exception(Marshal.GetLastWin32Error(),"无法确认退出结果，停止后续操作。");
                if(!force||(!explorer&&ApplicationWindow(actual.Pid)!=main))
                    throw new ApplicationStillRunningException("已请求主窗口退出，进程仍在运行。未强制结束，窗口可能已经关闭。");
                var finalIdentity=ReadIdentity(handle,expected.Pid);finalIdentity.ServiceHost=ServiceProcessIds().Contains(expected.Pid);
                if(!finalIdentity.Verified||finalIdentity.Creation!=expected.Creation||!finalIdentity.Image.Equals(expected.Image,StringComparison.OrdinalIgnoreCase)||ExtremePolicy.ProcessKeepReason(finalIdentity,options,closure)!=null) {
                    if(!explorer)throw new ApplicationStillRunningException("已请求退出。目标进入保护状态，未强制结束。");
                    throw new ChangeSkippedException("等待退出期间目标进入保护状态，取消强制结束。");
                }
                if(explorer)RequireIdleExplorer(handle,actual.Pid);
                else if(!IsApplicationWindow(main,actual.Pid))throw new ApplicationStillRunningException("主窗口状态变化，已请求退出，未强制结束。");
                Check(TerminateProcess(handle,0));if(WaitForSingleObject(handle,5000)!=0)throw new InvalidOperationException("目标进程未确认退出。");
            }finally {CloseHandle(handle);}
        }
        public static void CloseApplication(Change change,ExtremeOptions options) {
            int pid=int.Parse(change.Key);
            if(!Alive(pid,change.ProcessCreation))throw new ChangeSkippedException("原目标已退出、身份变化或无法核实，保持现状。");
            var all=ReadProcesses(ServiceProcessIds());var target=all.SingleOrDefault(p=>p.Pid==pid);
            if(target==null||target.Creation!=change.ProcessCreation||!target.Image.Equals(change.ExpectedImage,StringComparison.OrdinalIgnoreCase))throw new ChangeSkippedException("原目标已经退出或身份变化。");
            if(ExtremePolicy.IsSystemExplorer(target))throw new ChangeSkippedException("桌面不能通过普通应用入口关闭。");
            CloseMatching(target,options.ForceApplications,options,ExtremePolicy.WhiteProcessClosure(all,options));
        }
        public static void CloseExplorer(ExtremeOptions options) {
            var all=ReadProcesses(ServiceProcessIds());var closure=ExtremePolicy.WhiteProcessClosure(all,options);
            var targets=all.Where(p=>ExtremePolicy.IsSystemExplorer(p)&&p.Session==options.Session&&p.Sid==options.UserSid).ToArray();
            int desktopPid;GetWindowThreadProcessId(GetShellWindow(),out desktopPid);
            if(!targets.Any(p=>p.Pid==desktopPid)||targets.Any(p=>ExtremePolicy.ProcessKeepReason(p,options,closure)!=null))
                throw new ChangeSkippedException("无法核实当前桌面或存在受保护的资源管理器实例，保留桌面。");
            // Inspect the entire shell set before closing any instance. A separate
            // Explorer process may own the user's copy dialog.
            foreach(var record in targets){IntPtr handle=OpenProcess(0x1000,false,record.Pid);if(handle==IntPtr.Zero)throw new ChangeSkippedException("无法检查全部资源管理器实例，保留桌面。");try{RequireIdleExplorer(handle,record.Pid);}finally{CloseHandle(handle);}}
            // Keep the desktop until every folder instance has completed its
            // checks. A later skipped folder must not leave a closed desktop
            // attached to a Skipped (rather than Applied) recovery record.
            foreach(var record in targets.OrderBy(p=>p.Pid==desktopPid?1:0))CloseMatching(record,true,options,closure);
        }
        public static void RestoreExplorer(int session,string sid,Action launchDesktop) {
            if(Process.GetCurrentProcess().SessionId!=session||CurrentSid!=sid)throw new InvalidOperationException("桌面恢复需要原用户的交互登录会话。");
            if(ExplorerRunning(session,sid))return;
            if(launchDesktop==null)throw new InvalidOperationException("缺少经过核验的普通权限桌面恢复入口。");
            launchDesktop();WaitForDesktop(session,sid);
        }
        public static void StartDesktopWorker() {
            int session=Process.GetCurrentProcess().SessionId;
            if(session<=0)throw new InvalidOperationException("桌面启动需要交互会话。");
            IntPtr token;Check(OpenProcessToken(Process.GetCurrentProcess().Handle,0x0008,out token));
            try {int elevation,length;Check(GetTokenElevationType(token,18,out elevation,4,out length));if(elevation==2)throw new UnauthorizedAccessException("拒绝以提升令牌启动桌面。");}finally {CloseHandle(token);}
            string sid=CurrentSid;if(ExplorerRunning(session,sid))return;
            string exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            using(Process.Start(new ProcessStartInfo(exe){UseShellExecute=false})){}
            WaitForDesktop(session,sid);
        }
        static void WaitForDesktop(int session,string sid) {var wait=Stopwatch.StartNew();while(wait.ElapsedMilliseconds<15000){if(ExplorerRunning(session,sid))return;System.Threading.Thread.Sleep(100);}throw new InvalidOperationException("资源管理器已请求启动，但桌面窗口尚未通过用户与会话核验。");}
    }
    public sealed class WindowsExtremeBackend : IExtremeBackend {
        readonly HashSet<string> restoreAcknowledged=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly ModeSession session;readonly ExtremeOptions options;readonly Func<bool> ready;readonly Action desktopStart;
        public WindowsExtremeBackend(ModeSession session,ExtremeOptions options,Func<bool> ready,Action desktopStart=null) {this.session=session;this.options=options;this.ready=ready;this.desktopStart=desktopStart;}
        public bool RecoveryReady(ModeSession ignored) {return ready()&&ExtremeWindows.Alive(ignored.GuardPid,ignored.GuardCreation);}
        public bool OwnerAlive(ModeSession ignored) {return ExtremeWindows.Alive(ignored.OwnerPid,ignored.OwnerCreation);}
        public bool MatchesOriginal(Change change) {
            if(change.Kind==ChangeKind.PowerScheme)return ExtremeWindows.ActivePowerScheme().Equals(change.Original,StringComparison.OrdinalIgnoreCase);
            if(change.Kind==ChangeKind.ShellRestartPolicy)return ExtremeWindows.ShellRestartPolicy()==change.Original;
            if(change.Kind==ChangeKind.CloseExplorer)return options.CloseExplorer&&ExtremeWindows.ExplorerRunning(options.Session,options.UserSid);
            if(change.Kind==ChangeKind.CloseApplication)return true; // Identity is revalidated on the same terminate handle in Apply.
            if(ExtremePolicy.IsCoreService(change.Key)||options.WhiteServices.Contains(change.Key))return false;
            if(!ServiceAllowed(change))return false;
            using(var service=new ServiceController(change.Key))return ((int)service.ServiceType&64)==0&&service.Status==ServiceControllerStatus.Running&&service.CanStop;
        }
        public void Apply(Change change) {
            if(!ExtremeWindows.IsAdmin)throw new InvalidOperationException("极限模式需要管理员权限。");
            foreach(string name in new[]{"TiWorker","TrustedInstaller","msiexec","SetupHost","WindowsUpdateBox"}) {
                var installing=Process.GetProcessesByName(name);bool present=installing.Length>0;foreach(var process in installing)process.Dispose();
                if(present)throw new InvalidOperationException("执行期间出现安装或系统维护进程，停止优化并恢复系统。");
            }
            switch(change.Kind) {
                case ChangeKind.PowerScheme:ExtremeWindows.SetPowerScheme(change.Desired);break;
                case ChangeKind.ShellRestartPolicy:ExtremeWindows.SetShellRestartPolicy(change.Desired);break;
                case ChangeKind.CloseApplication:ExtremeWindows.CloseApplication(change,options);break;
                case ChangeKind.CloseExplorer:ExtremeWindows.CloseExplorer(options);if(ExtremeWindows.ExplorerRunning(options.Session,options.UserSid))throw new InvalidOperationException("资源管理器未确认退出，已请求恢复。");break;
                case ChangeKind.StopService:
                    if(ExtremePolicy.IsCoreService(change.Key)||options.WhiteServices.Contains(change.Key))throw new InvalidOperationException("核心或白名单服务禁止停止。");
                    if(!ServiceAllowed(change))throw new ChangeSkippedException("服务程序路径、系统管理或保护条件已变化，保持运行。");
                    using(var service=new ServiceController(change.Key)) {if(((int)service.ServiceType&64)!=0)throw new ChangeSkippedException("用户会话服务禁止停止。");var dependents=service.DependentServices;try{if(dependents.Any(s=>s.Status!=ServiceControllerStatus.Stopped))throw new ChangeSkippedException("仍有运行中的依赖方，保持服务运行。");}finally{foreach(var dependent in dependents)dependent.Dispose();}
                        try{service.Stop();}catch(Exception error){if(RecoveryAccess.ServiceStopRefused(error))throw new ChangeSkippedException("Windows 未接受停止请求，保持服务当前状态，不尝试强制结束。");throw;}
                        service.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(20));}break;
            }
        }
        public void Restore(Change change) {
            switch(change.Kind) {
                case ChangeKind.PowerScheme:ExtremeWindows.SetPowerScheme(change.Original);break;
                case ChangeKind.ShellRestartPolicy:ExtremeWindows.SetShellRestartPolicy(change.Original);break;
                case ChangeKind.StopService:
                    if(!ServiceIdentityMatches(change))throw new InvalidOperationException("服务程序路径已变化，未启动替代程序；保留恢复记录等待原配置恢复。");
                    try {using(var service=new ServiceController(change.Key)) {
                        service.Refresh();if(service.Status==ServiceControllerStatus.StopPending)service.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(20));service.Refresh();
                        if(service.Status!=ServiceControllerStatus.Running){service.Start();restoreAcknowledged.Add(change.Key);var wait=Stopwatch.StartNew();while(true){service.Refresh();if(service.Status==ServiceControllerStatus.Running)break;if(IsNormalManagedIdle(change.Key))throw new ChangeExpiredException("已请求恢复；Windows 按需服务以成功状态自行停止，已交回系统管理，未修改启动配置。");if(wait.ElapsedMilliseconds>=30000)throw new System.ServiceProcess.TimeoutException("服务未在限定时间内恢复运行。");System.Threading.Thread.Sleep(250);}}
                        else restoreAcknowledged.Add(change.Key);
                    }}
                    catch(InvalidOperationException error) {var native=error.InnerException as Win32Exception;if(native!=null&&native.NativeErrorCode==1060&&ExpiredUserService(change.Key))throw new ChangeExpiredException("原用户会话已随系统重启结束，Windows 已删除该临时服务实例；未修改服务模板。");throw;}
                    break;
                case ChangeKind.CloseExplorer:ExtremeWindows.RestoreExplorer(session.SessionId,session.UserSid,desktopStart);break;
            }
        }
        bool ExpiredUserService(string name) {
            string template;if(!ExtremePolicy.PerUserTemplate(name,out template))return false;
            using(var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))using(var key=root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+template,false)) {
                if(key==null||key.GetValueKind("Type")!=RegistryValueKind.DWord)return false;int type=(int)key.GetValue("Type");
                using(var query=new ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))foreach(ManagementObject os in query.Get())using(os){long boot=ManagementDateTimeConverter.ToDateTime(Convert.ToString(os["LastBootUpTime"])).ToUniversalTime().ToFileTimeUtc();return ExtremePolicy.ExpiredPerUserInstance(name,type,session.CreatedUtc,boot,true);}
            }return false;
        }
        bool ServiceIdentityMatches(Change change) {return string.IsNullOrEmpty(change.ExpectedImage)||ExtremePolicy.SameServiceImage(change.ExpectedImage,ExtremeWindows.ServiceImage(change.Key),false);}
        bool ServiceAllowed(Change change) {string name=change.Key;var service=ExtremeWindows.Services().SingleOrDefault(s=>s.Name.Equals(name,StringComparison.OrdinalIgnoreCase));return service!=null&&ExtremePolicy.SameServiceImage(change.ExpectedImage,service.Image,false)&&!service.PerUser&&!ExtremePolicy.HasProtectedRole(service.Name,service.Image)&&(ExtremePolicy.OptionalSystemService(name)||options.ApprovedServices.Contains(name))&&(!service.SystemManaged||ExtremePolicy.OptionalSystemService(name));}
        bool IsNormalManagedIdle(string name) {
            if(!restoreAcknowledged.Contains(name)||!new[]{"WdiSystemHost","WdiServiceHost","DoSvc"}.Contains(name,StringComparer.OrdinalIgnoreCase))return false;
            var source=ExtremeWindows.Services().SingleOrDefault(s=>s.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
            bool image=source!=null&&!string.IsNullOrEmpty(source.Image)&&source.Image.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
            using(var query=new ManagementObjectSearcher("SELECT State,ExitCode,ServiceSpecificExitCode,StartMode FROM Win32_Service WHERE Name='"+name+"'"))foreach(ManagementObject service in query.Get())using(service)return ExtremePolicy.NormalManagedIdle(name,image,true,Convert.ToString(service["State"])=="Stopped",Convert.ToUInt32(service["ExitCode"]),Convert.ToUInt32(service["ServiceSpecificExitCode"]),Convert.ToString(service["StartMode"]));
            return false;
        }
        public bool IsRestored(Change change) {
            switch(change.Kind) {
                case ChangeKind.PowerScheme:return ExtremeWindows.ActivePowerScheme().Equals(change.Original,StringComparison.OrdinalIgnoreCase);
                case ChangeKind.ShellRestartPolicy:return ExtremeWindows.ShellRestartPolicy()==change.Original;
                case ChangeKind.StopService:if(!ServiceIdentityMatches(change))return false;using(var service=new ServiceController(change.Key)){if(service.Status==ServiceControllerStatus.Running)return true;if(IsNormalManagedIdle(change.Key))throw new ChangeExpiredException("恢复请求已接受；Windows 已将按需服务正常转为空闲停止，未声称其持续运行。");return false;}
                case ChangeKind.CloseExplorer:return ExtremeWindows.ExplorerRunning(session.SessionId,session.UserSid);
                default:return true;
            }
        }
    }
}
