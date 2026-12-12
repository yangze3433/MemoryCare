using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MemoryCare.Extreme {
    public sealed class ProcessRecord {
        public int Pid,ParentPid,Session;
        public long Creation;
        public string Name="",Image="",Sid="";
        public bool Verified,Critical,Protected,ServiceHost;
    }
    public sealed class ServiceRecord {
        public string Name="",DisplayName="",Image="",InspectionError="",DependencySource="";
        public int Pid;
        public bool Running,CanStop,DependenciesKnown,PerUser,SystemManaged;
        public readonly List<string> Dependencies=new List<string>();
    }
    public sealed class ExtremeOptions {
        public string UserSid="";
        public int Session,OwnerPid,GuardPid;
        public bool CloseExplorer,ForceApplications,StopOptionalServices=true;
        public readonly HashSet<string> WhiteImages=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> WhiteServices=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> ApprovedServices=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public ExtremeOptions Copy() {var copy=new ExtremeOptions {UserSid=UserSid,Session=Session,OwnerPid=OwnerPid,GuardPid=GuardPid,CloseExplorer=CloseExplorer,ForceApplications=ForceApplications,StopOptionalServices=StopOptionalServices};foreach(string image in WhiteImages)copy.WhiteImages.Add(image);foreach(string service in WhiteServices)copy.WhiteServices.Add(service);foreach(string service in ApprovedServices)copy.ApprovedServices.Add(service);return copy;}
    }
    public static class ExtremePolicy {
        static readonly string ShellImage=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        public static bool IsSystemExplorer(ProcessRecord process) {
            return process.Verified && string.Equals(process.Image,ShellImage,StringComparison.OrdinalIgnoreCase)
                && process.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase);
        }
        public static bool SameServiceImage(string expected,string current,bool allowLegacy) {return string.IsNullOrEmpty(expected)?allowLegacy:!string.IsNullOrEmpty(current)&&Path.IsPathRooted(expected)&&expected.Equals(current,StringComparison.OrdinalIgnoreCase);}
        public sealed class DefaultGroup {
            public string Title,Description;
            public string[] Processes,Services;
        }
        // The catalog is read-only. These representative entries are enforced by
        // the same process/service policy used at execution time, even when the
        // user's optional whitelist is empty or removed.
        public static DefaultGroup[] DefaultWhitelist() {return new[]{
            new DefaultGroup {Title="系统基础运行",Description="登录、会话、系统调度与核心服务",Processes=new[]{"System","smss.exe","csrss.exe","wininit.exe","winlogon.exe","services.exe","lsass.exe","dwm.exe"},Services=new[]{"RpcSs","RpcEptMapper","DcomLaunch","EventLog","Power","PlugPlay","ProfSvc"}},
            new DefaultGroup {Title="网络与当前连接",Description="有线 / 无线网络、DNS、代理与当前连接组件",Processes=new[]{"suservice.exe","8021x.exe","clash-verge.exe","mihomo.exe","anydesk.exe"},Services=new[]{"Dhcp","Dnscache","Nsi","WlanSvc","Wcmsvc","RasMan","BFE"}},
            new DefaultGroup {Title="声音与外设",Description="声音、键鼠及已识别的音频 / 外设组件",Processes=new[]{"audiodg.exe"},Services=new[]{"Audiosrv","AudioEndpointBuilder","MMCSS","hidserv","PlugPlay"}},
            new DefaultGroup {Title="输入法（始终保留）",Description="中文输入、候选词窗口、输入服务及其子进程",Processes=InputProcesses.OrderBy(name=>name).ToArray(),Services=new[]{"TextInputManagementService","TabletInputService"}},
            new DefaultGroup {Title="系统安全",Description="防火墙、系统防护、凭据和已识别的安全软件",Processes=new[]{"MsMpEng.exe","SecurityHealthService.exe","avp.exe","hipsdaemon.exe"},Services=new[]{"WinDefend","WdNisSvc","MpsSvc","SecurityHealthService","CryptSvc","KeyIso"}},
            new DefaultGroup {Title="退出与故障恢复",Description="工具自身、独立守护以及启动 / 登录恢复所需组件",Processes=new[]{"MemoryCare.exe","MemoryCare.Recovery.exe"},Services=new[]{"Schedule","Winmgmt","Appinfo","UserManager","LSM"}}
        };}
        public static bool IsDefaultProtectedProcess(string name,string image) {return CoreProcesses.Contains(name)||InputProcesses.Contains(name)||NetworkProcesses.Contains(name)||IsSecurityOrConnectionProcess(name)||HasProtectedRole(name,image);}
        // These components often have no SCM dependency on the app/game using them.
        // A match only retains work; it never grants permission to terminate a process.
        public static bool HasProtectedRole(string name,string image) {
            string identity=(name??"")+" "+(image??"");
            return new[]{"fxsound","voicemeeter","vb-audio","steelseries","nahimic","a-volute","dolby","realtek","c-media","lghub","logitech","razer","vgn vhub","vgnhub","todesk","rustdesk","teamviewer","parsec","sunshine","moonlight","wireguard","openvpn","tailscale","zerotier","netbird","nordvpn","protonvpn","surfshark","easyanticheat","battleye","beservice","vanguard","faceit","equ8","xigncode","nprotect","gameguard","anticheatexpert"}.Any(token=>identity.IndexOf(token,StringComparison.OrdinalIgnoreCase)>=0)
                ||new[]{"vgc","vgc.exe","vgtray.exe","ACE-BASE","ACE-Service"}.Contains(name,StringComparer.OrdinalIgnoreCase);
        }
        public static bool OptionalSystemService(string name) {return new[]{"DiagTrack","SysMain","WSearch","Themes","TrkWks"}.Contains(name,StringComparer.OrdinalIgnoreCase);}
        public static bool NormalManagedIdle(string name,bool systemImage,bool acknowledged,bool stopped,uint exitCode,uint serviceExit,string startMode) {
            return new[]{"WdiSystemHost","WdiServiceHost","DoSvc"}.Contains(name,StringComparer.OrdinalIgnoreCase)&&systemImage&&acknowledged&&stopped&&exitCode==0&&serviceExit==0&&(startMode=="Auto"||startMode=="Manual");
        }
        public static bool PerUserTemplate(string instance,out string template) {
            template="";int split=instance.LastIndexOf('_');if(split<=0||split==instance.Length-1)return false;
            string suffix=instance.Substring(split+1);if(suffix.Length>16||!suffix.All(Uri.IsHexDigit))return false;
            template=instance.Substring(0,split);return true;
        }
        public static bool ExpiredPerUserInstance(string instance,int templateType,long createdUtc,long bootUtc,bool missing) {
            string template;return missing&&createdUtc>0&&bootUtc>createdUtc&&(templateType&64)!=0&&(templateType&128)==0&&PerUserTemplate(instance,out template);
        }
        public static bool SimpleRegistryDependencies(object serviceValue,object groupValue,out string[] dependencies) {
            dependencies=new string[0];
            if((serviceValue!=null&&!(serviceValue is string[]))||(groupValue!=null&&!(groupValue is string[])))return false;
            if(groupValue!=null&&((string[])groupValue).Length!=0)return false; // Groups require SCM expansion.
            var names=(string[])serviceValue??new string[0];if(names.Length>256)return false;
            if(names.Any(name=>string.IsNullOrWhiteSpace(name)||name.Length>256||name[0]=='+'||name.Any(c=>char.IsControl(c)||c=='\\'||c=='/')))return false;
            dependencies=names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();return true;
        }
        static readonly HashSet<string> InputProcesses=new HashSet<string>(new[]{"ctfmon.exe","TextInputHost.exe","tabtip.exe","ChsIME.exe"},StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> CoreProcesses=new HashSet<string>(("system;registry;system idle process;smss.exe;csrss.exe;wininit.exe;winlogon.exe;services.exe;lsass.exe;svchost.exe;dwm.exe;audiodg.exe;fontdrvhost.exe;sihost.exe;ctfmon.exe;textinputhost.exe;tabtip.exe;chsime.exe;wudfhost.exe;securityhealthservice.exe;securityhealthsystray.exe;msmpeng.exe;memorycare.exe;memorycare.recovery.exe").Split(';'),StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> NetworkProcesses=new HashSet<string>(("suservice.exe;8021x.exe;clash-verge.exe;clash verge.exe;clash-verge-service.exe;clash-core-service.exe;clash.exe;clash-meta.exe;mihomo.exe;networktunnel_proxy.exe;rvcontrolsvc.exe;leigod.exe;leishensdk.exe;leigod_launcher.exe;firefly.exe;fireflycore.exe;fireflyhelperservice.exe;anydesk.exe").Split(';'),StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> CoreServices=new HashSet<string>(("RpcSs;RpcEptMapper;DcomLaunch;EventLog;Power;PlugPlay;SamSs;LSM;ProfSvc;UserManager;BrokerInfrastructure;CoreMessagingRegistrar;StateRepository;SystemEventsBroker;Winmgmt;Schedule;Appinfo;Audiosrv;AudioEndpointBuilder;MMCSS;hidserv;TextInputManagementService;TabletInputService;Dhcp;Dnscache;Nsi;Wcmsvc;WlanSvc;NlaSvc;netprofm;Netman;Netlogon;LanmanWorkstation;LanmanServer;WinHttpAutoProxySvc;iphlpsvc;IKEEXT;PolicyAgent;RasMan;SstpSvc;WwanSvc;RmSvc;EapHost;lmhosts;NcbService;BFE;MpsSvc;WinDefend;WdNisSvc;wscsvc;SecurityHealthService;Sense;SgrmBroker;StorSvc;BthServ;BthAvctpSvc;BthHFSrv;BTAGService;AvctpSvc;RJSuService;clash_verge_service;RvControlSvc;fireflyHelperService;AnyDesk").Split(';'),StringComparer.OrdinalIgnoreCase);
        public static bool IsCoreService(string name) {
            if(new[]{"MDCoreSvc","VaultSvc","wlidsvc","KeyIso","NgcSvc","NgcCtnrSvc"}.Contains(name,StringComparer.OrdinalIgnoreCase))return true;
            if(CoreServices.Contains(name))return true;
            if(new[]{"gpsvc","DispBrokerDesktopSvc","FontCache","TimeBrokerSvc","TokenBroker","LicenseManager","AppXSvc","ClipSVC","InstallService","W32Time","QWAVE","TermService","SessionEnv","UmRdpService","AgentSpeedTraffic","NetSetupSvc","CryptSvc","seclogon","camsvc","vmms","vmcompute","hns","HvHost","SharedAccess","WinNAT"}.Contains(name,StringComparer.OrdinalIgnoreCase))return true;
            string lower=name.ToLowerInvariant();
            return new[]{"vmic","bluetoothuserservice_","webthreatdef","wdnissvc","defender","huorong","hips","avast","avp","eset","sophos","crowdstrike","forti","wireguard","openvpn","tailscale","zerotier"}.Any(x=>lower.StartsWith(x));
        }
        public static HashSet<int> WhiteProcessClosure(IEnumerable<ProcessRecord> records,ExtremeOptions options,IEnumerable<int> protectedRoots=null) {
            var all=records.ToArray();var kept=new HashSet<int>(all.Where(p=>p.Pid==options.OwnerPid||p.Pid==options.GuardPid||options.WhiteImages.Contains(p.Image)||InputProcesses.Contains(p.Name)||NetworkProcesses.Contains(p.Name)||IsSecurityOrConnectionProcess(p.Name)||HasProtectedRole(p.Name,p.Image)).Select(p=>p.Pid));
            if(protectedRoots!=null)kept.UnionWith(protectedRoots);
            // Explorer is a general desktop launcher, not an application subprocess boundary.
            var launchers=new HashSet<int>(all.Where(p=>p.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)).Select(p=>p.Pid));
            bool added;do {added=false;foreach(var p in all)if(kept.Contains(p.ParentPid)&&!launchers.Contains(p.ParentPid)&&kept.Add(p.Pid))added=true;}while(added);
            return kept;
        }
        static bool IsSecurityOrConnectionProcess(string name) {
            return new[]{"avp.exe","avpui.exe","safebox.exe","hipsdaemon.exe","hipstray.exe","huorong.exe","sysdiag.exe","wrsa.exe","ekrn.exe","egui.exe","eguiProxy.exe","nortonsecurity.exe","avastui.exe","avgui.exe","rvrvpngui.exe","agentspeed.exe","agentspeedtraffichelper.exe"}.Contains(name,StringComparer.OrdinalIgnoreCase);
        }
        public static string ProcessKeepReason(ProcessRecord process,ExtremeOptions options,ISet<int> whiteClosure) {
            if(!process.Verified||process.Pid<=4||process.Critical||process.Protected)return "关键、受保护或身份无法核实";
            if(process.Session!=options.Session||!process.Sid.Equals(options.UserSid,StringComparison.OrdinalIgnoreCase))return "其他会话或系统账户";
            if(process.ServiceHost)return "服务进程由服务控制器处理，不直接强杀";
            if(InputProcesses.Contains(process.Name))return "输入法默认保护，保持中文输入可用";
            if(CoreProcesses.Contains(process.Name))return "系统、显示、输入或恢复组件";
            if(whiteClosure.Contains(process.Pid))return "白名单、网络、音频、输入、安全组件或其子进程";
            if(process.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)) {
                if(!IsSystemExplorer(process))return "路径与系统资源管理器不符，保留";
                return options.CloseExplorer?null:"保留桌面资源管理器";
            }
            if(string.IsNullOrEmpty(process.Image)||!Path.IsPathRooted(process.Image))return "程序路径无法核实";
            string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\')+"\\";
            if(process.Image.StartsWith(windows,StringComparison.OrdinalIgnoreCase))return "未验证可关闭的 Windows 组件";
            return null;
        }
        public static List<ServiceRecord> StopOrder(IEnumerable<ServiceRecord> records,ExtremeOptions options,out Dictionary<string,string> protectedReasons) {
            var all=records.ToDictionary(s=>s.Name,StringComparer.OrdinalIgnoreCase);var kept=new HashSet<string>(StringComparer.OrdinalIgnoreCase);protectedReasons=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var service in all.Values)if(service.PerUser||(service.SystemManaged&&!OptionalSystemService(service.Name))||IsCoreService(service.Name)||HasProtectedRole(service.Name,service.Image)||options.WhiteServices.Contains(service.Name)||options.WhiteImages.Contains(service.Image)||(!OptionalSystemService(service.Name)&&!options.ApprovedServices.Contains(service.Name))||!service.DependenciesKnown||!service.CanStop) {
                kept.Add(service.Name);protectedReasons[service.Name]=service.PerUser?"用户会话或无法核实的组件，保持运行":service.SystemManaged&&!OptionalSystemService(service.Name)?"系统管理的服务，保持运行":options.WhiteServices.Contains(service.Name)||options.WhiteImages.Contains(service.Image)?"服务或应用白名单":IsCoreService(service.Name)||HasProtectedRole(service.Name,service.Image)?"系统、网络、声音、输入或安全组件":!OptionalSystemService(service.Name)&&!options.ApprovedServices.Contains(service.Name)?"第三方用途未确认，默认保留；可逐项允许临时停止":"依赖不可核实或不支持停止";
            }
            // A preserved but uninspectable running service could depend on any candidate.
            if(all.Values.Any(s=>s.Running&&!s.DependenciesKnown)) {foreach(var service in all.Values)protectedReasons[service.Name]="存在依赖无法核实的运行服务，本次不停止服务";return new List<ServiceRecord>();}
            var queue=new Queue<string>(kept);while(queue.Count>0) {string key=queue.Dequeue();ServiceRecord service;if(!all.TryGetValue(key,out service))continue;foreach(string dependency in service.Dependencies)if(kept.Add(dependency)){protectedReasons[dependency]="被保留服务依赖";queue.Enqueue(dependency);}}
            var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var active=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var ordered=new List<ServiceRecord>();
            Action<ServiceRecord> visit=null;visit=service=>{if(visited.Contains(service.Name))return;if(!active.Add(service.Name))throw new InvalidDataException("服务依赖存在循环，拒绝自动停止。");foreach(var dependency in service.Dependencies){ServiceRecord child;if(all.TryGetValue(dependency,out child))visit(child);}active.Remove(service.Name);visited.Add(service.Name);if(options.StopOptionalServices&&service.Running&&service.CanStop&&!kept.Contains(service.Name))ordered.Add(service);};
            foreach(var service in all.Values)visit(service);ordered.Reverse();return ordered;
        }
    }
}
