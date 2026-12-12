using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace MemoryCare.Extreme {
    public sealed class ExtremeRuntime : IDisposable {
        JournalStore store;ExtremeEngine engine;Process guard;FileStream lease;string helper;
        readonly ManualResetEvent stopMaintenance=new ManualResetEvent(false);
        Thread maintenanceThread;
        public string SessionId {get;private set;}
        public bool HasSession {get {return store!=null&&engine!=null;}}
        public bool Active {get {if(store==null)return false;try{using(store.Lock())return store.Load().Phase==ModePhase.Active;}catch{return true;}}}
        public bool Pending {get {if(store==null)return false;try{using(store.Lock())return store.Load().Phase!=ModePhase.Restored;}catch{return true;}}}
        public ModePhase? Phase {get {if(store==null)return null;using(store.Lock())return store.Load().Phase;}}
        public void RequestStop() {stopMaintenance.Set();}
        public static bool RecoverPending(Action<string> log) {
            bool hadPending;
            return RecoverPending(log,out hadPending);
        }
        public static bool RecoverPending(Action<string> log,out bool hadPending) {
            hadPending=false;
            if(!ExtremeWindows.IsAdmin)throw new InvalidOperationException("恢复系统变更需要管理员权限。");
            bool complete=true;string sid=ExtremeWindows.CurrentSid;int currentSession=Process.GetCurrentProcess().SessionId;
            foreach(string path in RecoverySetup.Journals()) {
                var pending=new JournalStore(path,RecoverySetup.CreateSecureFile);ModeSession session;
                using(pending.Lock()) {
                    session=pending.Load();if(session.Phase==ModePhase.Restored)continue;
                    hadPending=true;
                    if(session.UserSid!=sid){complete=false;log("其他账户尚有恢复记录，保留该账户的恢复入口。");continue;}
                    if(ExtremeWindows.Alive(session.OwnerPid,session.OwnerCreation)){complete=false;log("原极限模式主程序仍在运行，请从原窗口退出；不抢占运行中的会话。");continue;}
                    session.SessionId=currentSession;session.Phase=ModePhase.RestoreRequested;pending.Save(session);
                }
                var options=new ExtremeOptions {UserSid=sid,Session=currentSession};
                var recovery=new ExtremeEngine(pending,new WindowsExtremeBackend(session,options,()=>false,()=>RecoverySetup.RunDesktopRecovery(session.UserSid,session.SessionId)));
                bool restored=recovery.Recover(RecoveryScope.InteractiveUser);complete&=restored;
                log(restored?"历史会话 "+session.Id+" 已通过实际状态恢复核验。":"历史会话 "+session.Id+" 仍有待恢复项，保留记录继续重试。");
            }
            if(complete)try{RecoverySetup.RemoveTasksIfSafe();}catch(Exception error){log("恢复入口清理稍后重试："+error.Message);}
            return complete;
        }
        public void Enter(ExtremePlan plan,Action<string> log) {
            if(!ExtremeWindows.IsAdmin)throw new InvalidOperationException("极限模式需要管理员权限。");
            if(plan.BlockingReason!=null)throw new InvalidOperationException(plan.BlockingReason);
            if(plan.Processes.Any(p=>ExtremePolicy.IsSystemExplorer(p)&&p.Session==plan.Options.Session&&p.Sid!=plan.Options.UserSid))throw new InvalidOperationException("请使用当前桌面登录用户的管理员权限，不能跨账户关闭桌面。");
            if(DateTime.UtcNow.ToFileTimeUtc()-plan.Session.CreatedUtc>TimeSpan.FromMinutes(2).Ticks)throw new InvalidOperationException("计划已过期，请重新扫描。");
            try {
                using(RecoverySetup.LockSetup()) {
                    if(RecoverySetup.HasPending())throw new InvalidOperationException("存在未完成的恢复记录，请先执行恢复。");
                    helper=RecoverySetup.InstallEmbeddedHelper();RecoverySetup.CreateSessionDirectory(plan.Session);
                    lease=RecoverySetup.CreateSecureFile(Path.Combine(RecoverySetup.DataRoot,"active-mode.lock"),FileMode.OpenOrCreate);
                    RecoverySetup.RegisterTasks(helper,plan.Session.UserSid);SessionId=plan.Session.Id;store=new JournalStore(RecoverySetup.JournalPath(SessionId),RecoverySetup.CreateSecureFile);store.Create(plan.Session);
                }
                log("已安装独立恢复程序并登记开机、登录和每分钟兜底恢复入口。尚未关闭任何目标。");
                guard=Process.Start(new ProcessStartInfo(helper,"--watch "+SessionId) {UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden});
                var watch=Stopwatch.StartNew();ModeSession session;
                while(true) {
                    using(store.Lock())session=store.Load();
                    if(session.GuardPid>0&&ExtremeWindows.Alive(session.GuardPid,session.GuardCreation))break;
                    if(watch.ElapsedMilliseconds>10000||guard.HasExited)throw new InvalidOperationException("独立守护程序未就绪，拒绝修改系统。");Thread.Sleep(50);
                }
                plan.Options.GuardPid=session.GuardPid;
                var backend=new WindowsExtremeBackend(session,plan.Options,()=>RecoverySetup.TasksReady(helper,session.UserSid),()=>RecoverySetup.RunDesktopRecovery(session.UserSid,session.SessionId));engine=new ExtremeEngine(store,backend);engine.Activate();
                int completed=0;
                foreach(var change in session.Changes) {
                    if(stopMaintenance.WaitOne(0))throw new OperationCanceledException("已取消进入极限模式，正在恢复已记录的变更。");
                    string target=change.Kind==ChangeKind.CloseApplication?Path.GetFileName(change.ExpectedImage)+"（PID "+change.Key+"）":change.Kind+" / "+change.Key;
                    string progress="["+(completed+1)+" / "+session.Changes.Count+"] ";
                    log(progress+"正在处理："+target);engine.Apply(change.Id);completed++;
                    using(store.Lock()) {var current=store.Load();var result=current.Changes.Single(c=>c.Id==change.Id);log(progress+(result.State==ChangeState.CloseRequested?"已请求退出，进程仍在运行":result.State.ToString())+"："+target+(result.Error.Length>0?" / "+result.Error:""));}
                }
                if(stopMaintenance.WaitOne(0))throw new OperationCanceledException("已取消进入极限模式，正在恢复已记录的变更。");
                log("极限模式已进入。正常应用退出后保持关闭；退出模式时恢复系统、服务和桌面。");
                StartMaintenance(plan.Options,log);
            }catch {
                try{if(engine==null&&store!=null){ModeSession session;using(store.Lock())session=store.Load();engine=new ExtremeEngine(store,new WindowsExtremeBackend(session,plan.Options,()=>true,()=>RecoverySetup.RunDesktopRecovery(session.UserSid,session.SessionId)));}if(engine!=null){engine.RequestRestore();engine.Recover(RecoveryScope.InteractiveUser);}}catch(Exception recoveryError){log("进入失败，仍有待恢复项目："+recoveryError.Message);}
                ReleaseLease();try{RecoverySetup.RemoveTasksIfSafe();}catch{}throw;
            }
        }
        public bool Exit(Action<string> log) {
            if(!HasSession)throw new InvalidOperationException("尚未建立可核验的会话，请检查历史恢复记录。");
            stopMaintenance.Set();
            engine.RequestRestore();log("已请求退出，正在核实系统、服务和桌面恢复。");
            bool complete=engine.Recover(RecoveryScope.InteractiveUser);
            log(complete?"全部已记录变更通过恢复核实；普通应用保持关闭。":"部分恢复尚未完成，保留独立守护和定时恢复入口继续重试。");
            if(complete){ReleaseLease();try{RecoverySetup.RemoveTasksIfSafe();}catch(Exception error){log("恢复任务清理尚未完成："+error.Message);}}
            return complete;
        }
        void StartMaintenance(ExtremeOptions options,Action<string> log) {
            var planner=new ExtremeMaintenance();
            maintenanceThread=new Thread(delegate() {
                try {
                    while(!stopMaintenance.WaitOne(30000)) {
                        ModeSession session;using(store.Lock())session=store.Load();if(session.Phase!=ModePhase.Active){if(session.Phase==ModePhase.Restored)ReleaseLease();break;}
                        var services=ExtremeWindows.Services();var processes=ExtremeWindows.Processes(services);
                        var changes=planner.Plan(session,processes,services,options,DateTime.UtcNow.Ticks);
                        foreach(var change in changes) {
                            if(stopMaintenance.WaitOne(0))return;
                            string id=engine.AddMaintenance(change);engine.Apply(id);
                            log("持续管理："+change.Kind+" / "+change.Key+"；已按记录和当前保护规则重新核验。");
                        }
                    }
                }catch(Exception error) {
                    if(stopMaintenance.WaitOne(0))return;
                    log("持续管理停止，转入恢复："+error.Message);
                    try {engine.RequestRestore();if(engine.Recover(RecoveryScope.InteractiveUser)){ReleaseLease();RecoverySetup.RemoveTasksIfSafe();log("持续管理异常后，系统恢复通过检查。");}}
                    catch(Exception recoveryError){log("仍有待恢复项目，由独立守护继续重试："+recoveryError.Message);}
                }
            });
            maintenanceThread.IsBackground=true;maintenanceThread.Name="MemoryCare extreme maintenance";maintenanceThread.Start();
        }
        void ReleaseLease(){var held=Interlocked.Exchange(ref lease,null);if(held!=null)held.Dispose();}
        public void Dispose(){stopMaintenance.Set();ReleaseLease();if(guard!=null){guard.Dispose();guard=null;}}
    }
}
