using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MemoryCare {
    internal enum StageState { Waiting, Running, Completed, Skipped, Failed, Cancelled }
    internal sealed class StageResult {
        internal int Index;
        internal string Name;
        internal StageState State;
        internal string Message;
        internal long ElapsedMs;
        internal static StageResult Make(int index,StageState state,string message) {return new StageResult {Index=index,State=state,Message=message};}
    }
    internal static class SmartCoordinator {
        internal static readonly string[] Names={"工作集","修改后的页面列表","待机列表","修改文件缓存","注册表缓存","合并内存列表"};
        internal static async Task<List<StageResult>> Run(bool[] selected,bool automatic,bool automaticGlobals,bool admin,Func<int,CancellationToken,Task<StageResult>> action,Action<StageResult> update,CancellationToken token) {
            if(selected==null || selected.Length!=6)throw new ArgumentException("需要六个清理项目。");
            var enabled=(bool[])selected.Clone();var results=new List<StageResult>();
            for(int i=0;i<6;i++) {
                StageResult result;
                if(token.IsCancellationRequested)result=StageResult.Make(i,StageState.Cancelled,"已停止后续清理");
                else if(!enabled[i])result=StageResult.Make(i,StageState.Skipped,"未勾选此项目");
                else if(i>0 && automatic && !automaticGlobals)result=StageResult.Make(i,StageState.Skipped,"自动模式未授权系统级缓存操作");
                else if(i>0 && !admin)result=StageResult.Make(i,StageState.Skipped,"需要以管理员身份重新打开");
                else {
                    update(StageResult.Make(i,StageState.Running,"正在处理…"));var watch=Stopwatch.StartNew();
                    try {result=await action(i,token);if(result==null)throw new InvalidOperationException("操作没有返回结果。");result.Index=i;}
                    catch(OperationCanceledException){result=StageResult.Make(i,StageState.Cancelled,"已停止此阶段及后续清理");}
                    catch(Exception e){result=StageResult.Make(i,StageState.Failed,e.Message);}
                    result.ElapsedMs=watch.ElapsedMilliseconds;
                }
                results.Add(result);update(result);
                if(result.State==StageState.Cancelled) {
                    for(int n=i+1;n<6;n++){var rest=StageResult.Make(n,StageState.Cancelled,"已停止后续清理");results.Add(rest);update(rest);}break;
                }
            }
            return results;
        }
    }
    internal sealed class SmartSchedule {
        DateTime due,nextAllowed,highSince,pausedUntil,lastObserved,cooldownUntil;
        bool initialized;
        bool armed=true;
        internal void Reset(DateTime now,int interval) {due=now.AddMinutes(interval);nextAllowed=now.AddSeconds(30);if(nextAllowed<cooldownUntil)nextAllowed=cooldownUntil;highSince=DateTime.MinValue;lastObserved=DateTime.MinValue;if(!initialized)armed=true;initialized=true;}
        internal bool IsPaused(DateTime now) {return now<pausedUntil;}
        internal DateTime PausedUntil {get {return pausedUntil;}}
        internal void Pause(DateTime now,int minutes) {if(minutes<=0)throw new ArgumentOutOfRangeException("minutes");pausedUntil=now.AddMinutes(minutes);highSince=DateTime.MinValue;}
        internal void Resume(DateTime now,int interval) {pausedUntil=DateTime.MinValue;Reset(now,interval);}
        internal bool IsDue(Preferences settings,uint load,DateTime now) {
            if(!settings.AutoEnabled||IsPaused(now)){highSince=DateTime.MinValue;lastObserved=DateTime.MinValue;return false;}
            if(load>100){highSince=DateTime.MinValue;return false;}
            if(lastObserved!=DateTime.MinValue&&(now<lastObserved||now-lastObserved>TimeSpan.FromSeconds(10)))highSince=DateTime.MinValue;
            lastObserved=now;
            if(load>=settings.AutoThreshold){if(highSince==DateTime.MinValue||now<highSince)highSince=now;}else highSince=DateTime.MinValue;
            if(load<=(uint)Math.Max(0,settings.AutoThreshold-5))armed=true;
            if(now<nextAllowed)return false;
            bool interval=now>=due;
            bool threshold=armed&&highSince!=DateTime.MinValue&&now-highSince>=TimeSpan.FromSeconds(settings.AutoSustainSeconds);
            return settings.AutoMode==0?interval:settings.AutoMode==1?threshold:settings.AutoMode==2&&(interval||threshold);
        }
        internal void Started(Preferences settings,DateTime now) {due=now.AddMinutes(Math.Max(settings.AutoCooldownMinutes,settings.AutoMinutes));cooldownUntil=now.AddMinutes(settings.AutoCooldownMinutes);nextAllowed=cooldownUntil;armed=false;highSince=DateTime.MinValue;}
        internal void Defer(DateTime now) {nextAllowed=now.AddSeconds(30);}
        internal DateTime NextDue {get {return due;}}
        internal static string GuardReason(Preferences settings,MemorySnapshot memory,bool idle,bool fullscreen,bool foregroundKnown) {
            if(!foregroundKnown)return "前台状态无法核实，稍后重试";
            if(!idle)return "正在使用电脑，等待至少一分钟无键鼠输入";
            if(fullscreen)return "检测到全屏窗口，延后自动清理";
            if(memory==null || memory.Total==0 || memory.CommitLimit==0 || memory.Available>memory.Total || memory.Commit>memory.CommitLimit || memory.Load>100)return "内存状态无法核实";
            if(memory.Commit>=memory.CommitLimit*0.95)return "提交内存接近上限，请保存任务并正常退出高占用应用";
            if(settings.AutoPressureOnly && memory.Load<settings.AutoThreshold)return "内存占用低于设置阈值，本次无需自动清理";
            return null;
        }
    }
}
