using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using MemoryCare.Extreme;

internal static class ExtremeCoreTests {
    static readonly string Balanced="381b4222-f694-41f0-9685-ff5bb260df2e",High="8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    static int failures;static readonly List<string> report=new List<string>();
    static void Check(string name,bool ok) {report.Add((ok?"PASS ":"FAIL ")+name);Console.WriteLine(report[report.Count-1]);if(!ok)failures++;}
    sealed class Backend : IExtremeBackend {
        public bool Ready=true,Owner=true,FailApply,FailVerify,CrashAfterMutation,SkipApply,IgnoreClose;
        public int ApplyCount,RestoreCount;
        public JournalStore Store;
        public Action<Change> AfterRestore;
        public string ExpiredKey;
        public string FileRoot;
        public readonly Dictionary<string,string> Values=new Dictionary<string,string>();
        string Resource(Change change) {return change.Kind+":"+change.Key;}
        string Read(Change change) {if(FileRoot!=null)return File.ReadAllText(Path.Combine(FileRoot,"resource.txt"));return Values[Resource(change)];}
        void Write(Change change,string value) {if(FileRoot!=null){File.WriteAllText(Path.Combine(FileRoot,"resource.txt"),value);return;}Values[Resource(change)]=value;}
        public void Seed(Change change) {if(change.Kind!=ChangeKind.CloseApplication)Write(change,change.Original);}
        public bool RecoveryReady(ModeSession session) {if(FileRoot==null)return Ready;return File.Exists(Path.Combine(FileRoot,"guard.ready"))&&Alive(session.GuardPid,session.GuardCreation);}
        public bool OwnerAlive(ModeSession session) {return FileRoot==null?Owner:Alive(session.OwnerPid,session.OwnerCreation);}
        public bool MatchesOriginal(Change change) {return change.Kind==ChangeKind.CloseApplication||Read(change)==change.Original;}
        public void Apply(Change change) {
            if(Store.Load().Changes.Single(c=>c.Id==change.Id).State!=ChangeState.Prepared)throw new Exception("Intent was not durable before mutation");
            ApplyCount++;if(IgnoreClose)throw new ApplicationStillRunningException("Pending close fixture");if(SkipApply)throw new ChangeSkippedException("Busy fixture; change was not made");if(change.Kind!=ChangeKind.CloseApplication)Write(change,change.Desired);
            if(CrashAfterMutation){using(var self=Process.GetCurrentProcess())self.Kill();Thread.Sleep(Timeout.Infinite);}
            if(FailApply)throw new IOException("Injected failure after mutation");
        }
        public void Restore(Change change) {RestoreCount++;if(change.Key==ExpiredKey)throw new ChangeExpiredException("Original per-user instance removed by Windows after reboot");Write(change,change.Original);if(AfterRestore!=null)AfterRestore(change);}
        public bool IsRestored(Change change) {return !FailVerify&&Read(change)==change.Original;}
    }
    static bool Alive(int pid,long creation) {try {using(var p=Process.GetProcessById(pid))return !p.HasExited&&p.StartTime.ToUniversalTime().ToFileTimeUtc()==creation;}catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}}
    static ModeSession Session() {using(var self=Process.GetCurrentProcess())return new ModeSession {UserSid="S-1-5-21-1-2-3-1001",OwnerPid=self.Id,OwnerCreation=self.StartTime.ToUniversalTime().ToFileTimeUtc(),SessionId=self.SessionId,OwnerImage=self.MainModule.FileName};}
    static Change Power() {return new Change {Kind=ChangeKind.PowerScheme,Key="ActiveScheme",Original=Balanced,Desired=High};}
    static JournalStore Store(string directory,string name,ModeSession session) {var store=new JournalStore(Path.Combine(directory,name+".xml"));store.Create(session);return store;}
    static int Main(string[] args) {
        try {
            if(args.Length==2&&args[0]=="--owner-fixture")return OwnerFixture(args[1]);
            if(args.Length==2&&args[0]=="--guard-fixture")return GuardFixture(args[1]);
            string directory=args.Length>0?Path.GetFullPath(args[0]):Path.Combine(Path.GetTempPath(),"MemoryCareExtremeTests",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
            EngineTests(directory);SkippedDesktopTests(directory);PolicyTests();MaintenanceTests(directory);AccessTests();ContentionTests(directory);CrashTest(directory);
            report.Add("No Windows service, power setting, Explorer instance or user application was modified. Crash tests use dedicated child processes and ordinary files only.");
            File.WriteAllLines(Path.Combine(directory,"extreme-core-results.txt"),report);Console.WriteLine("Failures="+failures);return failures==0?0:1;
        }catch(Exception error){Console.Error.WriteLine(error);return 2;}
    }
    static void SkippedDesktopTests(string directory){
        foreach(bool missing in new[]{false,true}){
            var session=Session();var desktop=new Change{Kind=ChangeKind.CloseExplorer,Key="Explorer",Original="Running",Desired="Stopped"};session.Changes.Add(desktop);
            var store=Store(directory,"skip-desktop-"+missing,session);var backend=new Backend{Store=store,SkipApply=true};backend.Seed(desktop);var engine=new ExtremeEngine(store,backend);engine.Activate();engine.Apply(desktop.Id);
            if(missing)backend.Values["CloseExplorer:Explorer"]="Stopped";
            engine.RequestRestore();bool restored=engine.Recover(RecoveryScope.InteractiveUser);
            Check(missing?"A skipped desktop that later disappears is restored on exit":"A skipped but present desktop is left running without a restart",restored&&backend.Values["CloseExplorer:Explorer"]=="Running"&&backend.RestoreCount==(missing?1:0));
        }
        foreach(bool failVerify in new[]{false,true}){
            var pending=Session();
            var policy=new Change{Kind=ChangeKind.ShellRestartPolicy,Key="AutoRestartShell",Original="1",Desired="0"};
            var desktop=new Change{Kind=ChangeKind.CloseExplorer,Key="Explorer",Original="Running",Desired="Stopped"};
            pending.Changes.Add(policy);pending.Changes.Add(desktop);
            var store=Store(directory,"busy-shell-"+failVerify,pending);
            var backend=new Backend{Store=store};backend.Seed(policy);backend.Seed(desktop);
            var engine=new ExtremeEngine(store,backend);engine.Activate();engine.Apply(policy.Id);
            backend.SkipApply=true;backend.FailVerify=failVerify;bool failed=false;
            try{engine.Apply(desktop.Id);}catch(InvalidOperationException){failed=true;}
            var latest=store.Load();
            Check("Skipped shell rolls its registry intent back immediately, verified="+!failVerify,
                failed==failVerify&&backend.Values["ShellRestartPolicy:AutoRestartShell"]=="1"&&
                latest.Changes[0].State==(failVerify?ChangeState.RetryRequired:ChangeState.Restored)&&
                latest.Phase==(failVerify?ModePhase.RestoreRequested:ModePhase.Active));
        }
        var bootSession=Session();var shell=new Change{Kind=ChangeKind.CloseExplorer,Key="Explorer",Original="Running",Desired="Stopped"};bootSession.Changes.Add(shell);
        var bootStore=Store(directory,"skip-desktop-system",bootSession);var bootBackend=new Backend{Store=bootStore,SkipApply=true};bootBackend.Seed(shell);var bootEngine=new ExtremeEngine(bootStore,bootBackend);bootEngine.Activate();bootEngine.Apply(shell.Id);bootBackend.Values["CloseExplorer:Explorer"]="Stopped";bootEngine.RequestRestore();
        Check("System scope cannot discard a skipped desktop without an interactive check",!bootEngine.Recover(RecoveryScope.System)&&bootStore.Load().Phase==ModePhase.AwaitingUser&&bootBackend.RestoreCount==0);
        Check("Interactive recovery repairs the formerly skipped desktop after system deferral",bootEngine.Recover(RecoveryScope.InteractiveUser)&&bootBackend.Values["CloseExplorer:Explorer"]=="Running"&&bootBackend.RestoreCount==1);
        var present=Session();var existing=new Change{Kind=ChangeKind.CloseExplorer,Key="Explorer",Original="Running",Desired="Stopped"};present.Changes.Add(existing);var presentStore=Store(directory,"skip-desktop-present-system",present);var presentBackend=new Backend{Store=presentStore,SkipApply=true};presentBackend.Seed(existing);var presentEngine=new ExtremeEngine(presentStore,presentBackend);presentEngine.Activate();presentEngine.Apply(existing.Id);presentEngine.RequestRestore();
        bool waits=!presentEngine.Recover(RecoveryScope.System)&&presentStore.Load().Changes[0].State==ChangeState.Skipped;
        Check("A system-scope check preserves the skip decision and never restarts a healthy desktop",waits&&presentEngine.Recover(RecoveryScope.InteractiveUser)&&presentBackend.RestoreCount==0&&presentStore.Load().Changes[0].State==ChangeState.Skipped);
        var drift=Session();var keptDesktop=new Change{Kind=ChangeKind.CloseExplorer,Key="Explorer",Original="Running",Desired="Stopped"};var service=new Change{Kind=ChangeKind.StopService,Key="Fixture",Original="Running",Desired="Stopped"};drift.Changes.Add(keptDesktop);drift.Changes.Add(service);var driftStore=Store(directory,"skip-desktop-drift",drift);var driftBackend=new Backend{Store=driftStore,SkipApply=true};driftBackend.Seed(keptDesktop);driftBackend.Seed(service);var driftEngine=new ExtremeEngine(driftStore,driftBackend);driftEngine.Activate();driftEngine.Apply(keptDesktop.Id);driftBackend.SkipApply=false;driftEngine.Apply(service.Id);driftBackend.AfterRestore=change=>{if(change.Kind==ChangeKind.StopService)driftBackend.Values["CloseExplorer:Explorer"]="Stopped";};driftEngine.RequestRestore();
        Check("Final verification catches a skipped desktop lost while other resources restore",!driftEngine.Recover(RecoveryScope.InteractiveUser)&&driftStore.Load().Changes.Single(c=>c.Kind==ChangeKind.CloseExplorer).State==ChangeState.RetryRequired);
        driftBackend.AfterRestore=null;Check("A retry repairs skipped-desktop drift before reporting complete",driftEngine.Recover(RecoveryScope.InteractiveUser)&&driftBackend.Values["CloseExplorer:Explorer"]=="Running");
    }
    static void EngineTests(string directory) {
        var session=Session();var power=Power();session.Changes.Add(power);var store=Store(directory,"normal",session);var backend=new Backend {Store=store};backend.Seed(power);var engine=new ExtremeEngine(store,backend);
        backend.Ready=false;bool refused=false;try{engine.Activate();}catch(InvalidOperationException){refused=true;}Check("No recovery guard means no activation",refused&&backend.ApplyCount==0);
        backend.Ready=true;Check("Live preparation does not race the independent guard into recovery",!engine.ShouldRecover());
        backend.Ready=true;engine.Activate();engine.Apply(power.Id);Check("Durable Prepared intent precedes actual mutation",backend.ApplyCount==1&&backend.Values["PowerScheme:ActiveScheme"]==High);
        refused=false;try{engine.Apply(power.Id);}catch(InvalidOperationException){refused=true;}Check("An action cannot be applied twice",refused&&backend.ApplyCount==1);
        Check("Alive owner and guard do not trigger recovery",!engine.ShouldRecover());backend.Owner=false;Check("Owner identity death triggers recovery",engine.ShouldRecover());backend.Owner=true;
        engine.RequestRestore();Check("Explicit request triggers recovery despite live owner",engine.ShouldRecover());Check("Normal recovery verifies original state",engine.Recover(RecoveryScope.InteractiveUser)&&backend.Values["PowerScheme:ActiveScheme"]==Balanced);
        int restored=backend.RestoreCount;engine.Recover(RecoveryScope.InteractiveUser);Check("Repeated recovery is idempotent",backend.RestoreCount==restored);

        session=Session();power=Power();session.Changes.Add(power);store=Store(directory,"guard-lost",session);backend=new Backend {Store=store};backend.Seed(power);engine=new ExtremeEngine(store,backend);engine.Activate();backend.Ready=false;
        refused=false;try{engine.Apply(power.Id);}catch(InvalidOperationException){refused=true;}Check("Losing guard stops mutations and requests restore",refused&&backend.ApplyCount==0&&store.Load().Phase==ModePhase.RestoreRequested);

        session=Session();power=Power();session.Changes.Add(power);store=Store(directory,"partial-failure",session);backend=new Backend {Store=store,FailApply=true};backend.Seed(power);engine=new ExtremeEngine(store,backend);engine.Activate();
        try{engine.Apply(power.Id);}catch(IOException){}Check("Failure after mutation remains recoverable",store.Load().Changes[0].State==ChangeState.RetryRequired&&backend.Values["PowerScheme:ActiveScheme"]==High);
        backend.FailVerify=true;Check("Unverified recovery never reports restored",!engine.Recover(RecoveryScope.InteractiveUser)&&store.Load().Phase==ModePhase.RecoveryFailed);
        backend.FailVerify=false;Check("Failed recovery can retry to verified completion",engine.Recover(RecoveryScope.InteractiveUser));

        session=Session();var outer=new Change {Kind=ChangeKind.StopService,Key="Dependent",Original="Running",Desired="Stopped"};var inner=new Change {Kind=ChangeKind.StopService,Key="Dependency",Original="Running",Desired="Stopped"};session.Changes.Add(outer);session.Changes.Add(inner);
        store=Store(directory,"restore-state-drift",session);backend=new Backend {Store=store};backend.Seed(outer);backend.Seed(inner);engine=new ExtremeEngine(store,backend);engine.Activate();engine.Apply(outer.Id);engine.Apply(inner.Id);
        var drifting=backend;backend.AfterRestore=change=>{if(change.Key=="Dependent")drifting.Values["StopService:Dependency"]="Stopped";};
        Check("Whole-session verification catches state drift caused by a later restore",!engine.Recover(RecoveryScope.InteractiveUser)&&store.Load().Changes.Single(c=>c.Key=="Dependency").State==ChangeState.RetryRequired);
        backend.Values["StopService:Dependent"]="Stopped";backend.AfterRestore=null;Check("Previously restored items are rechecked and repaired in the same retry",engine.Recover(RecoveryScope.InteractiveUser)&&backend.Values["StopService:Dependency"]=="Running"&&backend.Values["StopService:Dependent"]=="Running");

        session=Session();var expiredService=new Change {Kind=ChangeKind.StopService,Key="UserSvc_abc",Original="Running",Desired="Stopped"};session.Changes.Add(expiredService);store=Store(directory,"expired-user-service",session);backend=new Backend {Store=store,ExpiredKey=expiredService.Key};backend.Seed(expiredService);engine=new ExtremeEngine(store,backend);engine.Activate();engine.Apply(expiredService.Id);
        Check("Deleted old-session services are explicitly skipped rather than falsely marked running",engine.Recover(RecoveryScope.System)&&store.Load().Changes[0].State==ChangeState.Skipped&&store.Load().Changes[0].Error.Length>0);
        session=Session();power=Power();session.Changes.Add(power);store=Store(directory,"invalid-expiry",session);backend=new Backend {Store=store,ExpiredKey=power.Key};backend.Seed(power);engine=new ExtremeEngine(store,backend);engine.Activate();engine.Apply(power.Id);
        Check("Session expiry cannot bypass power-setting restoration",!engine.Recover(RecoveryScope.System)&&store.Load().Changes[0].State==ChangeState.RetryRequired);

        session=Session();power=Power();session.Changes.Add(power);var desktop=new Change {Kind=ChangeKind.CloseExplorer,Key="Explorer",Original="Running",Desired="Stopped"};session.Changes.Add(desktop);
        var app=new Change {Kind=ChangeKind.CloseApplication,Key=session.OwnerPid.ToString(),ExpectedImage=session.OwnerImage,ProcessCreation=session.OwnerCreation,Original="Running",Desired="Closed"};session.Changes.Add(app);
        store=Store(directory,"boot-user",session);backend=new Backend {Store=store};backend.Seed(power);backend.Seed(desktop);engine=new ExtremeEngine(store,backend);engine.Activate();foreach(var change in session.Changes)engine.Apply(change.Id);
        Check("Boot recovery restores system and defers interactive desktop",!engine.Recover(RecoveryScope.System)&&store.Load().Phase==ModePhase.AwaitingUser&&backend.Values["PowerScheme:ActiveScheme"]==Balanced&&backend.Values["CloseExplorer:Explorer"]=="Stopped");
        restored=backend.RestoreCount;Check("Logon recovery restores desktop without reopening apps",engine.Recover(RecoveryScope.InteractiveUser)&&backend.RestoreCount==restored+1&&backend.Values["CloseExplorer:Explorer"]=="Running");

        session=Session();power=Power();session.Changes.Add(power);store=Store(directory,"backup",session);backend=new Backend {Store=store};backend.Seed(power);engine=new ExtremeEngine(store,backend);engine.Activate();engine.Apply(power.Id);File.WriteAllText(store.PathName,"corrupted");
        Check("Corrupted primary loads backup only in restore mode",store.Load().LoadedBackup&&store.Load().Phase==ModePhase.RestoreRequested);
        Check("Backup can recover a mutation with incomplete final record",engine.Recover(RecoveryScope.InteractiveUser)&&backend.Values["PowerScheme:ActiveScheme"]==Balanced);
        Check("Backup recovery does not preserve corrupt primary as the only backup",new JournalStore(store.PathName+".bak").Load().Id==session.Id);

        session=Session();power=Power();session.Changes.Add(power);store=Store(directory,"valid-xml-corruption",session);backend=new Backend {Store=store};backend.Seed(power);engine=new ExtremeEngine(store,backend);engine.Activate();
        File.WriteAllText(store.PathName,File.ReadAllText(store.PathName).Replace(Balanced,High));Check("Checksum catches syntactically valid journal corruption",store.Load().LoadedBackup);

        session=Session();power=Power();session.Changes.Add(power);store=Store(directory,"original-changed",session);backend=new Backend {Store=store};backend.Seed(power);engine=new ExtremeEngine(store,backend);engine.Activate();backend.Values["PowerScheme:ActiveScheme"]=Guid.NewGuid().ToString();engine.Apply(power.Id);
        Check("A stale planned original is skipped rather than overwritten",backend.ApplyCount==0&&store.Load().Changes[0].State==ChangeState.Skipped);

        string malicious=Path.Combine(directory,"malicious.xml");File.WriteAllText(malicious,"<!DOCTYPE x [<!ENTITY e SYSTEM 'file:///C:/Windows/win.ini'>]><MemoryCareExtreme>&e;</MemoryCareExtreme>");
        refused=false;try{new JournalStore(malicious).Load();}catch(System.Xml.XmlException){refused=true;}Check("Recovery journal rejects external XML entities",refused);
    }
    static void PolicyTests() {
        var defaults=ExtremePolicy.DefaultWhitelist();
        Check("Default whitelist covers only essential functional groups",defaults.Length==6&&defaults.All(g=>g.Processes.Length>0&&g.Services.Length>0));
        Check("Every displayed default process has enforced protection",defaults.SelectMany(g=>g.Processes).All(name=>ExtremePolicy.IsDefaultProtectedProcess(name,@"C:\Apps\"+name)));
        Check("Every displayed default service has enforced protection",defaults.SelectMany(g=>g.Services).All(ExtremePolicy.IsCoreService));
        Check("Ordinary office chat and browser tasks are not default-whitelisted",new[]{"wps.exe","WeChat.exe","QQ.exe","chrome.exe"}.All(name=>!ExtremePolicy.IsDefaultProtectedProcess(name,@"C:\Apps\"+name)));
        Check("Normal idle recovery requires an acknowledged OS lifecycle transition",ExtremePolicy.NormalManagedIdle("DoSvc",true,true,true,0,0,"Manual")&&!ExtremePolicy.NormalManagedIdle("DoSvc",true,false,true,0,0,"Manual"));
        Check("Idle recovery cannot conceal a failed, disabled, or third-party service",!ExtremePolicy.NormalManagedIdle("DoSvc",true,true,true,5,0,"Manual")&&!ExtremePolicy.NormalManagedIdle("DoSvc",true,true,true,0,0,"Disabled")&&!ExtremePolicy.NormalManagedIdle("Vendor",true,true,true,0,0,"Manual"));
        Check("Old per-user instance may expire only after a newer OS boot",ExtremePolicy.ExpiredPerUserInstance("UdkUserSvc_abc",0x60,100,200,true)&&!ExtremePolicy.ExpiredPerUserInstance("UdkUserSvc_abc",0x60,100,90,true));
        Check("An existing or non-user service can never be retired by the expiry rule",!ExtremePolicy.ExpiredPerUserInstance("UdkUserSvc_abc",0x60,100,200,false)&&!ExtremePolicy.ExpiredPerUserInstance("Vendor_abc",0x20,100,200,true));
        Check("Expiry requires a genuine template and valid instance suffix",!ExtremePolicy.ExpiredPerUserInstance("UdkUserSvc_abc",0xe0,100,200,true)&&!ExtremePolicy.ExpiredPerUserInstance("UdkUserSvc_nothex",0x60,100,200,true));
        string[] registryDependencies;
        Check("Readable service registry with no dependency values is a known empty set",ExtremePolicy.SimpleRegistryDependencies(null,null,out registryDependencies)&&registryDependencies.Length==0);
        Check("Registry fallback preserves named dependency closure",ExtremePolicy.SimpleRegistryDependencies(new[]{"RpcSs","Nsi","rpcss"},new string[0],out registryDependencies)&&registryDependencies.SequenceEqual(new[]{"RpcSs","Nsi"}));
        Check("Registry fallback refuses unresolved service groups",!ExtremePolicy.SimpleRegistryDependencies(null,new[]{"Network"},out registryDependencies));
        Check("Registry fallback refuses wrong value types",!ExtremePolicy.SimpleRegistryDependencies("RpcSs",null,out registryDependencies));
        Check("Registry fallback refuses malformed or group-prefixed service names",!ExtremePolicy.SimpleRegistryDependencies(new[]{"+Network"},null,out registryDependencies)&&!ExtremePolicy.SimpleRegistryDependencies(new[]{"Bad/Name"},null,out registryDependencies));
        var options=new ExtremeOptions {UserSid="user",Session=1,OwnerPid=10,GuardPid=11,CloseExplorer=true};
        foreach(string approved in new[]{"OptionalA","OptionalB","AudioDependency","DeviceDependency"})options.ApprovedServices.Add(approved);
        options.WhiteImages.Add(@"C:\Apps\Game.exe");
        var records=new[]{new ProcessRecord {Pid=20,Name="Game.exe",Image=@"C:\Apps\Game.exe",ParentPid=99},new ProcessRecord {Pid=21,Name="helper.exe",ParentPid=20},new ProcessRecord {Pid=22,Name="child.exe",ParentPid=21},new ProcessRecord {Pid=99,Name="explorer.exe",Image=@"C:\Windows\explorer.exe"},new ProcessRecord {Pid=30,Name="Other.exe",ParentPid=99},new ProcessRecord {Pid=40,Name="clash-core-service.exe"},new ProcessRecord {Pid=41,Name="tunnel.exe",ParentPid=40}};
        var closure=ExtremePolicy.WhiteProcessClosure(records,options);Check("Whitelist protects transitive application children",closure.Contains(20)&&closure.Contains(21)&&closure.Contains(22));Check("Network tunnel children remain protected",closure.Contains(40)&&closure.Contains(41));
        options.WhiteImages.Add(@"C:\Windows\explorer.exe");closure=ExtremePolicy.WhiteProcessClosure(records,options);Check("Keeping Explorer does not whitelist every desktop-launched app",!closure.Contains(30));
        var foreign=new ProcessRecord {Pid=113,Session=1,Sid="user",Name="explorer.exe",Image=@"C:\Apps\explorer.exe",Verified=true};
        Check("A same-name program outside Windows is never a shell or a termination candidate",!ExtremePolicy.IsSystemExplorer(foreign)&&ExtremePolicy.ProcessKeepReason(foreign,options,closure)!=null);
        foreign.Image=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        Check("Verified explorer under Windows can be recognized",ExtremePolicy.IsSystemExplorer(foreign));
        foreign.Verified=false;
        Check("Unverified explorer identity cannot be treated as the shell",!ExtremePolicy.IsSystemExplorer(foreign));
        var process=new ProcessRecord {Pid=50,Name="optional.exe",Image=@"C:\Apps\optional.exe",Sid="user",Session=1,Verified=true};Check("Verified optional same-user app is eligible",ExtremePolicy.ProcessKeepReason(process,options,closure)==null);
        process.Verified=false;Check("Unknown process identity is protected",ExtremePolicy.ProcessKeepReason(process,options,closure)!=null);process.Verified=true;process.Critical=true;Check("Critical status overrides aggressive mode",ExtremePolicy.ProcessKeepReason(process,options,closure)!=null);process.Critical=false;process.ServiceHost=true;Check("Service processes are never directly killed",ExtremePolicy.ProcessKeepReason(process,options,closure)!=null);
        var core=new ServiceRecord {Name="Audiosrv",Running=true,CanStop=true,DependenciesKnown=true};core.Dependencies.Add("AudioDependency");var dependency=new ServiceRecord {Name="AudioDependency",Running=true,CanStop=true,DependenciesKnown=true};
        var first=new ServiceRecord {Name="OptionalA",Running=true,CanStop=true,DependenciesKnown=true};first.Dependencies.Add("OptionalB");var second=new ServiceRecord {Name="OptionalB",Running=true,CanStop=true,DependenciesKnown=true};Dictionary<string,string> reasons;
        var order=ExtremePolicy.StopOrder(new[]{core,dependency,first,second},options,out reasons);Check("Audio and its dependency closure remain protected",!order.Any(x=>x.Name=="Audiosrv"||x.Name=="AudioDependency"));Check("Optional dependent stops before its dependency",order.Select(x=>x.Name).SequenceEqual(new[]{"OptionalA","OptionalB"}));
        var userService=new ServiceRecord {Name="UdkUserSvc_abc",Running=true,CanStop=true,DependenciesKnown=true,PerUser=true};userService.Dependencies.Add(second.Name);
        var userOrder=ExtremePolicy.StopOrder(new[]{userService,second},options,out reasons);Check("Per-user services and their dependencies are never stopped",userOrder.Count==0&&reasons.ContainsKey(userService.Name));
        var managed=new ServiceRecord {Name="WdiSystemHost",Running=true,CanStop=true,DependenciesKnown=true,SystemManaged=true};var optionalOs=new ServiceRecord {Name="DiagTrack",Running=true,CanStop=true,DependenciesKnown=true,SystemManaged=true};
        var managedOrder=ExtremePolicy.StopOrder(new[]{managed,optionalOs},options,out reasons);Check("OS lifecycle services stay running while selected optional OS services remain eligible",managedOrder.Count==1&&managedOrder[0].Name=="DiagTrack");
        options.WhiteServices.Add("OptionalA");order=ExtremePolicy.StopOrder(new[]{first,second},options,out reasons);Check("Service whitelist retains dependencies",order.Count==0);
        options.WhiteServices.Clear();first.Image=@"C:\Apps\WhiteService.exe";options.WhiteImages.Add(first.Image);order=ExtremePolicy.StopOrder(new[]{first,second},options,out reasons);Check("Application image whitelist also retains its service dependencies",order.Count==0);
        first.DependenciesKnown=false;order=ExtremePolicy.StopOrder(new[]{first,second},options,out reasons);Check("Unknown running service dependencies fail closed",order.Count==0);
        Check("Machine-specific network and remote services protected",ExtremePolicy.IsCoreService("RJSuService")&&ExtremePolicy.IsCoreService("clash_verge_service")&&ExtremePolicy.IsCoreService("AnyDesk")&&ExtremePolicy.IsCoreService("RvControlSvc"));
        Check("RDP and VM integration remain available for remote recovery",new[]{"TermService","SessionEnv","UmRdpService","vmicheartbeat","vmicvss","vmicshutdown"}.All(ExtremePolicy.IsCoreService));
        Check("Recovery logon, microphone permissions and virtual networking stay protected",new[]{"seclogon","camsvc","NetSetupSvc","CryptSvc","vmms","vmcompute","hns","HvHost","SharedAccess","WinNAT"}.All(ExtremePolicy.IsCoreService));
        var security=new[]{new ProcessRecord {Pid=100,Name="avpui.exe"},new ProcessRecord {Pid=101,Name="RvRvpnGui.exe"},new ProcessRecord {Pid=102,Name="AgentSpeed.exe"}};
        Check("Security UI and machine connection frontends are protected",ExtremePolicy.WhiteProcessClosure(security,options).Count==3);
        var inputRoot=new ProcessRecord {Pid=301,Name="CTFMON.EXE",Image=@"C:\Windows\System32\ctfmon.exe",Sid="user",Session=1,Verified=true};
        var inputChild=new ProcessRecord {Pid=302,ParentPid=301,Name="CandidateHost.exe",Image=@"C:\Apps\CandidateHost.exe",Sid="user",Session=1,Verified=true};
        var inputGrandchild=new ProcessRecord {Pid=303,ParentPid=302,Name="InputWorker.exe",Image=@"C:\Apps\InputWorker.exe",Sid="user",Session=1,Verified=true};
        var inputOptions=new ExtremeOptions {Session=1,UserSid="user",ForceApplications=true};
        var inputClosure=ExtremePolicy.WhiteProcessClosure(new[]{inputRoot,inputChild,inputGrandchild},inputOptions);
        Check("Default input method and its descendants survive even with force enabled",new[]{inputRoot,inputChild,inputGrandchild}.All(p=>ExtremePolicy.ProcessKeepReason(p,inputOptions,inputClosure)!=null));
        Check("Default input method services survive explicit optional-service approval",new[]{"TextInputManagementService","TabletInputService"}.All(name=>{var inputService=new ServiceRecord {Name=name,Running=true,CanStop=true,DependenciesKnown=true};inputOptions.ApprovedServices.Add(name);Dictionary<string,string> kept;return ExtremePolicy.StopOrder(new[]{inputService},inputOptions,out kept).Count==0;}));
        Check("Input default catalog stays available without a personal whitelist",ExtremePolicy.DefaultWhitelist().Any(group=>group.Title=="输入法（始终保留）"&&group.Processes.Contains("ctfmon.exe")));
        var audio=new ProcessRecord {Pid=201,Name="client.exe",Image=@"C:\Program Files\FxSound\client.exe",Sid="user",Session=1,Verified=true};
        var audioChild=new ProcessRecord {Pid=202,ParentPid=201,Name="helper.exe",Image=@"C:\Apps\helper.exe",Sid="user",Session=1,Verified=true};
        var roleClosure=ExtremePolicy.WhiteProcessClosure(new[]{audio,audioChild},options);
        Check("Audio routing app with generic exe name and its helper survive",ExtremePolicy.ProcessKeepReason(audio,options,roleClosure)!=null&&ExtremePolicy.ProcessKeepReason(audioChild,options,roleClosure)!=null);
        Check("Host headset controller and remote audio roles are retained",ExtremePolicy.HasProtectedRole("VGN VHUB.exe","")&&ExtremePolicy.HasProtectedRole("service.exe",@"C:\Program Files\ToDesk\service.exe"));
        var device=new ServiceRecord {Name="LGHUBUpdaterService",Running=true,CanStop=true,DependenciesKnown=true};device.Dependencies.Add("DeviceDependency");
        var deviceDependency=new ServiceRecord {Name="DeviceDependency",Running=true,CanStop=true,DependenciesKnown=true};
        order=ExtremePolicy.StopOrder(new[]{device,deviceDependency,first,second},options,out reasons);
        Check("Peripheral service with no app SCM link retains its dependency",!order.Any(s=>s.Name==device.Name||s.Name==deviceDependency.Name));
        Check("Game anti-cheat services stay protected without declared game dependencies",ExtremePolicy.HasProtectedRole("vgc","")&&ExtremePolicy.HasProtectedRole("BEService","")&&ExtremePolicy.HasProtectedRole("service.exe",@"C:\Games\EasyAntiCheat\service.exe"));
        Check("Unrelated optional apps remain eligible after role protection",!ExtremePolicy.HasProtectedRole("OptionalA",@"C:\Apps\optional.exe"));
        var reviewedDependency=new ServiceRecord {Name="ReviewedDependency",Running=true,CanStop=true,DependenciesKnown=true};options.ApprovedServices.Add(reviewedDependency.Name);
        var unknown=new ServiceRecord {Name="UnknownRouteProvider",Running=true,CanStop=true,DependenciesKnown=true};unknown.Dependencies.Add(reviewedDependency.Name);
        order=ExtremePolicy.StopOrder(new[]{unknown,reviewedDependency},options,out reasons);
        Check("Unknown third-party service retains its dependencies by default",order.Count==0);
        options.ApprovedServices.Add(unknown.Name);
        Check("Explicit service approval permits known nonprotected stop ordering",ExtremePolicy.StopOrder(new[]{unknown,reviewedDependency},options,out reasons).Count==2);
        options.ApprovedServices.Add(device.Name);
        Check("Explicit service approval cannot override peripheral protection",ExtremePolicy.StopOrder(new[]{device,deviceDependency},options,out reasons).Count==0);
        options.ApprovedServices.Add("Audiosrv");options.WhiteServices.Add(unknown.Name);
        Check("Approval cannot override core or user whitelist",ExtremePolicy.StopOrder(new[]{core,dependency,unknown,reviewedDependency},options,out reasons).Count==0);
        Check("Copied execution options retain reviewed service approvals",options.Copy().ApprovedServices.SetEquals(options.ApprovedServices));
    }
    static void MaintenanceTests(string directory) {
        var waiting=Session();var request=new Change{Kind=ChangeKind.CloseApplication,Key="12456",ProcessCreation=100,ExpectedImage=@"C:\Apps\Sample.exe",Original="Running",Desired="Closed"};
        waiting.Changes.Add(request);var requestStore=Store(directory,"pending-close",waiting);
        var waitingBackend=new Backend{Store=requestStore,IgnoreClose=true};var waitingEngine=new ExtremeEngine(requestStore,waitingBackend);
        waitingEngine.Activate();waitingEngine.Apply(request.Id);
        Check("A window close request is distinguished from a skipped or exited process",requestStore.Load().Changes.Single().State==ChangeState.CloseRequested);
        waitingEngine.RequestRestore();
        Check("Restoring the system preserves the original close request outcome",waitingEngine.Recover(RecoveryScope.InteractiveUser)&&requestStore.Load().Changes.Single().State==ChangeState.CloseRequested);
        var session=Session();var service=new Change {Kind=ChangeKind.StopService,Key="OptionalWorker",Original="Running",Desired="Stopped",ExpectedImage=@"C:\Services\OptionalWorker.exe"};
        var app=new Change {Kind=ChangeKind.CloseApplication,Key="12345",ProcessCreation=100,ExpectedImage=@"C:\Apps\Background.exe",Original="Running",Desired="Closed"};session.Changes.Add(service);session.Changes.Add(app);
        var store=Store(directory,"maintenance",session);var backend=new Backend {Store=store};backend.Seed(service);var engine=new ExtremeEngine(store,backend);engine.Activate();engine.Apply(service.Id);engine.Apply(app.Id);
        session=store.Load();var options=new ExtremeOptions {Session=1,UserSid="user",CloseExplorer=true};
        options.ApprovedServices.Add(service.Key);
        var restarted=new ProcessRecord {Pid=12346,Creation=200,Name="Background.exe",Image=app.ExpectedImage,Session=1,Sid="user",Verified=true};
        var unrelated=new ProcessRecord {Pid=12347,Creation=300,Name="NewGame.exe",Image=@"C:\Games\NewGame.exe",Session=1,Sid="user",Verified=true};
        var records=new[]{restarted,unrelated};var services=new[]{new ServiceRecord {Name=service.Key,Image=service.ExpectedImage,Running=true,CanStop=true,DependenciesKnown=true}};
        var planner=new ExtremeMaintenance();long now=DateTime.UtcNow.Ticks;var changes=planner.Plan(session,records,services,options,now);
        Check("Maintenance handles the previously stopped service without closing a reopened app",changes.Count==1&&changes.Single().Kind==ChangeKind.StopService);
        options.ForceApplications=true;
        Check("Force approval never applies to a new app instance",!new ExtremeMaintenance().Plan(session,records,services,options,now).Any(c=>c.Kind==ChangeKind.CloseApplication));
        Check("Maintenance leaves newly launched unrelated programs alone",!changes.Any(c=>c.ExpectedImage==unrelated.Image));
        services[0].Image=@"C:\Services\Replacement.exe";
        Check("Maintenance refuses the same service name after executable replacement",!new ExtremeMaintenance().Plan(session,records,services,options,now).Any(c=>c.Kind==ChangeKind.StopService));services[0].Image=service.ExpectedImage;
        bool changedServiceRefused=false;int previousCount=store.Load().Changes.Count;
        try{engine.AddMaintenance(new Change {Kind=ChangeKind.StopService,Key=service.Key,ExpectedImage=@"C:\Services\Replacement.exe",Original="Running",Desired="Stopped"});}catch(InvalidOperationException){changedServiceRefused=true;}
        Check("Engine rejects a substituted service before journaling a new stop",changedServiceRefused&&store.Load().Changes.Count==previousCount);
        Check("Maintenance target cooldown prevents repeated churn",planner.Plan(session,records,services,options,now+TimeSpan.FromSeconds(10).Ticks).Count==0);
        Check("Maintenance cooldown expires without disabling protection",planner.Plan(session,records,services,options,now+TimeSpan.FromSeconds(31).Ticks).Count==1);
        options.WhiteImages.Add(app.ExpectedImage);options.WhiteServices.Add(service.Key);
        Check("Maintenance rechecks current whitelist",new ExtremeMaintenance().Plan(session,records,services,options,now).Count==0);options.WhiteImages.Clear();options.WhiteServices.Clear();
        options.WhiteImages.Add(@"C:\Apps\KeptGame.exe");services[0].Pid=77;
        var keptRecords=new[]{new ProcessRecord {Pid=76,Image=@"C:\Apps\KeptGame.exe"},new ProcessRecord {Pid=77,ParentPid=76,Image=@"C:\Apps\ServiceHelper.exe"}};
        Check("Maintenance protects newly related services of a whitelisted application",new ExtremeMaintenance().Plan(session,keptRecords,services,options,now).Count==0);
        Check("Per-scan service protection does not alter the saved whitelist",!options.WhiteServices.Contains(service.Key));services[0].Pid=0;options.WhiteImages.Clear();
        restarted.Critical=true;Check("Maintenance rechecks critical process status",new ExtremeMaintenance().Plan(session,records,new ServiceRecord[0],options,now).Count==0);restarted.Critical=false;
        session.Phase=ModePhase.RestoreRequested;Check("Maintenance stops planning immediately after restore request",new ExtremeMaintenance().Plan(session,records,services,options,now).Count==0);session=store.Load();
        var declined=new Change {Kind=ChangeKind.CloseApplication,Key="12348",ExpectedImage=unrelated.Image,ProcessCreation=300,Original="Running",Desired="Closed",State=ChangeState.Skipped};session.Changes.Add(declined);
        Check("An application that refused initial closure is never retried by maintenance",!new ExtremeMaintenance().Plan(session,records,services,options,now).Any(c=>c.ExpectedImage==unrelated.Image));session.Changes.Remove(declined);
        bool refused=false;
        var reopen=new Change {Kind=ChangeKind.CloseApplication,Key=restarted.Pid.ToString(),ExpectedImage=restarted.Image,ProcessCreation=restarted.Creation,Original="Running",Desired="Closed"};
        try{engine.AddMaintenance(reopen);}catch(InvalidOperationException){refused=true;}
        Check("Even the durable maintenance boundary rejects reopened apps",refused&&backend.ApplyCount==2&&store.Load().Changes.Count==2);
        backend.Values["StopService:"+service.Key]="Running";string serviceId=engine.AddMaintenance(changes.Single(c=>c.Kind==ChangeKind.StopService));engine.Apply(serviceId);
        Check("Restarted service has its own durable stop record",store.Load().Changes.Count(c=>c.Kind==ChangeKind.StopService)==2&&backend.Values["StopService:"+service.Key]=="Stopped");
        refused=false;try{engine.AddMaintenance(Power());}catch(InvalidOperationException){refused=true;}Check("Maintenance cannot append power or registry changes",refused);
        refused=false;try{engine.AddMaintenance(new Change {Kind=ChangeKind.StopService,Key="UnplannedService",Original="Running",Desired="Stopped"});}catch(InvalidOperationException){refused=true;}Check("Maintenance cannot expand the approved target set",refused);
        engine.RequestRestore();refused=false;try{engine.AddMaintenance(new Change {Kind=ChangeKind.StopService,Key=service.Key,Original="Running",Desired="Stopped"});}catch(InvalidOperationException){refused=true;}Check("Concurrent exit prevents all further durable additions",refused);
        Check("Maintenance changes recover service without reopening apps",engine.Recover(RecoveryScope.InteractiveUser)&&backend.Values["StopService:"+service.Key]=="Running"&&backend.RestoreCount==2);

        session=Session();for(int i=0;i<64;i++)session.Changes.Add(new Change {Kind=ChangeKind.StopService,Key="RestartLoop",Original="Running",Desired="Stopped",ExpectedImage=@"C:\Services\Loop.exe",State=ChangeState.Applied});
        store=Store(directory,"maintenance-limit",session);backend=new Backend {Store=store};engine=new ExtremeEngine(store,backend);engine.Activate();refused=false;
        try{engine.AddMaintenance(new Change {Kind=ChangeKind.StopService,Key="RestartLoop",Original="Running",Desired="Stopped",ExpectedImage=@"C:\Services\Loop.exe"});}catch(InvalidOperationException){refused=true;}
        Check("Endless restart loops request recovery at the durable retry limit",refused&&store.Load().Phase==ModePhase.RestoreRequested&&store.Load().Changes.Count==64);
    }
    static void AccessTests() {
        const string userSid="S-1-5-21-100-200-300-1004",otherSid="S-1-5-21-100-200-300-1005";
        XNamespace ns="http://schemas.microsoft.com/windows/2004/02/mit/task";
        var principal=new XElement(ns+"Principal",new XElement(ns+"UserId",userSid));
        var logon=new XElement(ns+"LogonTrigger",new XElement(ns+"UserId",userSid));
        var task=new XElement(ns+"Task",new XElement(ns+"Principals",principal),new XElement(ns+"Triggers",logon));
        Check("Registered principal and default-enabled logon use their stored user SID",RecoveryAccess.TaskAccountMatches(RecoveryAccess.TaskPrincipalAccount(task),userSid)&&RecoveryAccess.HasUserLogonTrigger(task,userSid));
        principal.SetElementValue(ns+"UserId",otherSid);
        Check("The right logon trigger cannot authorize a different principal",!RecoveryAccess.TaskAccountMatches(RecoveryAccess.TaskPrincipalAccount(task),userSid));
        logon.SetElementValue(ns+"Enabled",false);
        Check("Disabled logon trigger cannot authorize recovery",!RecoveryAccess.HasUserLogonTrigger(task,userSid));
        logon.SetElementValue(ns+"Enabled",true);logon.SetElementValue(ns+"UserId",otherSid);
        Check("An enabled logon for a different user is rejected",!RecoveryAccess.HasUserLogonTrigger(task,userSid));
        logon.Element(ns+"UserId").Remove();principal.Element(ns+"UserId").Remove();principal.SetElementValue(ns+"GroupId",userSid);
        Check("Group principals and unspecified logon users are rejected",!RecoveryAccess.TaskAccountMatches(RecoveryAccess.TaskPrincipalAccount(task),userSid)&&!RecoveryAccess.HasUserLogonTrigger(task,userSid));
        Check("Task accounts normalize SYSTEM names and SID safely",RecoveryAccess.TaskAccountMatches("SYSTEM","S-1-5-18")&&RecoveryAccess.TaskAccountMatches("system","S-1-5-18")&&RecoveryAccess.TaskAccountMatches("NT AUTHORITY\\SYSTEM","S-1-5-18")&&RecoveryAccess.TaskAccountMatches("S-1-5-18","S-1-5-18"));
        Check("Task identity validation rejects wrong or missing accounts",!RecoveryAccess.TaskAccountMatches("S-1-5-19","S-1-5-18")&&!RecoveryAccess.TaskAccountMatches("","S-1-5-18"));
        Check("Recovery files require positive SYSTEM and administrator full access",RecoveryAccess.TrustedRecoveryDescriptor("O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FR;;;BU)")&&!RecoveryAccess.TrustedRecoveryDescriptor("O:BAG:BAD:P(A;;FR;;;SY)(A;;FA;;;BA)"));
        Check("Recovery file ACL rejects missing SYSTEM and untrusted writes",!RecoveryAccess.TrustedRecoveryDescriptor("O:BAG:BAD:P(A;;FA;;;BA)")&&!RecoveryAccess.TrustedRecoveryDescriptor("O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GW;;;BU)"));
        Check("Recovery file ACL rejects denial of recovery access",!RecoveryAccess.TrustedRecoveryDescriptor("O:BAG:BAD:P(D;;FR;;;SY)(A;;FA;;;SY)(A;;FA;;;BA)"));
        Check("Service path binding is case-insensitive but rejects replacements",ExtremePolicy.SameServiceImage(@"C:\Apps\service.exe",@"c:\apps\SERVICE.EXE",false)&&!ExtremePolicy.SameServiceImage(@"C:\Apps\service.exe",@"C:\Apps\replacement.exe",false));
        Check("Legacy service records can restore but cannot authorize new actions",ExtremePolicy.SameServiceImage("",@"C:\Apps\service.exe",true)&&!ExtremePolicy.SameServiceImage("",@"C:\Apps\service.exe",false));
        Check("SCM access denial before stop is a refusal, not a mutation",RecoveryAccess.ServiceStopRefused(new InvalidOperationException("denied",new System.ComponentModel.Win32Exception(5))));
        Check("SCM state refusal before stop is safely distinguishable",RecoveryAccess.ServiceStopRefused(new System.ComponentModel.Win32Exception(1061))&&RecoveryAccess.ServiceStopRefused(new System.ComponentModel.Win32Exception(1062)));
        Check("Stop timeout or unknown failure cannot be silently skipped",!RecoveryAccess.ServiceStopRefused(new TimeoutException())&&!RecoveryAccess.ServiceStopRefused(new IOException()));
        Check("Defender core and credential infrastructure are preserved",new[]{"MDCoreSvc","VaultSvc","wlidsvc","KeyIso","NgcSvc","NgcCtnrSvc"}.All(ExtremePolicy.IsCoreService));
        Check("Task-folder creation handles mapped FileNotFoundException",RecoveryAccess.MissingTaskObject(new FileNotFoundException()));
        Check("Task-folder creation handles native missing-folder HRESULT",RecoveryAccess.MissingTaskObject(new System.Runtime.InteropServices.COMException("missing",unchecked((int)0x80070002))));
        Check("Task-folder creation never treats access denial as absence",!RecoveryAccess.MissingTaskObject(new UnauthorizedAccessException())&&!RecoveryAccess.MissingTaskObject(new System.Runtime.InteropServices.COMException("denied",unchecked((int)0x80070005))));
        Check("Recovery tasks accept explicit SYSTEM and administrators ownership/access",RecoveryAccess.TrustedTaskDescriptor("O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)"));
        Check("Recovery tasks reject null discretionary ACL",!RecoveryAccess.TrustedTaskDescriptor("O:BAG:BAD:NO_ACCESS_CONTROL"));
        Check("Recovery tasks reject a standard-user access grant",!RecoveryAccess.TrustedTaskDescriptor("O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;BU)"));
        Check("Recovery tasks reject denial of SYSTEM recovery access",!RecoveryAccess.TrustedTaskDescriptor("O:BAG:BAD:P(D;;FA;;;SY)(A;;FA;;;SY)(A;;FA;;;BA)"));
        Check("Recovery tasks require actual SYSTEM full access",!RecoveryAccess.TrustedTaskDescriptor("O:BAG:BAD:P(A;;FR;;;SY)(A;;FA;;;BA)"));
        Check("Recovery tasks reject missing or untrusted ownership",!RecoveryAccess.TrustedTaskDescriptor("O:BUG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)")&&!RecoveryAccess.TrustedTaskDescriptor("D:P(A;;FA;;;SY)(A;;FA;;;BA)"));
    }
    static void ContentionTests(string directory) {
        var session=Session();var power=Power();session.Changes.Add(power);var store=Store(directory,"contention",session);store.LockTimeoutMilliseconds=80;
        var backend=new Backend {Store=store};backend.Seed(power);var engine=new ExtremeEngine(store,backend);engine.Activate();engine.Apply(power.Id);
        using(store.Lock()) {Check("A real exclusive journal lock keeps the guard polling instead of terminating",engine.Poll(RecoveryScope.InteractiveUser)==RecoveryPoll.Busy&&backend.RestoreCount==0);}
        backend.Owner=false;Check("Guard resumes verified recovery after the competing lock is released",engine.Poll(RecoveryScope.InteractiveUser)==RecoveryPoll.Complete&&backend.Values["PowerScheme:ActiveScheme"]==Balanced);
        var broken=new JournalStore(Path.Combine(directory,"unavailable.xml"),(path,mode)=>{throw new IOException("Injected unavailable storage");});var brokenEngine=new ExtremeEngine(broken,new Backend());bool raised=false;
        try{brokenEngine.Poll(RecoveryScope.System);}catch(IOException error){raised=!(error is JournalBusyException);}Check("Storage failures are not disguised as ordinary lock contention",raised);
    }
    static int OwnerFixture(string directory) {
        var session=Session();var power=Power();session.Changes.Add(power);var store=new JournalStore(Path.Combine(directory,"journal.xml"));store.Create(session);File.WriteAllText(Path.Combine(directory,"resource.txt"),Balanced);File.WriteAllText(Path.Combine(directory,"owner.ready"),"ready");
        var watch=Stopwatch.StartNew();while(!File.Exists(Path.Combine(directory,"guard.ready"))){if(watch.ElapsedMilliseconds>10000)return 4;Thread.Sleep(50);}
        Thread.Sleep(300);var backend=new Backend {Store=store,FileRoot=directory,CrashAfterMutation=true};var engine=new ExtremeEngine(store,backend);engine.Activate();engine.Apply(power.Id);return 5;
    }
    static int GuardFixture(string directory) {
        var store=new JournalStore(Path.Combine(directory,"journal.xml"));ModeSession session;
        using(store.Lock()){session=store.Load();using(var self=Process.GetCurrentProcess()){session.GuardPid=self.Id;session.GuardCreation=self.StartTime.ToUniversalTime().ToFileTimeUtc();}store.Save(session);}
        File.WriteAllText(Path.Combine(directory,"guard.ready"),"ready");var backend=new Backend {Store=store,FileRoot=directory};var engine=new ExtremeEngine(store,backend);var watch=Stopwatch.StartNew();
        while(watch.ElapsedMilliseconds<15000){if(engine.ShouldRecover()){bool ok=engine.Recover(RecoveryScope.InteractiveUser);File.WriteAllText(Path.Combine(directory,"guard.result"),ok?"restored":"failed");return ok?0:6;}Thread.Sleep(50);}return 7;
    }
    static Process Fixture(string mode,string directory) {return Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName,mode+" \""+directory+"\"") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true});}
    static void CrashTest(string directory) {
        string root=Path.Combine(directory,"crash-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        using(var owner=Fixture("--owner-fixture",root)) {
            var wait=Stopwatch.StartNew();while(!File.Exists(Path.Combine(root,"owner.ready"))&&wait.ElapsedMilliseconds<8000)Thread.Sleep(50);
            if(!File.Exists(Path.Combine(root,"owner.ready"))){Check("Crash fixture starts",false);return;}
            using(var guard=Fixture("--guard-fixture",root)) {
                bool ownerExited=owner.WaitForExit(12000);bool guardExited=guard.WaitForExit(18000);
                Check("Dedicated owner abruptly exits independently of guard",ownerExited&&owner.ExitCode!=0&&owner.Id!=guard.Id);
                Check("Independent guard restores file-backed state after abrupt owner death",guardExited&&guard.ExitCode==0&&File.ReadAllText(Path.Combine(root,"resource.txt"))==Balanced);
                Check("Crash recovery journal reaches verified Restored",new JournalStore(Path.Combine(root,"journal.xml")).Load().Phase==ModePhase.Restored);
            }
        }
    }
}
