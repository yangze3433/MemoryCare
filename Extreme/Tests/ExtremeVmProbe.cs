using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using System.Security.Cryptography;
using MemoryCare.Extreme;

// This program performs real system changes ONLY inside an explicitly marked VM.
// Its output is evidence to inspect, never a substitute for executing the scenarios.
internal static class ExtremeVmProbe {
    static string Self {get {return typeof(ExtremeVmProbe).Assembly.Location;}}
    static string FileAt(string root,string name) {return Path.Combine(root,name);}
    static void Log(string root,string value) {File.AppendAllText(FileAt(root,"probe.log"),DateTime.UtcNow.ToString("o")+" "+value+Environment.NewLine);}
    static int Main(string[] args) {
        if(args.Length!=2){Console.WriteLine("Usage: ExtremeVmProbe <scenario> <local-result-directory>. Scenarios: manual, maintenance, crash, guard-loss, ui-close, ui-crash, ui-close-entering, explorer-busy, explorer-skipped-crash, reboot, verify-reboot, power-loss, verify-power-loss.");return 2;}
        if(!ExtremeVmGate.Allowed()||!ExtremeWindows.IsAdmin){Console.Error.WriteLine("Refused: marked isolated Windows VM and administrator token required.");return 3;}
        string originalScenario=args[0];bool release=originalScenario.StartsWith("ui-release-",StringComparison.Ordinal);
        if(release)args[0]="ui-"+originalScenario.Substring("ui-release-".Length);
        string root=Path.GetFullPath(args[1]);if(root.StartsWith(@"\\"))return 3;
        VmExplorerCopy explorerCopy=null;
        try {
            Directory.CreateDirectory(root);
            if(args[0]=="service-binding")return ServiceBinding(root);
            if(args[0]=="simple-click")return VmUiDriver.CheckSimple(root);
            if(args[0]=="test-mode")return VmUiDriver.CheckTestMode(root);
            if(args[0]=="fixture-close"){
                if(RecoverySetup.HasPending())throw new InvalidOperationException("Pending recovery; refused fixture update.");
                foreach(var app in ExtremeWindows.Processes(ExtremeWindows.Services()).Where(p=>p.Verified&&p.Session==Process.GetCurrentProcess().SessionId&&p.Sid==ExtremeWindows.CurrentSid&&!p.ServiceHost&&(p.Image.Equals(VmFixtureChecks.ClosedImage,StringComparison.OrdinalIgnoreCase)||p.Image.Equals(VmFixtureChecks.KeptImage,StringComparison.OrdinalIgnoreCase)))){
                    if(!ExtremeWindows.Alive(app.Pid,app.Creation))throw new InvalidOperationException("Fixture app identity changed.");
                    using(var process=Process.GetProcessById(app.Pid)){
                        var retainedHandle=process.Handle;
                        if(!process.CloseMainWindow()||!process.WaitForExit(15000)||process.ExitCode!=0)throw new InvalidOperationException("Fixture app failed normal close.");
                    }
                }
                return 0;
            }
            if(args[0]=="dismiss-copy-prompt"){new XDocument(VmExplorerCopy.DismissCancellationPrompt()).Save(FileAt(root,"window-inspection.xml"));return 0;}
            if(args[0]=="inspect-shell"){new XDocument(VmExplorerCopy.WindowSnapshot()).Save(FileAt(root,"window-inspection.xml"));return 0;}
            if(args[0]=="owner")return Owner(root);
            if(args[0]=="verify-reboot"||args[0]=="verify-power-loss")return Verify(root,true);
            if(!new[]{"manual","maintenance","crash","guard-loss","reboot","power-loss","ui-risk-exit","ui-window-close","ui-window-close-retry","ui-close","ui-close-retry","ui-crash","ui-close-entering","ui-minimize","explorer-busy","explorer-skipped-crash"}.Contains(args[0]))return 2;
            if(Directory.EnumerateFileSystemEntries(root).Any())throw new InvalidOperationException("Use a fresh result directory for each scenario.");
            string probeHash;using(var sha=SHA256.Create())using(var input=File.OpenRead(Self))probeHash=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","");
            var baseline=new XElement("Baseline",new XAttribute("scenario",originalScenario),new XAttribute("boot",BootTime()),new XAttribute("probeSha256",probeHash),
                ExtremeWindows.Services().Where(s=>s.Running&&ExtremePolicy.IsCoreService(s.Name)).Select(s=>new XElement("CoreService",new XAttribute("name",s.Name))));
            baseline.Add(VmFixtureChecks.Baseline(),VmFixtureChecks.Network(),VmResources.Capture("before"),VmExplorerCopy.WindowSnapshot());
            new XDocument(baseline).Save(FileAt(root,"baseline.xml"));
            if(!(bool)baseline.Element("Network").Attribute("dns")||!(bool)baseline.Element("Network").Attribute("https"))throw new InvalidOperationException("Guest baseline networking is unavailable; refused to claim network preservation coverage.");
            if(args[0]=="explorer-busy"||args[0]=="explorer-skipped-crash")explorerCopy=VmExplorerCopy.Start(root);
            using(var owner=args[0].StartsWith("ui-",StringComparison.Ordinal)?VmUiDriver.Start(root,args[0]=="ui-close-entering",release,args[0]=="ui-window-close"):Process.Start(new ProcessStartInfo(Self,"owner \""+root+"\""){UseShellExecute=false,CreateNoWindow=true})) {
                if(args[0]=="ui-close-entering")try{return VerifyEntryClose(root,owner,baseline);}finally{if(!owner.HasExited)owner.Kill();}
                var timer=Stopwatch.StartNew();
                while(!File.Exists(FileAt(root,"entered.xml"))&&!owner.HasExited&&timer.Elapsed<TimeSpan.FromMinutes(5))Thread.Sleep(250);
                if(!File.Exists(FileAt(root,"entered.xml")))throw new InvalidOperationException("Owner did not enter; inspect owner-error.txt and probe.log. Recovery remains enabled.");
                var ready=XDocument.Load(FileAt(root,"entered.xml")).Root;
                ModeSession enteredSession;var enteredStore=new JournalStore(RecoverySetup.JournalPath((string)ready.Attribute("id")),RecoverySetup.CreateSecureFile);using(enteredStore.Lock())enteredSession=enteredStore.Load();
                var during=During(baseline,enteredSession);if(explorerCopy!=null){var copy=explorerCopy.Observe();during.Add(copy);during.SetAttributeValue("passed",(bool)during.Attribute("passed")&&(bool)copy.Attribute("passed"));}new XDocument(during).Save(FileAt(root,"during-mode.xml"));
                if(!(bool)during.Attribute("passed")){File.WriteAllText(FileAt(root,"exit.request"),"failed during-mode verification; restore");if(args[0].StartsWith("ui-",StringComparison.Ordinal)&&!owner.HasExited)owner.Kill();return Verify(root,false);}
                if(args[0]=="maintenance") {
                    VmFixtureChecks.RestartTargets();
                    new XDocument(new XElement("ForcedFixtureRestarts",new XAttribute("utc",DateTime.UtcNow.ToString("o")),new XAttribute("workerRunning",true),new XAttribute("appObserved",true))).Save(FileAt(root,"restart-proof.xml"));
                    var maintenanceWait=Stopwatch.StartNew();bool maintained=false;
                    var journal=new JournalStore(RecoverySetup.JournalPath((string)ready.Attribute("id")),RecoverySetup.CreateSecureFile);
                    while(maintenanceWait.Elapsed<TimeSpan.FromSeconds(110)) {
                        ModeSession snapshot;using(journal.Lock())snapshot=journal.Load();if(snapshot.Phase!=ModePhase.Active)break;
                        bool recorded=snapshot.Changes.Count(c=>c.Kind==ChangeKind.StopService&&c.Key==VmFixtureChecks.Worker&&c.State==ChangeState.Applied)>=2&&snapshot.Changes.Count(c=>c.Kind==ChangeKind.CloseApplication&&c.ExpectedImage.Equals(VmFixtureChecks.ClosedImage,StringComparison.OrdinalIgnoreCase)&&c.State==ChangeState.Applied)>=2;
                        if(recorded&&(bool)VmFixtureChecks.Observe(baseline,true,false).Attribute("passed")){maintained=true;break;}Thread.Sleep(2000);
                    }
                    new XDocument(new XElement("Maintenance",new XAttribute("passed",maintained),new XAttribute("seconds",maintenanceWait.Elapsed.TotalSeconds))).Save(FileAt(root,"maintenance.xml"));
                }
                if(args[0]=="reboot"||args[0]=="power-loss") {
                    Console.WriteLine(args[0]=="power-loss"?"Mode is active in the dedicated VM. Use the verified host-side virtual power-cycle operation, then verify-power-loss. This probe did not request a host or guest shutdown.":"Mode is active in the VM. Restart only the dedicated guest, sign in, then run verify-reboot. This probe did not request a reboot.");
                    // Keep the scheduler/controller process alive until guest shutdown.
                    // Returning would let a launcher job end before the actual reboot.
                    while(!owner.HasExited)Thread.Sleep(1000);
                    throw new InvalidOperationException("Boot-cycle test owner exited before the guest boot change was observed. Inspect recovery state; this is not a passed reboot test.");
                }
                string retryToken=null;
                if(args[0]=="ui-close-retry"||args[0]=="ui-window-close-retry"){
                    retryToken=Guid.NewGuid().ToString("N");
                    const string marker=@"C:\MemoryCareLab\worker-start-failure.request";
                    using(var output=new StreamWriter(new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None)))output.Write(retryToken);
                    new XDocument(new XElement("RetryRequest",new XAttribute("token",retryToken))).Save(FileAt(root,"restore-retry-request.xml"));
                }
                if(args[0]=="ui-risk-exit")VmUiDriver.RecoverFromRisk(owner,root);
                if(args[0]=="ui-minimize")VmUiDriver.CheckExitWindowAfterMinimize(owner,root);
                if(args[0]=="ui-window-close"||args[0]=="ui-window-close-retry")VmUiDriver.CloseModeWindow(owner,root);
                if(args[0]=="ui-risk-exit"||args[0]=="ui-close"||args[0]=="ui-close-retry"||args[0]=="ui-window-close"||args[0]=="ui-window-close-retry"||args[0]=="ui-minimize"){
                    if(!owner.CloseMainWindow()||!owner.WaitForExit(90000)){if(!owner.HasExited)owner.Kill();throw new InvalidOperationException("Real GUI close did not finish restoration and exit.");}
                    if(owner.ExitCode!=0)throw new InvalidOperationException("Real GUI close returned a failure exit code.");
                }
                else if(args[0]=="explorer-skipped-crash"){explorerCopy.InjectDesktopCrash();File.WriteAllText(FileAt(root,"exit.request"),"restore after injected shell failure");}
                else if(args[0]=="manual"||args[0]=="maintenance"||args[0]=="explorer-busy")File.WriteAllText(FileAt(root,"exit.request"),"exit");
                else {
                    if(args[0]=="guard-loss") {
                        int pid=(int)ready.Attribute("guardPid");long creation=(long)ready.Attribute("guardCreation");
                        if(!ExtremeWindows.Alive(pid,creation))throw new InvalidOperationException("Recorded guardian identity changed.");
                        using(var guard=Process.GetProcessById(pid))guard.Kill();
                    }
                    // Only the dedicated child created above is killed. No host/user process lookup.
                    owner.Kill();
                }
                int result=Verify(root,false);
                if(retryToken!=null){
                    ModeSession recovered;using(enteredStore.Lock())recovered=enteredStore.Load();
                    string proofPath=@"C:\MemoryCareLab\worker-start-failed-"+retryToken+".proof";
                    bool consumed=File.Exists(proofPath)&&File.ReadAllText(proofPath).Trim()==retryToken;
                    bool retried=recovered.Changes.Any(c=>c.Kind==ChangeKind.StopService&&c.Key==VmFixtureChecks.Worker&&c.Attempts>=2&&c.State==ChangeState.Restored);
                    var verified=XDocument.Load(FileAt(root,"verification.xml"));
                    verified.Root.Add(new XElement("RestoreRetry",new XAttribute("failureConsumed",consumed),new XAttribute("retried",retried),new XAttribute("guiCleanExit",owner.ExitCode==0)));
                    bool passed=(bool)verified.Root.Attribute("passed")&&consumed&&retried;
                    verified.Root.SetAttributeValue("passed",passed);verified.Save(FileAt(root,"verification.xml"));if(!passed)result=1;
                }
                if(explorerCopy!=null&&args[0]=="explorer-busy"){var completion=explorerCopy.Finish();var verified=XDocument.Load(FileAt(root,"verification.xml"));verified.Root.Add(completion);bool passed=(bool)verified.Root.Attribute("passed")&&(bool)completion.Attribute("passed");verified.Root.SetAttributeValue("passed",passed);verified.Save(FileAt(root,"verification.xml"));if(!passed)result=1;}
                return result;
            }
        }catch(Exception error){try{File.WriteAllText(FileAt(root,"exit.request"),"probe failure; restore");Log(root,error.ToString());}catch{}Console.Error.WriteLine(error.Message);return 1;}
        finally{if(explorerCopy!=null)explorerCopy.Dispose();}
    }
    static int ServiceBinding(string root) {
        if(Directory.EnumerateFileSystemEntries(root).Any()||RecoverySetup.HasPending())throw new InvalidOperationException("Service binding test needs a fresh directory and no pending recovery.");
        var before=ExtremeWindows.Services().Single(s=>s.Name==VmFixtureChecks.Worker);
        if(!before.Running||!before.Image.Equals(VmFixtureChecks.ClosedImage,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Expected running test fixture service only.");
        var options=new ExtremeOptions {Session=Process.GetCurrentProcess().SessionId,UserSid=ExtremeWindows.CurrentSid};options.ApprovedServices.Add(before.Name);
        var backend=new WindowsExtremeBackend(new ModeSession(),options,()=>false);
        var wrong=new Change {Kind=ChangeKind.StopService,Key=before.Name,ExpectedImage=VmFixtureChecks.KeptImage,Original="Running",Desired="Stopped"};
        var proof=new XElement("Verification",new XAttribute("scenario","service-binding"),new XAttribute("method","injected mismatched journal path; service configuration unchanged"));
        bool ok=true;
        Action<string,bool> check=(name,passed)=>{proof.Add(new XElement("Check",new XAttribute("name",name),new XAttribute("passed",passed)));ok&=passed;};
        check("Wrong executable path cannot authorize a stop",!backend.MatchesOriginal(wrong));
        bool applyRefused=false;try{backend.Apply(wrong);}catch(ChangeSkippedException){applyRefused=true;}check("Actual backend refuses apply before SCM mutation",applyRefused);
        bool restoreRefused=false;try{backend.Restore(wrong);}catch(InvalidOperationException e){restoreRefused=e.Message.Contains("路径");}check("Actual backend refuses restore for replacement executable",restoreRefused);
        check("Mismatched executable is never marked restored",!backend.IsRestored(wrong));
        wrong.ExpectedImage=before.Image;check("Original service image can still authorize its own action",backend.MatchesOriginal(wrong));
        var after=ExtremeWindows.Services().Single(s=>s.Name==before.Name);check("Original fixture remains running with unchanged image",after.Running&&after.Image.Equals(before.Image,StringComparison.OrdinalIgnoreCase));
        proof.SetAttributeValue("passed",ok);new XDocument(proof).Save(FileAt(root,"verification.xml"));return ok?0:1;
    }
    static int Owner(string root) {
        using(var runtime=new ExtremeRuntime()) {
            try {
                var preferences=new ExtremePreferences();preferences.ApprovedServices.Add(VmFixtureChecks.Worker);
                // Exact path protects both this owner and its controller, including subprocesses.
                preferences.WhiteImages.Add(Self);
                preferences.WhiteImages.Add(VmFixtureChecks.KeptImage);preferences.WhiteServices.Add(VmFixtureChecks.KeptService);
                string userWhite=Path.Combine(Path.GetDirectoryName(Self),"vm-test-whitelist.xml");
                if(File.Exists(userWhite)) {
                    var white=ExtremePreferences.Load(userWhite);
                    foreach(string image in white.WhiteImages)preferences.WhiteImages.Add(image);
                    foreach(string service in white.WhiteServices)preferences.WhiteServices.Add(service);
                }
                var plan=new ExtremePlan(preferences.Options());plan.Export(FileAt(root,"plan.xml"));
                runtime.Enter(plan,message=>Log(root,message));
                var store=new JournalStore(RecoverySetup.JournalPath(runtime.SessionId),RecoverySetup.CreateSecureFile);ModeSession session;
                using(store.Lock())session=store.Load();
                new XDocument(new XElement("Entered",new XAttribute("id",session.Id),new XAttribute("guardPid",session.GuardPid),new XAttribute("guardCreation",session.GuardCreation))).Save(FileAt(root,"entered.xml"));
                while(!File.Exists(FileAt(root,"exit.request")))Thread.Sleep(250);
                return runtime.Exit(message=>Log(root,message))?0:1;
            }catch(Exception error){File.WriteAllText(FileAt(root,"owner-error.txt"),error.ToString());return 1;}
        }
    }
    static string BootTime() {
        using(var query=new System.Management.ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))foreach(System.Management.ManagementObject os in query.Get())using(os)return Convert.ToString(os["LastBootUpTime"]);
        throw new InvalidOperationException("Cannot verify boot identity.");
    }
    static XElement CoreHealth(string name,bool running,ModeSession session,bool reboot=false) {
        bool requested=session.Changes.Any(c=>c.Kind==ChangeKind.StopService&&c.Key.Equals(name,StringComparison.OrdinalIgnoreCase)&&c.State!=ChangeState.Planned&&c.State!=ChangeState.Skipped);
        bool healthyIdle=false;string mode="",exit="";
        // These protected demand-start services may stop themselves after completing
        // their work. Still require a clean SCM exit, Manual configuration and no
        // stop request from this mode. Network/audio/security checks remain strict.
        if(!running&&new[]{"ClipSVC","AppXSvc","Appinfo","InstallService","LicenseManager","TimeBrokerSvc","TokenBroker","NetSetupSvc","seclogon","VaultSvc","wlidsvc"}.Contains(name,StringComparer.OrdinalIgnoreCase)) {
            using(var query=new System.Management.ManagementObjectSearcher("SELECT StartMode,State,ExitCode,ServiceSpecificExitCode FROM Win32_Service WHERE Name='"+name+"'"))foreach(System.Management.ManagementObject service in query.Get())using(service){
                mode=Convert.ToString(service["StartMode"]);exit=Convert.ToString(service["ExitCode"]);
                uint code=Convert.ToUInt32(service["ExitCode"]);
                healthyIdle=mode=="Manual"&&Convert.ToString(service["State"])=="Stopped"&&(code==0||(reboot&&code==1077))&&Convert.ToUInt32(service["ServiceSpecificExitCode"])==0;
            }
        }
        return new XElement("CoreService",new XAttribute("name",name),new XAttribute("running",running),new XAttribute("healthyDemandIdle",healthyIdle),new XAttribute("startMode",mode),new XAttribute("exitCode",exit),new XAttribute("modeRequestedStop",requested),new XAttribute("passed",!requested&&(running||healthyIdle)));
    }
    static XElement During(XElement baseline,ModeSession session) {
        var fixtures=VmFixtureChecks.Observe(baseline,true,false);var network=VmFixtureChecks.Network((string)baseline.Element("Network").Attribute("uri"));
        bool ok=(bool)fixtures.Attribute("passed")&&(bool)network.Attribute("dns")&&(bool)network.Attribute("https");
        bool busy=new[]{"explorer-busy","explorer-skipped-crash"}.Contains((string)baseline.Attribute("scenario"));
        bool desktop=ExtremeWindows.ExplorerRunning(Process.GetCurrentProcess().SessionId,ExtremeWindows.CurrentSid);ok&=busy?desktop:!desktop;
        if(busy)ok&=session.Changes.Any(c=>c.Kind==ChangeKind.CloseExplorer&&c.State==ChangeState.Skipped&&c.Error.Contains("资源管理器"));
        var root=new XElement("DuringMode",new XAttribute("desktopShellPresent",desktop),fixtures,network,VmResources.Capture("during"));var services=ExtremeWindows.Services();
        foreach(var core in baseline.Elements("CoreService")){string name=(string)core.Attribute("name");bool running=services.Any(s=>s.Name.Equals(name,StringComparison.OrdinalIgnoreCase)&&s.Running);var health=CoreHealth(name,running,session);root.Add(health);ok&=(bool)health.Attribute("passed");}
        root.SetAttributeValue("passed",ok);return root;
    }
    static int VerifyEntryClose(string root,Process owner,XElement baseline){
        var proof=XDocument.Load(FileAt(root,"entry-close-request.xml")).Root;
        bool exited=owner.WaitForExit(90000);
        var store=new JournalStore(RecoverySetup.JournalPath((string)proof.Attribute("id")),RecoverySetup.CreateSecureFile);ModeSession session;using(store.Lock())session=store.Load();
        bool clean=exited&&owner.ExitCode==0;
        bool ok=clean&&session.Phase==ModePhase.Restored&&session.OwnerPid==(int)proof.Attribute("ownerPid")&&session.OwnerCreation==(long)proof.Attribute("ownerCreation")&&(bool)proof.Attribute("closeRequestAccepted")&&(bool)proof.Attribute("powerChanged")&&(bool)proof.Attribute("entryNotComplete")&&(bool)proof.Attribute("desktopPresentAtRequest");
        var result=new XElement("Verification",new XAttribute("scenario","ui-close-entering"),new XAttribute("phase",session.Phase),new XAttribute("realGuiExited",exited),new XAttribute("cleanExit",clean),new XElement(proof));
        var backend=new WindowsExtremeBackend(session,new ExtremeOptions(),()=>false);
        foreach(var change in session.Changes.Where(c=>c.Reversible)){
            bool restored=false;string error="";try{restored=backend.IsRestored(change);}catch(Exception e){error=e.Message;}
            result.Add(new XElement("ActualState",new XAttribute("kind",change.Kind),new XAttribute("key",change.Key),new XAttribute("restored",restored),new XAttribute("error",error)));ok&=restored;
        }
        foreach(var kind in new[]{ChangeKind.PowerScheme,ChangeKind.StopService}){bool covered=session.Changes.Any(c=>c.Kind==kind&&c.State==ChangeState.Restored&&c.Attempts>0);result.Add(new XElement("Coverage",new XAttribute("kind",kind),new XAttribute("exercised",covered)));ok&=covered;}
        bool desktopNotAttempted=session.Changes.Any(c=>c.Kind==ChangeKind.CloseExplorer&&c.State==ChangeState.Skipped&&string.IsNullOrEmpty(c.Error));result.Add(new XElement("DesktopCloseNotAttempted",new XAttribute("passed",desktopNotAttempted)));ok&=desktopNotAttempted;
        var fixtures=VmFixtureChecks.ObserveInterrupted(baseline);var network=VmFixtureChecks.Network((string)baseline.Element("Network").Attribute("uri"));result.Add(fixtures,network);ok&=(bool)fixtures.Attribute("passed")&&(bool)network.Attribute("dns")&&(bool)network.Attribute("https");
        var services=ExtremeWindows.Services();foreach(var core in baseline.Elements("CoreService")){string name=(string)core.Attribute("name");var health=CoreHealth(name,services.Any(s=>s.Name.Equals(name,StringComparison.OrdinalIgnoreCase)&&s.Running),session);result.Add(health);ok&=(bool)health.Attribute("passed");}
        result.Add(VmResources.Capture("after-entry-cancel"));result.SetAttributeValue("passed",ok);new XDocument(result).Save(FileAt(root,"verification.xml"));return ok?0:1;
    }
    static int Verify(string root,bool reboot) {
        var baseline=XDocument.Load(FileAt(root,"baseline.xml")).Root;
        string scenario=(string)baseline.Attribute("scenario");
        if(reboot&&(!new[]{"reboot","power-loss"}.Contains(scenario)||(string)baseline.Attribute("boot")==BootTime()))throw new InvalidOperationException("A real guest boot change has not been observed.");
        string id=(string)XDocument.Load(FileAt(root,"entered.xml")).Root.Attribute("id");
        var store=new JournalStore(RecoverySetup.JournalPath(id),RecoverySetup.CreateSecureFile);ModeSession session=null;
        var timer=Stopwatch.StartNew();while(timer.Elapsed<TimeSpan.FromMinutes(4)) {
            using(store.Lock())session=store.Load();
            if(session.Phase==ModePhase.Restored)break;Thread.Sleep(1000);
        }
        var results=new XElement("Verification",new XAttribute("scenario",(string)baseline.Attribute("scenario")),new XAttribute("realRebootObserved",reboot),new XAttribute("phase",session.Phase));
        bool ok=session.Phase==ModePhase.Restored;
        if(scenario=="ui-minimize"){var visibility=XDocument.Load(FileAt(root,"gui-visibility.xml")).Root;results.Add(new XElement(visibility));ok&=(bool)visibility.Attribute("passed");}
        if(scenario=="power-loss"){
            var proof=XDocument.Load(FileAt(root,"host-power-cycle.xml")).Root;
            bool actual=proof!=null&&proof.Name=="PowerCycle"&&(string)proof.Attribute("vmId")=="559a74f1-4066-470f-9b93-dd7e2c7d074c"&&(string)proof.Attribute("method")=="HyperV-TurnOff"&&(string)proof.Attribute("sessionId")==id&&(string)proof.Attribute("baselineBoot")== (string)baseline.Attribute("boot")&&(string)proof.Attribute("phaseBeforeOff")=="Active"&&(bool?)proof.Attribute("offObserved")==true&&(bool?)proof.Attribute("startObserved")==true;
            results.SetAttributeValue("realVirtualPowerOffObserved",actual);results.Add(new XElement(proof));ok&=actual;
            var bootEvidence=new XElement("UncleanBootEvent",new XAttribute("kernelPower41Observed",false));
            try{
                DateTime boot=System.Management.ManagementDateTimeConverter.ToDateTime(BootTime()).ToUniversalTime();
                var query=new System.Diagnostics.Eventing.Reader.EventLogQuery("System",System.Diagnostics.Eventing.Reader.PathType.LogName,"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41]]"){ReverseDirection=true};
                using(var reader=new System.Diagnostics.Eventing.Reader.EventLogReader(query))for(int i=0;i<10;i++)using(var entry=reader.ReadEvent()){
                    if(entry==null)break;if(entry.TimeCreated.HasValue&&entry.TimeCreated.Value.ToUniversalTime()>=boot.AddSeconds(-10)){bootEvidence.SetAttributeValue("kernelPower41Observed",true);bootEvidence.SetAttributeValue("eventUtc",entry.TimeCreated.Value.ToUniversalTime().ToString("o"));break;}
                }
            }catch(Exception error){bootEvidence.SetAttributeValue("queryError",error.Message);}
            results.Add(bootEvidence);
        }
        var during=XDocument.Load(FileAt(root,"during-mode.xml")).Root;results.Add(new XElement(during));ok&=(bool)during.Attribute("passed");
        var fixtures=VmFixtureChecks.Observe(baseline,false,reboot);results.Add(fixtures);ok&=(bool)fixtures.Attribute("passed");
        var network=VmFixtureChecks.Network((string)baseline.Element("Network").Attribute("uri"));results.Add(network);ok&=(bool)network.Attribute("dns")&&(bool)network.Attribute("https");
        if((string)baseline.Attribute("scenario")=="maintenance"){var maintenance=XDocument.Load(FileAt(root,"maintenance.xml")).Root;results.Add(new XElement(maintenance));ok&=(bool)maintenance.Attribute("passed");}
        var backend=new WindowsExtremeBackend(session,new ExtremeOptions(),()=>false);
        foreach(var change in session.Changes.Where(c=>c.Reversible&&c.State!=ChangeState.Skipped)) {
            bool restored=false;string error="";try{restored=backend.IsRestored(change);}catch(Exception e){error=e.Message;}
            results.Add(new XElement("ActualState",new XAttribute("kind",change.Kind),new XAttribute("key",change.Key),new XAttribute("restored",restored),new XAttribute("error",error)));ok&=restored;
        }
        var services=ExtremeWindows.Services();
        foreach(var core in baseline.Elements("CoreService")) {
            string name=(string)core.Attribute("name");bool running=services.Any(s=>s.Name.Equals(name,StringComparison.OrdinalIgnoreCase)&&s.Running);
            string observedName=name,template;
            if(reboot&&!services.Any(s=>s.Name.Equals(name,StringComparison.OrdinalIgnoreCase))&&ExtremePolicy.PerUserTemplate(name,out template)) {
                var replacements=services.Where(s=>{string current;return s.PerUser&&ExtremePolicy.PerUserTemplate(s.Name,out current)&&current.Equals(template,StringComparison.OrdinalIgnoreCase);}).ToArray();
                if(replacements.Length==1){observedName=replacements[0].Name;running=replacements[0].Running;}
            }
            var health=CoreHealth(observedName,running,session,reboot);health.Name="PreservedCoreService";health.Add(new XAttribute("originalName",name));
            if(session.Changes.Any(c=>c.Kind==ChangeKind.StopService&&c.Key.Equals(name,StringComparison.OrdinalIgnoreCase)))health.SetAttributeValue("passed",false);
            results.Add(health);ok&=(bool)health.Attribute("passed");
        }
        // A green exit cannot hide an empty or purely simulated run.
        foreach(var kind in new[]{ChangeKind.PowerScheme,ChangeKind.StopService,ChangeKind.ShellRestartPolicy,ChangeKind.CloseExplorer}) {
            if(kind==ChangeKind.CloseExplorer&&scenario=="explorer-skipped-crash"){
                var fault=XDocument.Load(FileAt(root,"explorer-fault.xml")).Root;
                bool recovered=(bool)fault.Attribute("originalProcessExited")&&(bool)fault.Attribute("desktopMissing")&&(bool)fault.Attribute("sourceFilesPresent")&&session.Changes.Any(c=>c.Kind==kind&&c.State==ChangeState.Restored&&c.Attempts>0)&&ExtremeWindows.ExplorerRunning(Process.GetCurrentProcess().SessionId,ExtremeWindows.CurrentSid);
                results.Add(new XElement(fault),new XElement("RestoreSkippedDesktopAfterFault",new XAttribute("passed",recovered)));ok&=recovered;continue;
            }
            if(kind==ChangeKind.CloseExplorer&&(string)baseline.Attribute("scenario")=="explorer-busy"){
                bool kept=session.Changes.Any(c=>c.Kind==kind&&c.State==ChangeState.Skipped&&c.Error.Contains("资源管理器"))&&ExtremeWindows.ExplorerRunning(Process.GetCurrentProcess().SessionId,ExtremeWindows.CurrentSid);
                results.Add(new XElement("BusyExplorerProtection",new XAttribute("passed",kept)));ok&=kept;continue;
            }
            bool exercised=session.Changes.Any(c=>c.Kind==kind&&c.State==ChangeState.Restored&&c.Attempts>0);
            results.Add(new XElement("Coverage",new XAttribute("kind",kind),new XAttribute("exercised",exercised)));ok&=exercised;
        }
        results.Add(VmResources.Capture("after"));results.SetAttributeValue("passed",ok);new XDocument(results).Save(FileAt(root,"verification.xml"));
        Console.WriteLine(ok?"PASS: actual recorded system state restored; inspect verification.xml for scope.":"FAIL or incomplete coverage: inspect verification.xml; keep recovery entries installed until resolved.");return ok?0:1;
    }
}
