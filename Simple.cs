using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MemoryCare {
    // A fixed, bounded policy, independent of the advanced six-item selection.
    internal sealed class SimpleExecution {
        internal readonly Func<MemorySnapshot> Read;
        internal readonly Func<int,CancellationToken,Task<StageResult>> Action;
        internal SimpleExecution(Func<MemorySnapshot> read,Func<int,CancellationToken,Task<StageResult>> action){Read=read;Action=action;}
    }
    internal sealed class SimpleOutcome {
        internal MemorySnapshot Before,After;
        internal List<StageResult> Results;
    }
    internal static class SimpleCleaner {
        internal static string BlockReason(MemorySnapshot memory){if(!EffectPoint.Valid(memory))return "无法可靠读取内存状态，停止整理";if(memory.Commit>=memory.CommitLimit*0.95)return "虚拟提交接近上限，请先保存任务并正常退出高占用应用";return null;}
        internal static async Task<SimpleOutcome> Run(SimpleExecution environment,bool admin,Action<StageResult> update,CancellationToken token){
            var before=environment.Read();
            var results=await SmartCoordinator.Run(new[]{true,false,true,false,false,false},false,false,admin,async (index,cancel)=>{
                cancel.ThrowIfCancellationRequested();
                string reason=BlockReason(environment.Read());
                if(reason!=null)return StageResult.Make(index,StageState.Skipped,reason);
                return await environment.Action(index,cancel);
            },update,token);
            return new SimpleOutcome {Before=before,After=environment.Read(),Results=results};
        }
    }
}
