using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace MemoryCare.Extreme {
    public sealed class ExtremePreferences {
        public bool CloseExplorer=true,ForceApplications,StopOptionalServices=true;
        public readonly HashSet<string> WhiteImages=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> WhiteServices=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> ApprovedServices=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public ExtremePreferences Copy() {var copy=new ExtremePreferences {CloseExplorer=CloseExplorer,ForceApplications=ForceApplications,StopOptionalServices=StopOptionalServices};foreach(string path in WhiteImages)copy.WhiteImages.Add(path);foreach(string service in WhiteServices)copy.WhiteServices.Add(service);foreach(string service in ApprovedServices)copy.ApprovedServices.Add(service);return copy;}
        public static ExtremePreferences Load(string path) {
            var value=new ExtremePreferences();if(!File.Exists(path))return value;
            using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)) {
            if(input.Length>256*1024)throw new InvalidDataException("极限模式白名单过大。");
            using(var reader=XmlReader.Create(input,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=256*1024})) {
                var root=XDocument.Load(reader).Root;if(root==null||root.Name!="ExtremePreferences"||(string)root.Attribute("version")!="1")throw new InvalidDataException("极限模式设置无效。");
                value.CloseExplorer=(bool?)root.Attribute("closeExplorer")??true;value.ForceApplications=(bool?)root.Attribute("forceApplications")??false;value.StopOptionalServices=(bool?)root.Attribute("stopServices")??true;
                foreach(var item in root.Elements("Application")){string exe=(string)item;if(!Path.IsPathRooted(exe)||exe.StartsWith(@"\\")||!exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("白名单应用必须使用本地 EXE 完整路径。");value.WhiteImages.Add(Path.GetFullPath(exe));}
                foreach(var item in root.Elements("Service")){string name=(string)item;if(string.IsNullOrWhiteSpace(name)||name.Length>256||name.IndexOfAny(new[]{'\\','/','\0','\r','\n'})>=0)throw new InvalidDataException("服务白名单格式无效。");value.WhiteServices.Add(name);}
                foreach(var item in root.Elements("ApprovedService")){string name=(string)item;if(string.IsNullOrWhiteSpace(name)||name.Length>256||name.IndexOfAny(new[]{'\\','/','\0','\r','\n'})>=0)throw new InvalidDataException("服务允许名单格式无效。");value.ApprovedServices.Add(name);}
            }
            }
            return value;
        }
        public void Save(string path) {
            var root=new XElement("ExtremePreferences",new XAttribute("version","1"),new XAttribute("closeExplorer",CloseExplorer),new XAttribute("forceApplications",ForceApplications),new XAttribute("stopServices",StopOptionalServices),WhiteImages.OrderBy(x=>x).Select(x=>new XElement("Application",x)),WhiteServices.OrderBy(x=>x).Select(x=>new XElement("Service",x)),ApprovedServices.OrderBy(x=>x).Select(x=>new XElement("ApprovedService",x)));
            string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var buffer=new MemoryStream()){
                    new XDocument(root).Save(buffer);if(buffer.Length>256*1024)throw new InvalidDataException("自选设置超过 256 KB，原设置未更改。");
                    using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)){buffer.Position=0;buffer.CopyTo(output);output.Flush(true);}
                }
                Load(temporary);if(File.Exists(path))File.Replace(temporary,path,null);else File.Move(temporary,path);
            }finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
        public ExtremeOptions Options() {var options=new ExtremeOptions {UserSid=ExtremeWindows.CurrentSid,Session=Process.GetCurrentProcess().SessionId,OwnerPid=Process.GetCurrentProcess().Id,CloseExplorer=CloseExplorer,ForceApplications=ForceApplications,StopOptionalServices=StopOptionalServices};foreach(var image in WhiteImages)options.WhiteImages.Add(image);foreach(var service in WhiteServices)options.WhiteServices.Add(service);foreach(var service in ApprovedServices)options.ApprovedServices.Add(service);return options;}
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
            bool closeDesktop=Processes.Any(p=>p.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)&&KeepProcesses[p.Pid]==null);
            if(closeDesktop)Session.Changes.Add(new Change {Kind=ChangeKind.ShellRestartPolicy,Key="AutoRestartShell",Original=ExtremeWindows.ShellRestartPolicy(),Desired="0"});
            foreach(var service in ServicesToStop)Session.Changes.Add(new Change {Kind=ChangeKind.StopService,Key=service.Name,Original="Running",Desired="Stopped",ExpectedImage=service.Image});
            foreach(var process in Processes.Where(p=>KeepProcesses[p.Pid]==null&&!p.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)).OrderByDescending(p=>p.Creation))Session.Changes.Add(new Change {Kind=ChangeKind.CloseApplication,Key=process.Pid.ToString(),Original="Running",Desired="Closed",ProcessCreation=process.Creation,ExpectedImage=process.Image});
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
