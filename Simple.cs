using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using MemoryCare.Extreme;
using System.Threading;
using System.Threading.Tasks;

namespace MemoryCare {
    internal sealed class SimpleExecution {
        internal readonly Func<MemorySnapshot> Read;
        internal readonly Func<int,CancellationToken,Task<StageResult>> Action;
        internal SimpleExecution(Func<MemorySnapshot> read,Func<int,CancellationToken,Task<StageResult>> action){Read=read;Action=action;}
    }
    internal sealed class SimpleOutcome {
        internal MemorySnapshot Before,After;
        internal List<StageResult> Results;
    }
    internal static class WorkingSetTargets {
        internal static List<ProcessRecord> ReadTree() {
            var tree=new List<ProcessRecord>();
            using(var query=new ManagementObjectSearcher("SELECT ProcessId,ParentProcessId,Name,ExecutablePath FROM Win32_Process WHERE ProcessId > 0"))
            using(var rows=query.Get()) {
                foreach(ManagementObject row in rows)using(row) {
                    tree.Add(new ProcessRecord {
                        Pid=Convert.ToInt32(row["ProcessId"]),ParentPid=Convert.ToInt32(row["ParentProcessId"]),
                        Name=Convert.ToString(row["Name"]),Image=Convert.ToString(row["ExecutablePath"])
                    });
                }
            }
            return tree;
        }

        internal static void ApplyProtection(List<Candidate> candidates,List<ProcessRecord> tree,ExtremePreferences whitelist,string extra) {
            var byPid=tree.ToDictionary(p=>p.Pid);
            foreach(var c in candidates) {
                ProcessRecord node;
                if(!string.IsNullOrEmpty(c.Path)&&byPid.TryGetValue(c.Pid,out node)&&string.IsNullOrEmpty(node.Image)
                    &&string.Equals(node.Name,Path.GetFileName(c.Path),StringComparison.OrdinalIgnoreCase))node.Image=c.Path;
            }
            var options=new ExtremeOptions {OwnerPid=Native.OwnPid,GuardPid=-1};
            options.WhiteImages.UnionWith(whitelist.WhiteImages);
            var protectedNames=new HashSet<string>(whitelist.WhiteImages.Select(Path.GetFileName),StringComparer.OrdinalIgnoreCase);
            var roots=tree.Where(p=>Native.UserProtectedName(Path.GetFileNameWithoutExtension(p.Name),extra)
                ||(string.IsNullOrEmpty(p.Image)&&protectedNames.Contains(p.Name))).Select(p=>p.Pid);
            var kept=ExtremePolicy.WhiteProcessClosure(tree,options,roots);
            foreach(var c in candidates) {
                ProcessRecord node;
                if(c.Reason!=null)continue;
                if(kept.Contains(c.Pid))c.Reason="白名单、受保护组件或其子进程";
                else if(!byPid.TryGetValue(c.Pid,out node)||string.IsNullOrEmpty(c.Path)
                    ||!string.Equals(node.Image,c.Path,StringComparison.OrdinalIgnoreCase))c.Reason="无法确认进程树中的程序路径";
            }
        }
        internal static Candidate[] Select(List<Candidate> candidates,List<ProcessRecord> tree,ExtremePreferences whitelist,
                                            string extra,bool onlyAllowed,string[] allowed,bool ordinary) {
            ApplyProtection(candidates,tree,whitelist,extra);
            var eligible=new List<Candidate>();
            foreach(var c in candidates) {
                if(SafePolicy.CandidateReason(c.Reason,c.Path,c.WorkingSet,c.Creation,onlyAllowed?allowed:new[]{c.Path})==null)
                    eligible.Add(c);
            }
            var ordered=eligible.OrderByDescending(c=>c.WorkingSet);
            return ordinary?ordered.ToArray():ordered.Take(10).ToArray();
        }
    }

    internal enum HomeCleanup { Safe, Ordinary }

    internal static class SimpleCleaner {
        internal static readonly string[] OrdinaryNames={"应用工作集","系统文件缓存工作集","最低优先级待机列表","修改后的文件缓存","注册表缓存","合并相同内存页"};
        // The other five operations address system caches. Working sets always use individual process handles.
        internal static int OrdinarySystemOperation(int index) {
            switch(index) {
                case 1:return 3;
                case 2:return 1;
                case 3:return 4;
                case 4:return 5;
                case 5:return 6;
                default:throw new ArgumentOutOfRangeException("index");
            }
        }
        internal static string BlockReason(MemorySnapshot memory){if(!EffectPoint.Valid(memory))return "无法可靠读取内存状态，停止整理";if(memory.Commit>=memory.CommitLimit*0.95)return "虚拟提交接近上限，请先保存任务并正常退出高占用应用";return null;}
        internal static async Task<SimpleOutcome> Run(SimpleExecution environment,bool admin,Action<StageResult> update,CancellationToken token,HomeCleanup profile=HomeCleanup.Safe){
            var before=environment.Read();
            bool ordinary=profile==HomeCleanup.Ordinary;
            var selected=new[]{true,ordinary,true,ordinary,ordinary,ordinary};
            var results=await SmartCoordinator.Run(selected,false,false,admin,async (index,cancel)=>{
                cancel.ThrowIfCancellationRequested();
                string reason=BlockReason(environment.Read());
                if(reason!=null)return StageResult.Make(index,StageState.Skipped,reason);
                return await environment.Action(index,cancel);
            },update,token);
            var names=ordinary?OrdinaryNames:SmartCoordinator.Names;
            foreach(var result in results)result.Name=names[result.Index];
            return new SimpleOutcome {Before=before,After=environment.Read(),Results=results};
        }
    }
}
