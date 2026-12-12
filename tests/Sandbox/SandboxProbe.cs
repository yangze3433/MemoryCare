using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MemoryCare {
    internal static class SandboxProbe {
        static readonly List<object> Results=new List<object>();
        static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
        static int failures;
        static bool systemOperationsExecuted;
        static int Main(string[] args) {
            try {
                if(args.Length==0)return 2;
                if(args[0]=="--fixture")return Fixture(args.Length>1?args[1]:"idle");
                if(args[0]=="--operation") {
                    if(!IsWindowsSandbox()) {Console.Error.WriteLine("REFUSED: genuine Windows Sandbox guest required.");return 3;}
                    try {Console.WriteLine(Native.ExecuteAdvanced(int.Parse(args[1]),"C:\\",true));return 0;}
                    catch(Exception e) {Console.WriteLine(e.GetType().Name+": "+e.Message);return 1;}
                }
                if(args[0]=="--full-tests" && !IsWindowsSandbox()) {Console.Error.WriteLine("REFUSED: full tests may only run as WDAGUtilityAccount inside Microsoft virtual hardware.");return 3;}
                if(args[0]!="--safe-tests" && args[0]!="--full-tests")return 2;
                bool full=args[0]=="--full-tests";
                string output=args.Length>1?Path.GetFullPath(args[1]):Path.Combine(Environment.CurrentDirectory,"results.json");
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                SmartTests(Path.GetDirectoryName(output));PolicyTests(Path.GetDirectoryName(output));SafeTests();
                if(full && failures==0) FullTests(Path.GetDirectoryName(output));
                var report=new { TimestampUtc=DateTime.UtcNow.ToString("o"),Mode=full?"Windows Sandbox system-wide tests":"Restricted-process tests; NOT a Windows VM",ExecutableSha256=HashFile(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","artifacts","bin","MemoryCare.exe")),SystemWideOperationsExecuted=systemOperationsExecuted,Failures=failures,Results=Results };
                File.WriteAllText(output,Json.Serialize(report),Encoding.UTF8);
                Console.WriteLine("Report: "+output+"; failures="+failures);
                return failures==0?0:1;
            } catch(Exception e) {Console.Error.WriteLine(e);return 2;}
        }
        static bool IsWindowsSandbox() {
            // Fail closed before ANY system-wide test. A restricted host process is not enough.
            if(!Environment.UserName.Equals("WDAGUtilityAccount",StringComparison.OrdinalIgnoreCase))return false;
            using(var search=new ManagementObjectSearcher("SELECT Manufacturer,Model,HypervisorPresent FROM Win32_ComputerSystem"))
            foreach(ManagementObject system in search.Get()) using(system) {
                return Convert.ToString(system["Manufacturer"]).IndexOf("Microsoft",StringComparison.OrdinalIgnoreCase)>=0 && Convert.ToString(system["Model"]).Equals("Virtual Machine",StringComparison.OrdinalIgnoreCase) && Convert.ToBoolean(system["HypervisorPresent"]);
            }
            return false;
        }
        static void Check(string name,bool passed,string details="") {
            Results.Add(new {Test=name,Passed=passed,Details=details});if(!passed)failures++;
            Console.WriteLine((passed?"PASS ":"FAIL ")+name+(details.Length>0?" | "+details:""));
        }
        static Process Start(string arguments) {return Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,arguments) {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true});}
        static Process StartFixture(bool busy) {return StartFixture(busy?"busy":"idle");}
        static Process StartFixture(string mode) {
            var p=Start("--fixture "+mode);
            var ready=p.StandardOutput.ReadLineAsync();
            if(!ready.Wait(8000)||ready.Result!="READY") {p.StandardInput.Close();p.Dispose();throw new Exception("Fixture startup failed");}
            Thread.Sleep(500);return p;
        }
        static void FinishFixture(Process p,string name) {
            p.StandardInput.WriteLine("VERIFY");p.StandardInput.Flush();
            var intact=p.StandardOutput.ReadLineAsync();Check(name+" memory integrity",intact.Wait(8000)&&intact.Result=="INTACT");
            p.StandardInput.Close();Check(name+" exits normally",p.WaitForExit(8000)&&p.ExitCode==0);p.Dispose();
        }
        [DllImport("advapi32.dll",SetLastError=true)]
        static extern bool PrivilegeCheck(IntPtr token,ref PrivilegeSet required,[MarshalAs(UnmanagedType.Bool)] out bool enabled);
        [StructLayout(LayoutKind.Sequential)]
        struct PrivilegeSet {internal uint Count,Control;internal Native.Luid Id;internal uint Attributes;}
        static bool IsEnabled(IntPtr token,Native.Luid id) {
            var required=new PrivilegeSet {Count=1,Id=id};bool enabled;
            Native.Check(PrivilegeCheck(token,ref required,out enabled));return enabled;
        }
        static void CheckPrivilegeScope() {
            // This only changes the probe's own token. No working-set operation is executed.
            const string name="SeIncreaseWorkingSetPrivilege";
            using(var process=Process.GetCurrentProcess()) {
                IntPtr token;Native.Check(Native.OpenProcessToken(process.Handle,8,out token));
                try {
                    Native.Luid id;Native.Check(Native.LookupPrivilegeValue(null,name,out id));
                    bool before=IsEnabled(token,id);
                    using(var scope=new Native.PrivilegeScope(name))Check("Scoped working-set privilege is enabled inside the probe",IsEnabled(token,id));
                    Check("Scope restores the probe's previous token state",IsEnabled(token,id)==before);
                }finally{Native.CloseHandle(token);}
            }
        }
        static void SafeTests() {
            CheckPrivilegeScope();
            Check("Native ABI: combine and privilege structs",Marshal.SizeOf(typeof(Native.Combine))==24 && Marshal.SizeOf(typeof(Native.Privileges))==16);
            var m=new Native.MemoryStatus {Length=(uint)Marshal.SizeOf(typeof(Native.MemoryStatus))};Check("Read-only memory query",Native.GlobalMemoryStatusEx(ref m)&&m.Total>m.Available);
            for(int i=0;i<7;i++) {
                bool refused=false;try {Native.ExecuteAdvanced(i,"C:\\",false);}catch(InvalidOperationException){refused=true;}
                Check("Locked advanced operation "+i+" rejected before mutation",refused);
            }
            if(!Native.Admin)for(int i=0;i<7;i++) {
                bool refused=false;try {Native.ExecuteAdvanced(i,"C:\\",true);}catch(InvalidOperationException){refused=true;}
                Check("Non-admin advanced operation "+i+" rejected before mutation",refused);
            }
            using(var own=Process.GetCurrentProcess()) {long creation;Check("Own process is protected",Native.Validate(own.Handle,own.Id,0,"",out creation)!=null);}
            var idle=StartFixture(false);
            try {
                IntPtr handle=Native.OpenProcess(0x1000,false,idle.Id);
                if(handle==IntPtr.Zero)throw new Exception("Fixture handle failed");
                long creation;
                try {
                    string reason=Native.Validate(handle,idle.Id,0,"",out creation);Check("Idle same-user fixture eligible",reason==null,reason??"");
                    long ignored;
                    Check("Invalid handle fails closed",Native.Validate(IntPtr.Zero,idle.Id,0,"",out ignored)!=null);
                    Check("Handle and PID mismatch fails closed",Native.Validate(handle,idle.Id+123456,0,"",out ignored)=="句柄与进程编号不匹配");
                    Native.RequireForegroundTracking=true;Native.ForegroundTrackingActive=false;
                    Check("Foreground hook failure fails closed",Native.Validate(handle,idle.Id,creation,"",out ignored)=="前台窗口监听不可用，按保护处理");
                    Native.ForegroundTrackingActive=true;Native.ForegroundIdentityUncertain=true;
                    Check("Unknown foreground identity fails closed",Native.Validate(handle,idle.Id,creation,"",out ignored)=="无法核实最近前台程序路径，按保护处理");Native.RequireForegroundTracking=false;Native.ForegroundTrackingActive=false;Native.ForegroundIdentityUncertain=false;
                    Check("PID identity mismatch fails closed",Native.Validate(handle,idle.Id,creation+1,"",out ignored)=="进程已退出，编号被重新使用");
                    Native.LastForegroundPid=idle.Id;
                    Check("Recently foreground process protected",Native.Validate(handle,idle.Id,creation,"",out ignored)=="当前或最近使用的前台应用");
                    Native.LastForegroundPid=0;Native.LastForegroundPath=Process.GetCurrentProcess().MainModule.FileName;
                    Check("Same executable as foreground app protected",Native.Validate(handle,idle.Id,creation,"",out ignored)=="最近前台应用及同路径子进程");
                    Native.LastForegroundPath="";
                    Check("Custom protection name case-insensitive",Native.Validate(handle,idle.Id,creation,"SANDBOXPROBE.EXE",out ignored)=="保护名单中的程序");
                    Check("Chinese protection-list separator supported",Native.BlockedName("sandboxprobe","editor.exe；sandboxprobe.exe"));
                    Check("Protection applies to whole name",!Native.BlockedName("sandboxprobe-extra","sandboxprobe.exe"));
                } finally {Native.CloseHandle(handle);Native.LastForegroundPid=0;Native.LastForegroundPath="";Native.RequireForegroundTracking=false;}
                using(var cancelled=new CancellationTokenSource()) {
                    cancelled.Cancel();bool rejected=false;try{Native.Trim(idle.Id,creation,"",cancelled.Token);}catch(OperationCanceledException){rejected=true;}
                    Check("Cancelled request never reaches trim",rejected);
                }
                using(var cancelled=new CancellationTokenSource()) {
                    cancelled.CancelAfter(200);bool rejected=false;try{Native.Trim(idle.Id,creation,"",cancelled.Token);}catch(OperationCanceledException){rejected=true;}
                    Check("Cancellation during observation prevents trim",rejected && Native.CooldownReason(idle.Id,creation)==null);
                }
                string wrongPath=Native.Trim(idle.Id,creation,"",default(CancellationToken),@"C:\not-the-approved-program.exe");Check("Changed program path fails closed",wrongPath.Contains("程序路径已变化"));
                long before=Process.GetCurrentProcess().HandleCount;
                string firstResult="";var quietWait=Stopwatch.StartNew();
                do {
                    firstResult=Native.Trim(idle.Id,creation,"");
                    if(!firstResult.Contains("系统 CPU 负载较高"))break;
                    Console.WriteLine("WAIT Production CPU guard deferred the dedicated fixture; safety checks remain enabled.");Thread.Sleep(400);
                }while(quietWait.Elapsed<TimeSpan.FromSeconds(30));
                Check("Idle production trim completes",firstResult.Contains("请求已完成"),firstResult);
                for(int i=1;i<12;i++) {
                    string result=Native.Trim(idle.Id,creation,"");Check("Repeated trim "+(i+1)+" blocked by five-minute cooldown",result.Contains("五分钟冷却"),result);
                }
                Check("Cooldown keyed by creation identity",Native.CooldownReason(idle.Id,creation)!=null && Native.CooldownReason(idle.Id,creation+1)==null);
                long after=Process.GetCurrentProcess().HandleCount;
                // Includes lazy runtime initialization; a growing handle per trim should exceed this margin.
                Check("Repeated trim does not accumulate handles",after-before<=8,"before="+before+", after="+after);
            } finally {FinishFixture(idle,"idle fixture");}
            var active=StartFixture(true);
            try {
                IntPtr handle=Native.OpenProcess(0x1000,false,active.Id);long creation=0;
                try {long exit,k,u;Native.Check(Native.GetProcessTimes(handle,out creation,out exit,out k,out u));}finally {Native.CloseHandle(handle);}
                string result=Native.Trim(active.Id,creation,"");Check("CPU-busy fixture is skipped",result.Contains("正在使用 CPU"),result);
            } finally {FinishFixture(active,"busy fixture");}
            var io=StartFixture("io");
            try {
                IntPtr handle=Native.OpenProcess(0x1000,false,io.Id);long creation=0;
                try {long exit,k,u;Native.Check(Native.GetProcessTimes(handle,out creation,out exit,out k,out u));}finally {Native.CloseHandle(handle);}
                string result=Native.Trim(io.Id,creation,"");Check("I/O-busy fixture is skipped",result.Contains("I/O"),result);
            } finally {FinishFixture(io,"I/O fixture");}
        }
        static int Fixture(string mode) {
            byte[] data=new byte[24*1024*1024];for(int i=0;i<data.Length;i++)data[i]=(byte)(i%251);
            var pin=GCHandle.Alloc(data,GCHandleType.Pinned);bool stop=false;Thread cpu=null;string ioFile=Path.Combine(Path.GetTempPath(),"MemoryCare-probe-"+Guid.NewGuid().ToString("N")+".bin");
            try {
                if(mode=="busy") {cpu=new Thread(()=>{long n=1;while(!Volatile.Read(ref stop)){n=(n*17+3)%1000000007;}GC.KeepAlive(n);});cpu.IsBackground=true;cpu.Start();}
                if(mode=="io") {cpu=new Thread(()=>{using(var stream=File.Create(ioFile))while(!Volatile.Read(ref stop)){stream.Position=0;stream.Write(data,0,4096);stream.Flush();Thread.Sleep(20);}});cpu.IsBackground=true;cpu.Start();}
                Console.WriteLine("READY");Console.Out.Flush();var signal=Console.In.ReadLineAsync();if(!signal.Wait(60000))return 2;
                Volatile.Write(ref stop,true);if(cpu!=null)cpu.Join(2000);
                bool intact=true;for(int i=0;i<data.Length;i++)if(data[i]!=(byte)(i%251)){intact=false;break;}
                Console.WriteLine(intact?"INTACT":"CORRUPT");return intact?0:1;
            } finally {Volatile.Write(ref stop,true);if(cpu!=null)cpu.Join(2000);pin.Free();GC.KeepAlive(data);if(File.Exists(ioFile))File.Delete(ioFile);}
        }
        static void PolicyTests(string directory) {
            ulong g=SafePolicy.GiB,m=SafePolicy.MiB;
            var pressured=new MemorySnapshot {Total=16*g,Available=256*m,Load=98,Commit=8*g,CommitLimit=32*g};
            Check("Low available memory produces a plan gate",SafePolicy.BlockReason(pressured)==null);
            Check("Healthy memory produces no cleanup gate",SafePolicy.BlockReason(new MemorySnapshot {Total=16*g,Available=8*g,Load=50,Commit=8*g,CommitLimit=32*g})!=null);
            Check("Near-full virtual commit blocks conservative cleanup",SafePolicy.BlockReason(new MemorySnapshot {Total=16*g,Available=256*m,Load=98,Commit=31*g,CommitLimit=32*g}).Contains("虚拟"));
            Check("Invalid memory snapshot fails closed",SafePolicy.BlockReason(new MemorySnapshot {Total=16*g,Available=17*g,CommitLimit=32*g})!=null && SafePolicy.BlockReason(null)!=null);
            Check("Available-memory target is bounded",SafePolicy.Target(128*g)==4*g && SafePolicy.Target(4*g)==g);
            Check("Batch stops when memory target is reached",SafePolicy.StopReason(new MemorySnapshot {Total=16*g,Available=4*g,Commit=8*g,CommitLimit=32*g})!=null && SafePolicy.StopReason(pressured)==null);
            string executable=Process.GetCurrentProcess().MainModule.FileName;var allowed=new[]{executable};long old=DateTime.UtcNow.AddMinutes(-3).ToFileTimeUtc();
            Check("Default deny when allowlist empty",SafePolicy.CandidateReason(null,executable,(long)(128*m),old,new string[0])!=null);
            Check("Explicit whole-path allowlist accepts eligible candidate",SafePolicy.CandidateReason(null,executable,(long)(128*m),old,allowed)==null);
            Check("Basename cannot substitute for allowed path",SafePolicy.CandidateReason(null,Path.GetFileName(executable),(long)(128*m),old,allowed)!=null);
            Check("Small working sets are excluded",SafePolicy.CandidateReason(null,executable,(long)(63*m),old,allowed)!=null);
            Check("New processes are excluded",SafePolicy.CandidateReason(null,executable,(long)(128*m),DateTime.UtcNow.ToFileTimeUtc(),allowed)!=null);
            Check("Malformed creation time fails closed",SafePolicy.CandidateReason(null,executable,(long)(128*m),long.MaxValue,allowed)!=null);
            Check("Protection overrides allowlist",SafePolicy.CandidateReason("protected",executable,(long)(128*m),old,allowed)=="protected");
            string prefs=Path.Combine(directory,"test-preferences-"+Guid.NewGuid().ToString("N")+".xml");
            try {
                var settings=new Preferences {Protected="editor.exe;python.exe"};settings.Allowed.Add(executable);settings.Save(prefs);var read=Preferences.Load(prefs);
                Check("Portable settings round-trip",read.Protected==settings.Protected && read.Allowed.SetEquals(settings.Allowed));
                var copy=settings.Copy();copy.Allowed.Clear();copy.Stages[0]=false;Check("Settings editing uses an independent copy",settings.Allowed.Count==1&&settings.Stages[0]);
                string original=File.ReadAllText(prefs);settings.AutoMinutes=0;bool invalidSave=false;try{settings.Save(prefs);}catch(InvalidDataException){invalidSave=true;}Check("Invalid save preserves the last valid settings",invalidSave&&File.ReadAllText(prefs)==original);settings.AutoMinutes=15;
                settings.Protected=new string('x',70000);invalidSave=false;try{settings.Save(prefs);}catch(InvalidDataException){invalidSave=true;}Check("Oversized settings cannot replace a readable file",invalidSave&&File.ReadAllText(prefs)==original);
                settings.Protected="changed.exe";settings.Save(prefs);Check("Atomic settings replacement",Preferences.Load(prefs).Protected=="changed.exe");
                File.WriteAllText(prefs,"<!DOCTYPE x [<!ENTITY injected SYSTEM 'file:///C:/Windows/win.ini'>]><MemoryCarePreferences version='1'><Protected>&injected;</Protected></MemoryCarePreferences>");
                bool refused=false;try {Preferences.Load(prefs);}catch(System.Xml.XmlException){refused=true;}Check("Settings reject XML external entities",refused);
                File.WriteAllText(prefs,"<MemoryCarePreferences version='1'><Allowed>program.exe</Allowed></MemoryCarePreferences>");refused=false;try {Preferences.Load(prefs);}catch(InvalidDataException){refused=true;}Check("Settings reject relative allowlist entries",refused);
            }finally {if(File.Exists(prefs))File.Delete(prefs);}
        }
        static void AutomationFeatureTests(DateTime now) {
            var protectedSettings=new Preferences {AutoEnabled=true,AutoMode=1,AutoSustainSeconds=0,AutoCooldownMinutes=5};var protectedSchedule=new SmartSchedule();protectedSchedule.Reset(now,1);protectedSchedule.Started(protectedSettings,now);protectedSchedule.Reset(now.AddSeconds(10),1);
            Check("Saving settings cannot bypass an active automatic cooldown",!protectedSchedule.IsDue(protectedSettings,99,now.AddMinutes(1)));
            protectedSchedule.Resume(now.AddSeconds(20),1);Check("Resume cannot bypass the original automatic cooldown",!protectedSchedule.IsDue(protectedSettings,99,now.AddMinutes(2)));
            Check("Saving settings cannot rearm an already-triggered threshold",!protectedSchedule.IsDue(protectedSettings,99,now.AddMinutes(6)));
            var p=new Preferences {AutoEnabled=true,AutoMode=1,AutoThreshold=80,AutoSustainSeconds=30,AutoCooldownMinutes=5};
            var schedule=new SmartSchedule();schedule=new SmartSchedule();schedule.Reset(now,15);
            bool early=false;for(int second=30;second<60;second+=3)early|=schedule.IsDue(p,90,now.AddSeconds(second));
            Check("Threshold waits for sustained high usage",!early&&schedule.IsDue(p,90,now.AddSeconds(60)));
            schedule=new SmartSchedule();schedule.Reset(now,15);for(int second=30;second<48;second+=3)schedule.IsDue(p,90,now.AddSeconds(second));
            schedule.IsDue(p,79,now.AddSeconds(48));early=false;for(int second=51;second<81;second+=3)early|=schedule.IsDue(p,90,now.AddSeconds(second));
            Check("Brief dip resets threshold duration",!early&&schedule.IsDue(p,90,now.AddSeconds(81)));
            Check("Sleep or missing samples cannot count as sustained usage",!schedule.IsDue(p,90,now.AddHours(1)));
            schedule=new SmartSchedule();schedule.Reset(now,15);p.AutoMode=2;p.AutoSustainSeconds=0;
            Check("Combined mode runs on threshold before the interval",schedule.IsDue(p,90,now.AddMinutes(1)));
            schedule.Started(p,now.AddMinutes(1));
            Check("Combined mode prevents a second trigger in the cooldown",!schedule.IsDue(p,90,now.AddMinutes(2)));
            Check("Combined mode still runs on interval while threshold is disarmed",schedule.IsDue(p,90,now.AddMinutes(16)));
            schedule=new SmartSchedule();schedule.Reset(now,15);
            Check("Combined mode timer can fire below threshold",schedule.IsDue(p,40,now.AddMinutes(15)));
            p.AutoMode=0;p.AutoMinutes=1;p.AutoCooldownMinutes=10;schedule.Reset(now,1);schedule.Started(p,now);
            Check("Custom cooldown limits a shorter interval",!schedule.IsDue(p,90,now.AddMinutes(9))&&schedule.IsDue(p,90,now.AddMinutes(10)));
            p.AutoCooldownMinutes=1;schedule.Reset(now,1);schedule.Started(p,now);
            Check("Shorter configured cooldown takes effect",schedule.IsDue(p,90,now.AddMinutes(1)));
            p.AutoMode=2;schedule.Reset(now,1);schedule.Pause(now,30);
            Check("Pause blocks both timer and threshold triggers",!schedule.IsDue(p,99,now.AddMinutes(20))&&schedule.IsPaused(now.AddMinutes(20)));
            schedule.Reset(now.AddMinutes(20),1);
            Check("Saving settings does not override temporary pause",!schedule.IsDue(p,99,now.AddMinutes(21)));
            Check("Temporary pause expires automatically",schedule.IsDue(p,99,now.AddMinutes(30))&&!schedule.IsPaused(now.AddMinutes(30)));
            schedule.Pause(now,60);schedule.Resume(now.AddMinutes(1),1);
            Check("Explicit resume clears pause and waits for the new schedule",!schedule.IsPaused(now.AddMinutes(1))&&!schedule.IsDue(p,99,now.AddMinutes(1))&&schedule.IsDue(p,99,now.AddMinutes(2)));
            p.AutoMode=1;p.AutoSustainSeconds=30;schedule=new SmartSchedule();schedule.Reset(now,15);early=false;
            for(int second=30;second<60;second+=3)early|=schedule.IsDue(p,90,now.AddSeconds(second));
            Check("Invalid memory reading resets sustained threshold tracking",!schedule.IsDue(p,101,now.AddSeconds(60))&&!schedule.IsDue(p,90,now.AddSeconds(63))&&!early);
        }
        static MemorySnapshot EffectMemory(ulong available){return new MemorySnapshot {Total=16*SafePolicy.GiB,Available=available,Commit=8*SafePolicy.GiB,CommitLimit=32*SafePolicy.GiB,Load=80};}
        static void EffectTests(){
            var before=EffectMemory(1024*SafePolicy.MiB);var after=EffectMemory(2048*SafePolicy.MiB);var stages=new[]{StageResult.Make(0,StageState.Completed,@"C:\private\do-not-export")};
            var record=new CleanupEffect(before,after,stages,false,DateTime.UtcNow);before.Available=0;after.Available=0;stages[0].State=StageState.Failed;
            Check("Observation freezes snapshots and stage results",record.Before.Available==1024*SafePolicy.MiB&&record.After.Available==2048*SafePolicy.MiB&&record.State==EffectState.Observing);
            for(int seconds=3;seconds<=60;seconds+=3)record.Add(EffectMemory(1100*SafePolicy.MiB),seconds);
            Check("Continuous low-frequency observations finish after sixty seconds",record.State==EffectState.Completed&&record.Samples.Count==21);
            Check("Observation reports rebound without claiming speed improvement",record.Summary().Contains("回落")&&record.Summary().Contains("不能据此"));
            Check("Export contains stages and samples without private action messages",record.Export().Root.Element("Samples").Elements().Count()==21&&!record.Export().ToString().Contains("do-not-export"));
            var skipped=new CleanupEffect(EffectMemory(1024*SafePolicy.MiB),EffectMemory(2048*SafePolicy.MiB),new[]{StageResult.Make(0,StageState.Skipped,"")},true,DateTime.UtcNow);
            Check("Available memory increase cannot turn a skipped batch into success",skipped.State==EffectState.NoCompletedRequest&&!skipped.Summary().Contains("回落"));
            record=new CleanupEffect(EffectMemory(1024),EffectMemory(2048),new[]{StageResult.Make(0,StageState.Completed,"")},false,DateTime.UtcNow);record.Add(EffectMemory(2048),30);
            Check("Sleep or blocked UI interrupts observation instead of inventing samples",record.State==EffectState.Interrupted&&record.Samples.Count==1);
            record=new CleanupEffect(EffectMemory(1024),EffectMemory(2048),new[]{StageResult.Make(0,StageState.Completed,"")},false,DateTime.UtcNow);record.Interrupt("new cleanup");record.Add(EffectMemory(4096),3);
            Check("New cleanup ends the prior observation before more samples",record.State==EffectState.Interrupted&&record.Samples.Count==1);
            record=new CleanupEffect(EffectMemory(1024),EffectMemory(2048),new[]{StageResult.Make(0,StageState.Completed,"")},false,DateTime.UtcNow);var changed=EffectMemory(2048);changed.Total=32*SafePolicy.GiB;record.Add(changed,3);
            Check("Changed physical capacity prevents misleading same-baseline comparisons",record.State==EffectState.Interrupted);
            record=new CleanupEffect(EffectMemory(1024),EffectMemory(2048),new[]{StageResult.Make(0,StageState.Completed,"")},false,DateTime.UtcNow);record.Add(null,3);
            Check("Missing memory sample ends observation safely",record.State==EffectState.Interrupted);
            record=new CleanupEffect(EffectMemory(1024),EffectMemory(2048),new[]{StageResult.Make(0,StageState.Completed,"")},false,DateTime.UtcNow);for(int n=1;n<=100;n++)record.Add(EffectMemory(2048),n*0.01);
            Check("Observation storage remains bounded",record.State==EffectState.Interrupted&&record.Samples.Count==64);
        }
        static void SmartTests(string directory) {
            EffectTests();
            var now=new DateTime(2026,10,28,0,0,0,DateTimeKind.Utc);var p=new Preferences();
            Check("Automatic cleanup defaults off, six manual stages selected",!p.AutoEnabled && !p.AutoGlobals && p.Stages.Length==6 && p.Stages.All(x=>x));
            var scheduler=new SmartSchedule();scheduler=new SmartSchedule();scheduler.Reset(now,15);
            Check("Disabled automatic mode cannot trigger",!scheduler.IsDue(p,99,now.AddHours(1)));
            p.AutoEnabled=true;p.AutoMode=0;p.AutoMinutes=3;scheduler.Reset(now,3);
            Check("Interval trigger waits for its due time",!scheduler.IsDue(p,90,now.AddMinutes(2)) && scheduler.IsDue(p,90,now.AddMinutes(3)));
            scheduler.Started(p,now.AddMinutes(3));Check("Automatic run applies five-minute cooldown",!scheduler.IsDue(p,90,now.AddMinutes(6)) && scheduler.IsDue(p,90,now.AddMinutes(8)));
            p.AutoMode=1;p.AutoThreshold=80;p.AutoSustainSeconds=0;scheduler=new SmartSchedule();scheduler.Reset(now,15);
            Check("Threshold triggers only at configured load",!scheduler.IsDue(p,79,now.AddMinutes(1)) && scheduler.IsDue(p,80,now.AddMinutes(1)));
            scheduler.Started(p,now.AddMinutes(1));Check("Sustained high load does not retrigger repeatedly",!scheduler.IsDue(p,90,now.AddMinutes(7)));
            Check("Five-point threshold fall rearms trigger",!scheduler.IsDue(p,75,now.AddMinutes(7)) && scheduler.IsDue(p,80,now.AddMinutes(7)));
            scheduler=new SmartSchedule();scheduler.Reset(now,15);scheduler.Defer(now.AddMinutes(1));Check("Deferrals throttle automatic retry",!scheduler.IsDue(p,99,now.AddMinutes(1).AddSeconds(20)) && scheduler.IsDue(p,99,now.AddMinutes(2)));
            AutomationFeatureTests(now);
            var memory=new MemorySnapshot {Total=16*SafePolicy.GiB,Available=3*SafePolicy.GiB,Load=81,Commit=8*SafePolicy.GiB,CommitLimit=32*SafePolicy.GiB};
            Check("User activity blocks automatic cleanup",SmartSchedule.GuardReason(p,memory,false,false,true)!=null);
            Check("Fullscreen blocks automatic cleanup",SmartSchedule.GuardReason(p,memory,true,true,true)!=null);
            Check("Unknown foreground blocks automatic cleanup",SmartSchedule.GuardReason(p,memory,true,false,false)!=null);
            Check("Idle pressured desktop may run automatically",SmartSchedule.GuardReason(p,memory,true,false,true)==null);
            memory.Load=40;Check("Optional threshold guard skips healthy automatic run",SmartSchedule.GuardReason(p,memory,true,false,true)!=null);p.AutoPressureOnly=false;Check("Interval mode can explicitly run without threshold guard",SmartSchedule.GuardReason(p,memory,true,false,true)==null);
            var all=new[]{true,true,true,true,true,true};var calls=new List<int>();var updates=new List<StageResult>();
            Func<int,CancellationToken,System.Threading.Tasks.Task<StageResult>> success=(i,t)=>{calls.Add(i);return System.Threading.Tasks.Task.FromResult(StageResult.Make(i,StageState.Completed,"simulated"));};
            var result=SmartCoordinator.Run(all,false,false,true,success,updates.Add,CancellationToken.None).GetAwaiter().GetResult();
            Check("Six-stage coordinator invokes stages once in order",calls.SequenceEqual(new[]{0,1,2,3,4,5}) && result.Count==6 && result.All(x=>x.State==StageState.Completed));
            calls.Clear();result=SmartCoordinator.Run(all,false,false,false,success,x=>{},CancellationToken.None).GetAwaiter().GetResult();
            Check("Ordinary permission skips all five global stages",calls.SequenceEqual(new[]{0}) && result.Skip(1).All(x=>x.State==StageState.Skipped));
            calls.Clear();result=SmartCoordinator.Run(all,true,false,true,success,x=>{},CancellationToken.None).GetAwaiter().GetResult();
            Check("Automatic globals require separate authorization",calls.SequenceEqual(new[]{0}) && result.Skip(1).All(x=>x.State==StageState.Skipped));
            calls.Clear();result=SmartCoordinator.Run(new[]{true,false,false,true,false,false},false,false,true,success,x=>{},CancellationToken.None).GetAwaiter().GetResult();
            Check("Unchecked stages never invoke their actions",calls.SequenceEqual(new[]{0,3}) && result.Count(x=>x.State==StageState.Skipped)==4);
            calls.Clear();using(var cancel=new CancellationTokenSource()) {
                result=SmartCoordinator.Run(all,false,false,true,(i,t)=>{calls.Add(i);cancel.Cancel();return System.Threading.Tasks.Task.FromResult(StageResult.Make(i,StageState.Completed,"simulated"));},x=>{},cancel.Token).GetAwaiter().GetResult();
                Check("Cancellation prevents all remaining global actions",calls.SequenceEqual(new[]{0}) && result.Skip(1).All(x=>x.State==StageState.Cancelled));
            }
            calls.Clear();result=SmartCoordinator.Run(all,false,false,true,(i,t)=>{calls.Add(i);if(i==2)throw new InvalidOperationException("simulated unsupported system call");return System.Threading.Tasks.Task.FromResult(StageResult.Make(i,StageState.Completed,"simulated"));},x=>{},CancellationToken.None).GetAwaiter().GetResult();
            Check("Failed stage stays failed without false success",result[2].State==StageState.Failed && result[3].State==StageState.Completed && result.Count==6);
            bool rejected=false;try{SmartCoordinator.Run(new[]{true},false,false,true,success,x=>{},CancellationToken.None).GetAwaiter().GetResult();}catch(ArgumentException){rejected=true;}Check("Malformed stage selection is rejected",rejected);
            string file=Path.Combine(directory,"smart-settings-"+Guid.NewGuid().ToString("N")+".xml");
            try {
                p.AutoGlobals=true;p.AutoMode=0;p.AutoMinutes=3;p.Stages=new[]{true,false,true,false,true,false};p.FullStandby=true;p.SmartAllowList=true;p.Notify=false;p.FlushVolume="ALL_FIXED";p.Save(file);var read=Preferences.Load(file);
                Check("Automatic settings and six selections persist",read.AutoEnabled && read.AutoGlobals && read.AutoMode==0 && read.AutoMinutes==3 && read.Stages.SequenceEqual(p.Stages) && read.FullStandby && read.SmartAllowList && !read.Notify && !read.AutoPressureOnly && read.FlushVolume=="ALL_FIXED");
                p.AutoMode=2;p.AutoMinutes=60;p.AutoThreshold=85;p.AutoSustainSeconds=60;p.AutoCooldownMinutes=10;p.Save(file);read=Preferences.Load(file);
                Check("Combined trigger and custom timing persist",read.AutoMode==2&&read.AutoMinutes==60&&read.AutoThreshold==85&&read.AutoSustainSeconds==60&&read.AutoCooldownMinutes==10);
                File.WriteAllText(file,"<MemoryCarePreferences version='1'><Automatic enabled='true' mode='1' threshold='80' minutes='15'/></MemoryCarePreferences>");read=Preferences.Load(file);
                Check("Old configurations keep immediate threshold and five-minute cooldown",read.AutoEnabled&&read.AutoSustainSeconds==0&&read.AutoCooldownMinutes==5);
                File.WriteAllText(file,"<MemoryCarePreferences version='1'><Automatic enabled='true' sustainSeconds='-1'/></MemoryCarePreferences>");rejected=false;try{Preferences.Load(file);}catch(InvalidDataException){rejected=true;}Check("Invalid sustained duration fails closed",rejected);
                File.WriteAllText(file,"<MemoryCarePreferences version='1'><Automatic enabled='true' cooldownMinutes='0'/></MemoryCarePreferences>");rejected=false;try{Preferences.Load(file);}catch(InvalidDataException){rejected=true;}Check("Invalid cooldown fails closed",rejected);
                File.WriteAllText(file,"<MemoryCarePreferences version='1'><Automatic enabled='true' minutes='0'/></MemoryCarePreferences>");rejected=false;try{Preferences.Load(file);}catch(InvalidDataException){rejected=true;}Check("Invalid automatic interval fails closed",rejected);
            }finally{if(File.Exists(file))File.Delete(file);}
            ulong current,peak;bool available=Native.ReadSystemCache(out current,out peak);Check("System working-set statistic is read-only and plausible",!available || peak>=current,available?"read available":"unsupported is handled as unavailable");
        }
        static string HashFile(string path) {using(var sha=SHA256.Create())using(var stream=File.OpenRead(path))return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");}
        static void FullTests(string directory) {
            if(!IsWindowsSandbox() || !Native.Admin) {Check("Full tests require Windows Sandbox and admin",false);return;}
            byte[] memory=new byte[16*1024*1024];new Random(7189).NextBytes(memory);
            string file=Path.Combine(directory,"integrity-canary.bin");File.WriteAllBytes(file,memory);string hash=HashFile(file);
            byte[] expected;using(var sha=SHA256.Create())expected=sha.ComputeHash(memory);
            var pin=GCHandle.Alloc(memory,GCHandleType.Pinned);
            string registry="Software\\MemoryCareSandboxTest-"+Guid.NewGuid().ToString("N");
            using(var key=Registry.CurrentUser.CreateSubKey(registry))key.SetValue("Canary",hash);
            var critical=new Dictionary<int,string>();
            foreach(var p in Process.GetProcesses())using(p)try {if(new[]{"csrss","services","lsass","wininit","winlogon"}.Contains(p.ProcessName))critical[p.Id]=p.ProcessName;}catch(InvalidOperationException){}
            try {
                for(int op=0;op<7;op++) {
                    var watch=Stopwatch.StartNew();
                    systemOperationsExecuted=true;
                    using(var worker=Start("--operation "+op)) {
                        if(!worker.WaitForExit(45000)) {Check("Advanced operation "+op,false,"TIMEOUT: worker left running; no further operations will be attempted.");break;}
                        string result=worker.StandardOutput.ReadToEnd()+worker.StandardError.ReadToEnd();
                        Check("Advanced operation "+op,worker.ExitCode==0,"elapsed_ms="+watch.ElapsedMilliseconds+"; "+result.Trim());
                    }
                    using(var sha=SHA256.Create())Check("Memory canary after operation "+op,Convert.ToBase64String(sha.ComputeHash(memory))==Convert.ToBase64String(expected));
                    Check("File canary after operation "+op,HashFile(file)==hash);
                    using(var key=Registry.CurrentUser.OpenSubKey(registry))Check("Registry canary after operation "+op,key!=null && Convert.ToString(key.GetValue("Canary"))==hash);
                    foreach(var entry in critical) {try {using(var p=Process.GetProcessById(entry.Key))Check("Critical process "+entry.Value+" alive after "+op,!p.HasExited);}catch(ArgumentException) {Check("Critical process "+entry.Value+" alive after "+op,false);}}
                    Thread.Sleep(2000);
                }
            }finally {pin.Free();GC.KeepAlive(memory);Registry.CurrentUser.DeleteSubKeyTree(registry,false);}
        }
    }
}
