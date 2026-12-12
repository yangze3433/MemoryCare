using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace MemoryCare.Extreme {
    internal static class RecoveryProgram {
        static string Executable {get {return typeof(RecoveryProgram).Assembly.Location;}}
        static WindowsExtremeBackend Backend(ModeSession session) {var options=new ExtremeOptions {UserSid=session.UserSid,Session=session.SessionId,OwnerPid=session.OwnerPid,GuardPid=session.GuardPid};return new WindowsExtremeBackend(session,options,()=>RecoverySetup.TasksReady(Executable,session.UserSid),()=>RecoverySetup.RunDesktopRecovery(session.UserSid,session.SessionId));}
        static int Main(string[] args) {
            try {
                string expectedRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"MemoryCareRecovery")+Path.DirectorySeparatorChar;
                if(!Path.GetFullPath(Executable).StartsWith(expectedRoot,StringComparison.OrdinalIgnoreCase))return 3;
                RecoverySetup.RejectReparse(Executable);
                if(args.Length==1&&args[0]=="--desktop-worker"){ExtremeWindows.StartDesktopWorker();return 0;}
                if(!ExtremeWindows.IsAdmin)return 3;
                if(args.Length==2&&args[0]=="--watch")return Watch(args[1]);
                if(args.Length==1&&(args[0]=="--sweep-system"||args[0]=="--sweep-user"))return Sweep(args[0]=="--sweep-user");
                return 2;
            }catch(Exception error){try{Directory.CreateDirectory(RecoverySetup.DataRoot);File.AppendAllText(Path.Combine(RecoverySetup.DataRoot,"recovery-errors.log"),DateTime.UtcNow.ToString("o")+" "+error.GetType().Name+": "+error.Message+Environment.NewLine);}catch{}return 1;}
        }
        static int Watch(string id) {
            var store=new JournalStore(RecoverySetup.JournalPath(id),RecoverySetup.CreateSecureFile);ModeSession session;
            using(store.Lock()) {session=store.Load();if(session.UserSid!=ExtremeWindows.CurrentSid||session.SessionId!=Process.GetCurrentProcess().SessionId)return 3;using(var self=Process.GetCurrentProcess()){session.GuardPid=self.Id;session.GuardCreation=ExtremeWindows.Creation(self.Id);}store.Save(session);}
            var engine=new ExtremeEngine(store,Backend(session));
            while(true) {
                var result=engine.Poll(RecoveryScope.InteractiveUser);if(result==RecoveryPoll.Complete)break;
                Thread.Sleep(result==RecoveryPoll.Pending?3000:result==RecoveryPoll.Busy?100:1000);
            }
            RecoverySetup.RemoveTasksIfSafe();return 0;
        }
        static int Sweep(bool user) {
            bool failed=false;
            foreach(string path in RecoverySetup.Journals()) {
                try {
                var store=new JournalStore(path,RecoverySetup.CreateSecureFile);ModeSession session;using(store.Lock())session=store.Load();
                if(user&&session.UserSid!=ExtremeWindows.CurrentSid)continue;
                if(user&&session.SessionId!=Process.GetCurrentProcess().SessionId) {
                    if(ExtremeWindows.Alive(session.OwnerPid,session.OwnerCreation))continue;
                    using(store.Lock()){session=store.Load();session.SessionId=Process.GetCurrentProcess().SessionId;store.Save(session);}
                }
                var engine=new ExtremeEngine(store,Backend(session));if(engine.ShouldRecover()&&!engine.Recover(user?RecoveryScope.InteractiveUser:RecoveryScope.System))failed=true;
                }catch(JournalBusyException){failed=true;}
            }
            if(!RecoverySetup.HasPending())RecoverySetup.RemoveTasksIfSafe();return failed?1:0;
        }
    }
}
