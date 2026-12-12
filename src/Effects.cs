using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace MemoryCare {
    internal enum EffectState { Observing, Completed, Interrupted, NoCompletedRequest }
    internal sealed class CleanupRun {
        internal readonly DateTime StartedUtc,FinishedUtc;
        internal readonly string Source,ExecutionLog;
        internal readonly CleanupEffect Effect;
        internal CleanupRun(string source,DateTime started,string log,CleanupEffect effect){Source=source;StartedUtc=started;FinishedUtc=DateTime.UtcNow;ExecutionLog=log;Effect=effect;}
        public override string ToString(){return StartedUtc.ToLocalTime().ToString("HH:mm:ss")+" · "+Source;}
    }
    internal sealed class EffectPoint {
        internal readonly double Seconds;
        internal readonly ulong Total,Available,Commit,CommitLimit;
        internal EffectPoint(MemorySnapshot value,double seconds){Seconds=seconds;Total=value.Total;Available=value.Available;Commit=value.Commit;CommitLimit=value.CommitLimit;}
        internal static bool Valid(MemorySnapshot value){return value!=null&&value.Total>0&&value.CommitLimit>0&&value.Available<=value.Total&&value.Commit<=value.CommitLimit&&value.Load<=100;}
        internal XElement Xml(string name){return new XElement(name,new XAttribute("seconds",Seconds),new XAttribute("physicalTotal",Total),new XAttribute("available",Available),new XAttribute("commit",Commit),new XAttribute("commitLimit",CommitLimit));}
    }
    internal sealed class CleanupEffect {
        internal readonly DateTime CreatedUtc;
        internal readonly bool Automatic;
        internal readonly EffectPoint Before,After;
        internal readonly List<EffectPoint> Samples=new List<EffectPoint>();
        readonly StageResult[] stages;
        internal EffectState State {get;private set;}
        internal string Reason {get;private set;}
        internal CleanupEffect(MemorySnapshot before,MemorySnapshot after,IEnumerable<StageResult> results,bool automatic,DateTime utc){
            if(!EffectPoint.Valid(before)||!EffectPoint.Valid(after))throw new ArgumentException("观察所需的内存快照无效。");
            CreatedUtc=utc;Automatic=automatic;Before=new EffectPoint(before,0);After=new EffectPoint(after,0);Samples.Add(After);
            stages=results.Select(r=>new StageResult {Index=r.Index,Name=r.Name,State=r.State,ElapsedMs=r.ElapsedMs}).ToArray();
            State=stages.Any(r=>r.State==StageState.Completed)?EffectState.Observing:EffectState.NoCompletedRequest;Reason=State==EffectState.Observing?"正在观察清理后 60 秒内的内存变化":"没有完成的清理请求，不生成效果结论";
            if(before.Total!=after.Total)Interrupt("物理内存容量发生变化，不能按同一基准比较");
        }
        internal void Add(MemorySnapshot value,double elapsed){
            if(State!=EffectState.Observing)return;
            if(!EffectPoint.Valid(value)){Interrupt("内存采样失败，观察提前结束");return;}
            if(double.IsNaN(elapsed)||double.IsInfinity(elapsed)||elapsed<0){Interrupt("观察时间无效");return;}
            double last=Samples[Samples.Count-1].Seconds;if(elapsed<=last)return;
            if(elapsed-last>10){Interrupt("采样中断超过 10 秒，不能作为连续 60 秒观察");return;}
            if(value.Total!=Before.Total){Interrupt("物理内存容量发生变化，观察提前结束");return;}
            if(Samples.Count>=64){Interrupt("采样数量超过上限，观察提前结束");return;}
            Samples.Add(new EffectPoint(value,elapsed));if(elapsed>=60){State=EffectState.Completed;Reason="观察完成，采样跨度 "+elapsed.ToString("0.0")+" 秒";}
        }
        internal void Interrupt(string reason){if(State==EffectState.Observing){State=EffectState.Interrupted;Reason=reason;}}
        internal string Summary(){
            string note="包含其他程序活动，不能据此认定净释放量、响应速度或游戏帧率提升。";
            if(State==EffectState.Completed){double gain=(double)After.Available-Before.Available;double remaining=(double)Samples[Samples.Count-1].Available-Before.Available;if(gain>=64*1048576&&remaining<=gain*0.25)return "即时增加的可用内存已大部分回落；暂不建议仅凭数字重复清理。"+note;}
            return Reason+"。"+note;
        }
        internal XDocument Export(){return new XDocument(new XElement("MemoryCareObservation",new XAttribute("version",1),new XAttribute("createdUtc",CreatedUtc.ToString("o")),new XAttribute("automatic",Automatic),new XAttribute("state",State),new XElement("Interpretation",Summary()),Before.Xml("Before"),After.Xml("ImmediateAfter"),new XElement("Stages",stages.Select(r=>new XElement("Stage",new XAttribute("index",r.Index),r.Name==null?null:new XAttribute("name",r.Name),new XAttribute("state",r.State),new XAttribute("milliseconds",r.ElapsedMs)))),new XElement("Samples",Samples.Select(p=>p.Xml("Sample")))));}
        public override string ToString(){return CreatedUtc.ToLocalTime().ToString("HH:mm:ss")+" · "+(Automatic?"自动清理":"手动清理");}
    }
}
