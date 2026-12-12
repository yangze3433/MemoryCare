using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Xml.Linq;

namespace MemoryCare.Extreme {
    public sealed partial class ExtremePreferences {
        public ExtremeOptions Options() {var options=new ExtremeOptions {UserSid=ExtremeWindows.CurrentSid,Session=Process.GetCurrentProcess().SessionId,OwnerPid=Process.GetCurrentProcess().Id,CloseExplorer=CloseExplorer,ForceApplications=ForceApplications,StopOptionalServices=StopOptionalServices};options.WhiteImages.UnionWith(ResolvedImages());foreach(var service in WhiteServices)options.WhiteServices.Add(service);foreach(var service in ApprovedServices)options.ApprovedServices.Add(service);return options;}
    }
    public sealed class ExtremePlan {
        public readonly List<ProcessRecord> Processes;
        public readonly List<ServiceRecord> Services;
        public readonly Dictionary<int,string> KeepProcesses=new Dictionary<int,string>();
        public readonly Dictionary<string,string> KeepServices;
        public readonly List<ServiceRecord> ServicesToStop;
        public readonly ModeSession Session;
        public readonly ExtremeOptions Options;
        public readonly string BlockingReason;
        public ExtremePlan(ExtremeOptions options) {
            Options=options;Services=ExtremeWindows.Services();Processes=ExtremeWindows.Processes(Services);var closure=ExtremePolicy.WhiteProcessClosure(Processes,options);
            var installing=Processes.FirstOrDefault(p=>new[]{"TiWorker.exe","TrustedInstaller.exe","msiexec.exe","SetupHost.exe","WindowsUpdateBox.exe"}.Contains(p.Name,StringComparer.OrdinalIgnoreCase));BlockingReason=installing==null?null:"检测到安装或系统维护进程 "+installing.Name+"，暂不允许进入极限模式";
            foreach(var service in Services)if(options.WhiteImages.Contains(service.Image)||closure.Contains(service.Pid))options.WhiteServices.Add(service.Name);
            foreach(var process in Processes)KeepProcesses[process.Pid]=ExtremePolicy.ProcessKeepReason(process,options,closure);
            Dictionary<string,string> reasons;ServicesToStop=ExtremePolicy.StopOrder(Services,options,out reasons);KeepServices=reasons;
            using(var self=Process.GetCurrentProcess())Session=new ModeSession {UserSid=options.UserSid,OwnerPid=self.Id,OwnerCreation=ExtremeWindows.Creation(self.Id),OwnerImage=self.MainModule.FileName,SessionId=options.Session};
            Session.Changes.Add(new Change {Kind=ChangeKind.PowerScheme,Key="ActiveScheme",Original=ExtremeWindows.ActivePowerScheme(),Desired=ExtremeWindows.HighPerformance});
            bool closeDesktop=Processes.Any(p=>ExtremePolicy.IsSystemExplorer(p)&&KeepProcesses[p.Pid]==null);
            foreach(var service in ServicesToStop)Session.Changes.Add(new Change {Kind=ChangeKind.StopService,Key=service.Name,Original="Running",Desired="Stopped",ExpectedImage=service.Image});
            // Older application roots go first so their normal exit can release child
            // processes before those children incur separate close timeouts.
            foreach(var process in Processes.Where(p=>KeepProcesses[p.Pid]==null&&!p.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p.Creation))Session.Changes.Add(new Change {Kind=ChangeKind.CloseApplication,Key=process.Pid.ToString(),Original="Running",Desired="Closed",ProcessCreation=process.Creation,ExpectedImage=process.Image});
            if(closeDesktop)Session.Changes.Add(new Change {Kind=ChangeKind.ShellRestartPolicy,Key="AutoRestartShell",Original=ExtremeWindows.ShellRestartPolicy(),Desired="0"});
            if(closeDesktop)Session.Changes.Add(new Change {Kind=ChangeKind.CloseExplorer,Key="Explorer",Original="Running",Desired="Stopped"});
        }
        public void Export(string path) {
            var root=new XElement("ExtremeReadOnlyPlan",new XAttribute("capturedUtc",DateTime.UtcNow.ToString("o")),new XAttribute("session",Options.Session),new XAttribute("operationsExecuted","false"),new XAttribute("eligibleForEntry",BlockingReason==null),new XAttribute("blockedReason",BlockingReason??""),
                new XElement("Processes",Processes.Select(p=>new XElement("Process",new XAttribute("pid",p.Pid),new XAttribute("parent",p.ParentPid),new XAttribute("name",p.Name),new XAttribute("image",p.Image),new XAttribute("verified",p.Verified),new XAttribute("keep",KeepProcesses[p.Pid]??"")))),
                new XElement("Services",Services.Select(s=>new XElement("Service",new XAttribute("name",s.Name),new XAttribute("display",s.DisplayName),new XAttribute("image",s.Image),new XAttribute("running",s.Running),new XAttribute("perUser",s.PerUser),new XAttribute("dependenciesKnown",s.DependenciesKnown),new XAttribute("dependencySource",s.DependencySource),new XAttribute("canStop",s.CanStop),new XAttribute("inspectionError",s.InspectionError),new XAttribute("keep",KeepServices.ContainsKey(s.Name)?KeepServices[s.Name]:""),s.Dependencies.Select(d=>new XElement("Dependency",d))))),
                new XElement("ProposedActions",Session.Changes.Select(c=>new XElement("Action",new XAttribute("kind",c.Kind),new XAttribute("key",c.Key),new XAttribute("image",c.ExpectedImage)))));
            new XDocument(root).Save(path);
        }
    }
}
