using System;
using System.Collections.Generic;
using System.Linq;

namespace MemoryCare.Extreme {
    public sealed class ExtremeMaintenance {
        readonly Dictionary<string,long> lastAttempt=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        const long Cooldown=30*TimeSpan.TicksPerSecond;
        public List<Change> Plan(ModeSession session,IEnumerable<ProcessRecord> processes,IEnumerable<ServiceRecord> services,ExtremeOptions options,long nowUtcTicks) {
            var result=new List<Change>();if(session.Phase!=ModePhase.Active||session.LoadedBackup)return result;
            var all=processes.ToArray();var serviceList=services.ToArray();var closure=ExtremePolicy.WhiteProcessClosure(all,options);
            var images=new HashSet<string>(session.Changes.Where(c=>c.Kind==ChangeKind.CloseApplication&&c.State==ChangeState.Applied).Select(c=>c.ExpectedImage),StringComparer.OrdinalIgnoreCase);
            var stopped=new HashSet<string>(session.Changes.Where(c=>c.Kind==ChangeKind.StopService&&c.State==ChangeState.Applied).Select(c=>c.Key),StringComparer.OrdinalIgnoreCase);
            var serviceOptions=options.Copy();foreach(var service in serviceList)if(service.Pid>0&&closure.Contains(service.Pid))serviceOptions.WhiteServices.Add(service.Name);
            Dictionary<string,string> reasons;
            foreach(var service in ExtremePolicy.StopOrder(serviceList,serviceOptions,out reasons).Where(s=>stopped.Contains(s.Name))) {
                if(session.Changes.Any(c=>c.Kind==ChangeKind.StopService&&c.State==ChangeState.Applied&&c.Key.Equals(service.Name,StringComparison.OrdinalIgnoreCase)&&ExtremePolicy.SameServiceImage(c.ExpectedImage,service.Image,false))&&Ready("service:"+service.Name,nowUtcTicks))result.Add(new Change {Kind=ChangeKind.StopService,Key=service.Name,Original="Running",Desired="Stopped",ExpectedImage=service.Image});
            }
            foreach(var group in all.Where(p=>images.Contains(p.Image)&&ExtremePolicy.ProcessKeepReason(p,options,closure)==null&&
                !session.Changes.Any(c=>c.Kind==ChangeKind.CloseApplication&&c.Key==p.Pid.ToString()&&c.ProcessCreation==p.Creation)).GroupBy(p=>p.Image,StringComparer.OrdinalIgnoreCase)) {
                if(!Ready("app:"+group.Key,nowUtcTicks))continue;
                foreach(var process in group)result.Add(new Change {Kind=ChangeKind.CloseApplication,Key=process.Pid.ToString(),Original="Running",Desired="Closed",ExpectedImage=process.Image,ProcessCreation=process.Creation});
            }
            if(session.Changes.Any(c=>c.Kind==ChangeKind.CloseExplorer&&c.State==ChangeState.Applied)&&
                all.Any(p=>p.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)&&ExtremePolicy.ProcessKeepReason(p,options,closure)==null)&&Ready("desktop",nowUtcTicks))
                result.Add(new Change {Kind=ChangeKind.CloseExplorer,Key="Explorer",Original="Running",Desired="Stopped"});
            return result;
        }
        bool Ready(string key,long now) {long previous;if(lastAttempt.TryGetValue(key,out previous)&&now-previous<Cooldown)return false;lastAttempt[key]=now;return true;}
    }
}
