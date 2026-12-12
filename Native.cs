using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MemoryCare
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)] internal struct MemoryStatus {
            public uint Length, Load;
            public ulong Total, Available, PageTotal, PageAvailable, VirtualTotal, VirtualAvailable, Extended;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct Performance {
            public uint Size;
            public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
            public uint Handles, Processes, Threads;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct Combine {
            public IntPtr Handle;
            public UIntPtr Pages;
            public uint Flags;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct Luid { public uint Low; public int High; }
        [StructLayout(LayoutKind.Sequential)] internal struct Privileges { public uint Count; public Luid Id; public uint Attributes; }
        [StructLayout(LayoutKind.Sequential)] internal struct IoCounters { public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }
        [StructLayout(LayoutKind.Sequential)] internal struct ProcessMemory {
            public uint Size, Faults;
            public UIntPtr PeakWorkingSet, WorkingSet, PeakPaged, Paged, PeakNonpaged, Nonpaged, Pagefile, PeakPagefile, Private;
        }
        internal delegate void WinEventCallback(IntPtr hook,uint evt,IntPtr window,int obj,int child,uint thread,uint time);
        [StructLayout(LayoutKind.Sequential)] internal struct LastInput {public uint Size,Tick;}
        [StructLayout(LayoutKind.Sequential)] internal struct Rect {public int Left,Top,Right,Bottom;}
        [StructLayout(LayoutKind.Sequential)] internal struct MonitorInfo {public uint Size;public Rect Monitor,Work;public uint Flags;}
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GlobalMemoryStatusEx(ref MemoryStatus value);
        [DllImport("psapi.dll", SetLastError=true)] internal static extern bool GetPerformanceInfo(ref Performance value, uint size);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool IsProcessCritical(IntPtr handle, out bool critical);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern bool QueryFullProcessImageName(IntPtr handle, uint flags, StringBuilder path, ref uint length);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GetProcessTimes(IntPtr handle, out long creation, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern uint GetProcessId(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GetExitCodeProcess(IntPtr handle,out uint code);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GetProcessIoCounters(IntPtr handle,out IoCounters counters);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
        [DllImport("psapi.dll", SetLastError=true)] internal static extern bool GetProcessMemoryInfo(IntPtr handle,ref ProcessMemory memory,uint size);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GetProcessWorkingSetSizeEx(IntPtr handle, out UIntPtr min, out UIntPtr max, out uint flags);
        [DllImport("psapi.dll", SetLastError=true)] internal static extern bool EmptyWorkingSet(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool SetSystemFileCacheSize(UIntPtr min, UIntPtr max, uint flags);
        [DllImport("advapi32.dll", SetLastError=true)] internal static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern bool LookupPrivilegeValue(string system, string name, out Luid id);
        [DllImport("advapi32.dll", SetLastError=true)] internal static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref Privileges state, uint size, out Privileges previous, out uint returned);
        [DllImport("advapi32.dll", SetLastError=true)] internal static extern bool GetTokenInformation(IntPtr token, int kind, out uint session, uint size, out uint returned);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll", SetLastError=true)] internal static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr module,WinEventCallback callback,uint process,uint thread,uint flags);
        [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", SetLastError=true)] internal static extern bool GetLastInputInfo(ref LastInput input);
        [DllImport("user32.dll", SetLastError=true)] internal static extern bool GetWindowRect(IntPtr window,out Rect rect);
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
        [DllImport("user32.dll", SetLastError=true)] internal static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
        [DllImport("ntdll.dll")] internal static extern int NtQueryInformationProcess(IntPtr handle, int kind, out byte protection, uint size, out uint returned);
        [DllImport("ntdll.dll")] internal static extern int NtQuerySystemInformation(int kind, IntPtr buffer, int length, out int returned);
        [DllImport("ntdll.dll")] internal static extern int NtSetSystemInformation(int kind, IntPtr buffer, int length);
        [DllImport("ntdll.dll")] internal static extern uint RtlNtStatusToDosError(int status);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern SafeFileHandle CreateFile(string path, uint access, uint sharing, IntPtr security, uint mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool FlushFileBuffers(SafeFileHandle handle);

        internal static readonly int OwnPid = Process.GetCurrentProcess().Id;
        internal static int LastForegroundPid;
        internal static string LastForegroundPath = "";
        static readonly object safetyLock=new object();
        static readonly Dictionary<string,long> foregroundHistory=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string,long> trimmedAt=new Dictionary<string,long>();
        internal static bool RequireForegroundTracking;
        internal static bool ForegroundTrackingActive;
        internal static bool ForegroundIdentityUncertain;
        static double AgeSeconds(long timestamp) {return (Stopwatch.GetTimestamp()-timestamp)/(double)Stopwatch.Frequency;}
        internal sealed class ForegroundTracker : IDisposable {
            IntPtr hook; WinEventCallback callback;
            internal ForegroundTracker() {
                RequireForegroundTracking=true;
                callback=delegate(IntPtr h,uint e,IntPtr w,int o,int c,uint t,uint ms) {try {ObserveForeground();}catch {ForegroundTrackingActive=false;}};
                hook=SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,2);
                ForegroundTrackingActive=hook!=IntPtr.Zero;
                ObserveForeground();
            }
            public void Dispose() {if(hook!=IntPtr.Zero){UnhookWinEvent(hook);hook=IntPtr.Zero;}ForegroundTrackingActive=false;GC.KeepAlive(callback);}
        }
        internal static readonly string WindowsRoot = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.Windows)).TrimEnd('\\') + "\\";
        internal static bool Admin { get { using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } }
        internal static void ObserveForeground() {
            int pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            if (pid <= 0 || pid == OwnPid) return;
            LastForegroundPid = pid;
            IntPtr h = OpenProcess(0x1000, false, pid);
            LastForegroundPath = "";
            ForegroundIdentityUncertain=true;
            if (h == IntPtr.Zero) return;
            try { var b = new StringBuilder(32768); uint n = (uint)b.Capacity; if(QueryFullProcessImageName(h,0,b,ref n)) {
                LastForegroundPath=b.ToString();
                ForegroundIdentityUncertain=false;
                lock(safetyLock) {
                    var expired=new List<string>();foreach(var pair in foregroundHistory)if(AgeSeconds(pair.Value)>600)expired.Add(pair.Key);
                    foreach(var key in expired)foregroundHistory.Remove(key);
                    foregroundHistory[LastForegroundPath]=Stopwatch.GetTimestamp();
                }
            } }
            finally { CloseHandle(h); }
        }
        internal static string Format(ulong bytes) { return bytes >= 1073741824 ? (bytes / 1073741824.0).ToString("0.00") + " GB" : (bytes / 1048576.0).ToString("0.0") + " MB"; }
        internal static bool UserIdle() {var input=new LastInput {Size=(uint)Marshal.SizeOf(typeof(LastInput))};return GetLastInputInfo(ref input) && unchecked((uint)Environment.TickCount-input.Tick)>=60000;}
        internal static bool FullscreenOrUnknown() {
            IntPtr window=GetForegroundWindow();if(window==IntPtr.Zero)return true;
            Rect rect;if(!GetWindowRect(window,out rect))return true;var info=new MonitorInfo {Size=(uint)Marshal.SizeOf(typeof(MonitorInfo))};
            if(!GetMonitorInfo(MonitorFromWindow(window,2),ref info))return true;
            return rect.Left<=info.Monitor.Left && rect.Top<=info.Monitor.Top && rect.Right>=info.Monitor.Right && rect.Bottom>=info.Monitor.Bottom;
        }
        internal static bool ReadSystemCache(out ulong current,out ulong peak) {
            current=peak=0;IntPtr buffer=Marshal.AllocHGlobal(64);
            try {int n;if(NtQuerySystemInformation(21,buffer,64,out n)<0)return false;current=(ulong)Marshal.ReadInt64(buffer,0);peak=(ulong)Marshal.ReadInt64(buffer,8);return true;}finally {Marshal.FreeHGlobal(buffer);}
        }
        internal static bool SystemBusy(CancellationToken token) {
            long i1,k1,u1,i2,k2,u2;Check(GetSystemTimes(out i1,out k1,out u1));if(token.WaitHandle.WaitOne(400))token.ThrowIfCancellationRequested();Check(GetSystemTimes(out i2,out k2,out u2));long elapsed=k2+u2-k1-u1;return elapsed<=0 || 1.0-(i2-i1)/(double)elapsed>=0.65;
        }
        internal static void Check(bool result) { if (!result) throw new Win32Exception(Marshal.GetLastWin32Error()); }
        internal static void CheckStatus(int status) { if (status < 0) throw new InvalidOperationException("Windows 拒绝或不支持此操作：NTSTATUS 0x" + status.ToString("X8") + " / " + new Win32Exception((int)RtlNtStatusToDosError(status)).Message); }

        // Enable only the specific privilege needed, then restore its previous state.
        internal sealed class PrivilegeScope : IDisposable {
            IntPtr token; Privileges previous; bool changed;
            internal PrivilegeScope(string name) {
                try {
                    Check(OpenProcessToken(Process.GetCurrentProcess().Handle, 0x28, out token));
                    Luid id; Check(LookupPrivilegeValue(null, name, out id));
                    var state = new Privileges { Count=1, Id=id, Attributes=2 }; uint n;
                    bool adjusted=AdjustTokenPrivileges(token,false,ref state,(uint)Marshal.SizeOf(typeof(Privileges)),out previous,out n);
                    int error=Marshal.GetLastWin32Error();
                    if(!adjusted||error!=0)throw new Win32Exception(error);
                    changed=previous.Count!=0;
                } catch { Dispose(); throw; }
            }
            public void Dispose() {
                if (token == IntPtr.Zero) return;
                try {
                    if(changed) {
                        Privileges ignored;uint returned;
                        bool adjusted=AdjustTokenPrivileges(token,false,ref previous,(uint)Marshal.SizeOf(typeof(Privileges)),out ignored,out returned);
                        int error=Marshal.GetLastWin32Error();
                        if(!adjusted||error!=0)throw new Win32Exception(error);
                    }
                }finally {CloseHandle(token);token=IntPtr.Zero;}
            }
        }
        internal static bool BlockedName(string name, string extra) {
            string lower = name.ToLowerInvariant();
            string fixedNames = ";system;registry;secure system;memory compression;idle;smss;csrss;wininit;winlogon;services;lsass;svchost;dwm;explorer;fontdrvhost;sihost;taskhostw;runtimebroker;shellexperiencehost;startmenuexperiencehost;searchhost;msmpeng;securityhealthservice;codex;chatgpt;powershell;pwsh;conhost;windowsterminal;openconsole;";
            if (fixedNames.Contains(";"+lower+";")) return true;
            return UserProtectedName(lower,extra);
        }
        internal static bool UserProtectedName(string lower,string extra) {
            foreach (string entry in (extra??"").Split(new char[]{';','；',',','，','\n','\r'},StringSplitOptions.RemoveEmptyEntries))
                if (Path.GetFileNameWithoutExtension(entry.Trim()).Equals(lower,StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        internal static string Validate(IntPtr h, int pid, long expectedCreation, string extra, out long creation) {
            creation=0;
            if (pid <= 4 || pid == OwnPid) return "系统或工具自身";
            if(RequireForegroundTracking && !ForegroundTrackingActive)return "前台窗口监听不可用，按保护处理";
            if(RequireForegroundTracking && ForegroundIdentityUncertain)return "无法核实最近前台程序路径，按保护处理";
            if(GetProcessId(h)!=(uint)pid)return "句柄与进程编号不匹配";
            uint exitCode;if(!GetExitCodeProcess(h,out exitCode)||exitCode!=259)return "进程已退出或无法核实存活状态";
            int foreground; GetWindowThreadProcessId(GetForegroundWindow(),out foreground);
            if (pid == foreground || pid == LastForegroundPid) return "当前或最近使用的前台应用";
            bool critical;
            if (!IsProcessCritical(h,out critical) || critical) return "关键进程或无法核实关键状态";
            byte protection; uint returned;
            if (NtQueryInformationProcess(h,61,out protection,1,out returned)<0 || protection!=0) return "受保护进程或无法核实保护状态";
            long exit,kernel,user;
            if (!GetProcessTimes(h,out creation,out exit,out kernel,out user)) return "无法核实进程身份";
            if(expectedCreation!=0 && expectedCreation!=creation) return "进程已退出，编号被重新使用";
            var path = new StringBuilder(32768); uint length=(uint)path.Capacity;
            if(!QueryFullProcessImageName(h,0,path,ref length)) return "无法读取程序路径";
            string full = Path.GetFullPath(path.ToString());
            if(full.StartsWith(WindowsRoot,StringComparison.OrdinalIgnoreCase)) return "Windows 系统目录中的程序";
            if(full.Equals(LastForegroundPath,StringComparison.OrdinalIgnoreCase)) return "最近前台应用及同路径子进程";
            lock(safetyLock) {long seen;if(foregroundHistory.TryGetValue(full,out seen) && AgeSeconds(seen)<600)return "最近十分钟使用过的前台应用";}
            if(BlockedName(Path.GetFileNameWithoutExtension(full),extra)) return "保护名单中的程序";
            IntPtr token;
            if(!OpenProcessToken(h,8,out token)) return "无法核实进程所有者";
            try {
                uint session,n;
                if(!GetTokenInformation(token,12,out session,4,out n) || session!=(uint)Process.GetCurrentProcess().SessionId || session==0) return "其他会话或后台服务";
                using(var target = new WindowsIdentity(token)) using(var current = WindowsIdentity.GetCurrent())
                    if(target.User==null || !target.User.Equals(current.User)) return "其他用户或系统账户";
            } finally { CloseHandle(token); }
            return null;
        }
        internal static string ImagePath(IntPtr h) {
            var path=new StringBuilder(32768);uint n=(uint)path.Capacity;Check(QueryFullProcessImageName(h,0,path,ref n));return Path.GetFullPath(path.ToString());
        }
        internal static ProcessMemory ReadProcessMemory(IntPtr h) {var m=new ProcessMemory {Size=(uint)Marshal.SizeOf(typeof(ProcessMemory))};Check(GetProcessMemoryInfo(h,ref m,m.Size));return m;}
        internal static string CooldownReason(int pid,long creation) {
            lock(safetyLock) {long last;if(trimmedAt.TryGetValue(pid+":"+creation,out last)&&AgeSeconds(last)<300)return "同一进程五分钟冷却期内";}
            return null;
        }
        internal static string Trim(int pid, long creation, string extra,CancellationToken cancellation=default(CancellationToken),string expectedPath=null) {
            cancellation.ThrowIfCancellationRequested();
            IntPtr h=OpenProcess(0x1100,false,pid); // query-limited + set-quota, never terminate access
            if(h==IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
                long actual; string reason=Validate(h,pid,creation,extra,out actual);
                if(reason!=null) return "跳过 PID " + pid + "：" + reason;
                if(expectedPath!=null && !ImagePath(h).Equals(expectedPath,StringComparison.OrdinalIgnoreCase))return "跳过 PID "+pid+"：程序路径已变化";
                if(expectedPath!=null && ReadProcessMemory(h).WorkingSet.ToUInt64()<64*SafePolicy.MiB)return "跳过 PID "+pid+"：当前工作集不足 64 MB";
                reason=CooldownReason(pid,actual);if(reason!=null)return "跳过 PID "+pid+"："+reason;
                long a,b,k1,u1,k2,u2,si1,sk1,su1,si2,sk2,su2;
                IoCounters io1,io2;Check(GetProcessTimes(h,out a,out b,out k1,out u1));Check(GetProcessIoCounters(h,out io1));Check(GetSystemTimes(out si1,out sk1,out su1));
                for(int sample=0;sample<3;sample++) {
                    if(cancellation.WaitHandle.WaitOne(500))cancellation.ThrowIfCancellationRequested();
                    Check(GetProcessTimes(h,out a,out b,out k2,out u2));Check(GetProcessIoCounters(h,out io2));Check(GetSystemTimes(out si2,out sk2,out su2));
                    if(io2.ReadOperations!=io1.ReadOperations || io2.WriteOperations!=io1.WriteOperations || io2.OtherOperations!=io1.OtherOperations)return "跳过 PID "+pid+"：正在读写或进行其他 I/O，请稍后重试";
                    if(k2+u2-k1-u1 >= 100000)return "跳过 PID "+pid+"：正在使用 CPU，请稍后重试";
                    long elapsed=sk2+su2-sk1-su1;
                    if(elapsed<=0 || 1.0-(si2-si1)/(double)elapsed >= 0.65)return "跳过 PID "+pid+"：系统 CPU 负载较高或无法核实负载";
                    k1=k2;u1=u2;io1=io2;si1=si2;sk1=sk2;su1=su2;
                }
                cancellation.ThrowIfCancellationRequested();
                reason=Validate(h,pid,creation,extra,out actual);
                if(reason!=null) return "跳过 PID " + pid + "：" + reason;
                if(expectedPath!=null && !ImagePath(h).Equals(expectedPath,StringComparison.OrdinalIgnoreCase))return "跳过 PID "+pid+"：程序路径已变化";
                var before=ReadProcessMemory(h);
                if(expectedPath!=null && before.WorkingSet.ToUInt64()<64*SafePolicy.MiB)return "跳过 PID "+pid+"：当前工作集不足 64 MB";
                Check(EmptyWorkingSet(h));
                lock(safetyLock) {
                    var expired=new List<string>();foreach(var pair in trimmedAt)if(AgeSeconds(pair.Value)>=300)expired.Add(pair.Key);foreach(var key in expired)trimmedAt.Remove(key);
                    trimmedAt[pid+":"+actual]=Stopwatch.GetTimestamp();
                }
                string change="";
                try {var after=ReadProcessMemory(h);long delta=(long)before.WorkingSet.ToUInt64()-(long)after.WorkingSet.ToUInt64();change=" 工作集即时变化 "+(delta>=0?"-":"+")+Format((ulong)Math.Abs(delta))+"；当前私有已提交 "+Format(after.Private.ToUInt64())+"。";}catch(Win32Exception){}
                return "PID " + pid + "：工作集整理请求已完成。"+change+" 程序继续运行，页面可按需重新载入。";
            } finally { CloseHandle(h); }
        }
        internal static string ExecuteAdvanced(int operation, string volume, bool unlocked) {
            if(!unlocked) throw new InvalidOperationException("高级操作尚未解锁。");
            if(!Admin) throw new InvalidOperationException("需要在界面中选择以管理员身份重新打开。");
            if(operation<0 || operation>6) throw new ArgumentOutOfRangeException("operation");
            if(operation==4) {
                if(volume==null || volume.Length!=3 || volume[1]!=':' || volume[2]!='\\') throw new InvalidOperationException("请选择本地固定磁盘。");
                var drive=new DriveInfo(volume);
                if(drive.DriveType!=DriveType.Fixed || !drive.IsReady) throw new InvalidOperationException("磁盘不可用或不是本地固定磁盘。");
                using(var handle=CreateFile(@"\\.\"+volume.Substring(0,2),0x40000000,3,IntPtr.Zero,3,0,IntPtr.Zero)) {
                    if(handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                    Check(FlushFileBuffers(handle));
                }
                return volume + " 的修改后文件缓存已请求写回磁盘；这不保证立即释放等量内存。";
            }
            if(operation==3) {
                using(var privilege=new PrivilegeScope("SeIncreaseQuotaPrivilege")) Check(SetSystemFileCacheSize(UIntPtr.Size==8?new UIntPtr(ulong.MaxValue):new UIntPtr(uint.MaxValue),UIntPtr.Size==8?new UIntPtr(ulong.MaxValue):new UIntPtr(uint.MaxValue),0));
                return "系统文件缓存工作集整理请求已完成。";
            }
            if(operation==5) { CheckStatus(NtSetSystemInformation(155,IntPtr.Zero,0)); return "注册表缓存协调请求已完成；注册表键值未被删除。"; }
            using(var privilege=new PrivilegeScope("SeProfileSingleProcessPrivilege")) {
                int size=operation==6?Marshal.SizeOf(typeof(Combine)):4;
                IntPtr p=Marshal.AllocHGlobal(size);
                try {
                    for(int i=0;i<size;i++) Marshal.WriteByte(p,i,0);
                    if(operation==6) {
                        CheckStatus(NtSetSystemInformation(130,p,size));
                        var info=(Combine)Marshal.PtrToStructure(p,typeof(Combine));
                        return "Windows 报告合并 " + info.Pages.ToUInt64() + " 页（"+Format(info.Pages.ToUInt64()*(ulong)Environment.SystemPageSize)+"）；0 页也可能是正常结果。";
                    }
                    // Deliberately omit the global MemoryEmptyWorkingSets command.
                    Marshal.WriteInt32(p,operation==0?3:operation==1?5:4);
                    CheckStatus(NtSetSystemInformation(80,p,4));
                    return "Windows 已完成请求；缓存会随使用重新建立。";
                } finally { Marshal.FreeHGlobal(p); }
            }
        }
    }
}
