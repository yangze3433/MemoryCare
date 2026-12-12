using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using System.Security.Cryptography;

namespace MemoryCare.Extreme {
    public enum ChangeKind { PowerScheme, StopService, ShellRestartPolicy, CloseApplication, CloseExplorer }
    public enum ChangeState { Planned, Prepared, Applied, Skipped, Restored, RetryRequired, CloseRequested }
    public sealed class ApplicationStillRunningException : Exception {
        public ApplicationStillRunningException(string message):base(message){}
    }
    public enum ModePhase { Preparing, Active, RestoreRequested, Recovering, AwaitingUser, Restored, RecoveryFailed }
    public enum RecoveryScope { System, InteractiveUser }
    public sealed class ChangeSkippedException : Exception {public ChangeSkippedException(string message):base(message){}}
    public sealed class ChangeExpiredException : Exception {public ChangeExpiredException(string message):base(message){}}
    public sealed class JournalBusyException : IOException {public JournalBusyException(Exception error):base("恢复记录正在由另一项操作使用，稍后重试。",error){}}
    public enum RecoveryPoll { Idle, Busy, Pending, Complete }
    public sealed class Change {
        public string Id=Guid.NewGuid().ToString("N"),Key="",Original="",Desired="",ExpectedImage="",Error="";
        public ChangeKind Kind;
        public ChangeState State;
        public long ProcessCreation;
        public int Attempts;
        public bool NeedsUser {get {return Kind==ChangeKind.CloseExplorer;}}
        public bool Reversible {get {return Kind!=ChangeKind.CloseApplication;}}
    }
    public sealed class ModeSession {
        public string Id=Guid.NewGuid().ToString("N"),UserSid="",OwnerImage="";
        public int OwnerPid,SessionId,GuardPid;
        public long OwnerCreation,GuardCreation,Revision,CreatedUtc=DateTime.UtcNow.ToFileTimeUtc();
        public ModePhase Phase=ModePhase.Preparing;
        public bool LoadedBackup;
        public readonly List<Change> Changes=new List<Change>();
    }
    public interface IExtremeBackend {
        bool RecoveryReady(ModeSession session);
        bool OwnerAlive(ModeSession session);
        bool MatchesOriginal(Change change);
        void Apply(Change change);
        void Restore(Change change);
        bool IsRestored(Change change);
    }
    public sealed class JournalStore {
        public readonly string PathName;
        readonly Func<string,FileMode,FileStream> protectedFile;
        public int LockTimeoutMilliseconds=10000;
        public JournalStore(string path,Func<string,FileMode,FileStream> protectedFile=null) {PathName=Path.GetFullPath(path);this.protectedFile=protectedFile;}
        public IDisposable Lock() {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName));
            if(LockTimeoutMilliseconds<1||LockTimeoutMilliseconds>60000)throw new ArgumentOutOfRangeException("LockTimeoutMilliseconds");
            var waiting=System.Diagnostics.Stopwatch.StartNew();
            while(true) {
                try {return protectedFile==null?new FileStream(PathName+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None):protectedFile(PathName+".lock",FileMode.OpenOrCreate);}
                catch(IOException error) {int code=error.HResult&0xffff;if(code!=32&&code!=33)throw;if(waiting.ElapsedMilliseconds>=LockTimeoutMilliseconds)throw new JournalBusyException(error);Thread.Sleep(50);}
            }
        }
        static T ParseEnum<T>(string value) where T:struct {
            T parsed;if(!Enum.TryParse<T>(value,false,out parsed)||!Enum.IsDefined(typeof(T),parsed))throw new InvalidDataException("恢复记录含不支持的状态或操作。");return parsed;
        }
        static string Text(XElement x,string name) {return (string)x.Attribute(name)??"";}
        static string Checksum(XElement element) {using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(element.ToString(SaveOptions.DisableFormatting)))).Replace("-","");}
        static void Validate(ModeSession session) {
            Guid id;if(!Guid.TryParseExact(session.Id,"N",out id)||session.Changes.Count>2048 || session.UserSid.Length>184)throw new InvalidDataException("恢复记录标识无效。");
            if(session.Changes.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=session.Changes.Count)throw new InvalidDataException("恢复记录操作标识重复。");
            foreach(var change in session.Changes) {
                if(!Guid.TryParseExact(change.Id,"N",out id)||change.Key.Length>512||change.Original.Length>512||change.Desired.Length>512||change.ExpectedImage.Length>32768||change.Error.Length>4096)throw new InvalidDataException("恢复记录字段无效。");
                if(change.State==ChangeState.CloseRequested && change.Kind!=ChangeKind.CloseApplication)throw new InvalidDataException("退出请求状态仅适用于普通应用。");
                if(change.Kind==ChangeKind.PowerScheme && (!Guid.TryParse(change.Original,out id)||!Guid.TryParse(change.Desired,out id)))throw new InvalidDataException("电源计划标识无效。");
                if(change.Kind==ChangeKind.StopService && (change.Key.Length==0||change.Key.IndexOfAny(new[]{'\\','/','\0','\r','\n'})>=0||change.Original!="Running"||change.Desired!="Stopped"))throw new InvalidDataException("服务恢复操作无效。");
                if(change.Kind==ChangeKind.ShellRestartPolicy && (change.Key!="AutoRestartShell" || (change.Original!="Missing"&&change.Original!="0"&&change.Original!="1")||change.Desired!="0"))throw new InvalidDataException("桌面恢复策略无效。");
                if(change.Kind==ChangeKind.CloseExplorer && (change.Key!="Explorer" || change.Original!="Running"||change.Desired!="Stopped"))throw new InvalidDataException("桌面恢复操作无效。");
                if(change.Kind==ChangeKind.CloseApplication) {int pid;if(!int.TryParse(change.Key,out pid)||pid<=4||change.ProcessCreation<=0||!System.IO.Path.IsPathRooted(change.ExpectedImage))throw new InvalidDataException("应用身份无效。");}
            }
        }
        static ModeSession Read(string path) {
            if(new FileInfo(path).Length>4*1024*1024)throw new InvalidDataException("恢复记录过大。");
            using(var reader=XmlReader.Create(path,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,IgnoreWhitespace=true})) {
                var doc=XDocument.Load(reader);var root=doc.Root;
                if(root==null||root.Name!="MemoryCareExtreme"||(string)root.Attribute("version")!="1")throw new InvalidDataException("恢复记录版本不受支持。");
                string checksum=Text(root,"checksum");var verified=new XElement(root);var checksumAttribute=verified.Attribute("checksum");if(checksumAttribute!=null)checksumAttribute.Remove();if(checksum.Length!=64||!checksum.Equals(Checksum(verified),StringComparison.Ordinal))throw new InvalidDataException("恢复记录完整性校验失败。");
                var session=new ModeSession {Id=Text(root,"id"),UserSid=Text(root,"sid"),OwnerImage=Text(root,"ownerImage"),OwnerPid=(int)root.Attribute("ownerPid"),OwnerCreation=(long)root.Attribute("ownerCreation"),SessionId=(int)root.Attribute("session"),GuardPid=(int)root.Attribute("guardPid"),GuardCreation=(long)root.Attribute("guardCreation"),Revision=(long)root.Attribute("revision"),CreatedUtc=(long?)root.Attribute("created")??0,Phase=ParseEnum<ModePhase>(Text(root,"phase"))};
                foreach(var item in root.Elements("Change"))session.Changes.Add(new Change {Id=Text(item,"id"),Kind=ParseEnum<ChangeKind>(Text(item,"kind")),State=ParseEnum<ChangeState>(Text(item,"state")),Key=Text(item,"key"),Original=Text(item,"original"),Desired=Text(item,"desired"),ExpectedImage=Text(item,"image"),ProcessCreation=(long?)item.Attribute("creation")??0,Attempts=(int?)item.Attribute("attempts")??0,Error=Text(item,"error")});
                Validate(session);return session;
            }
        }
        public ModeSession Load() {
            try {return Read(PathName);}
            catch(Exception error) {
                if(!(error is IOException || error is XmlException || error is InvalidDataException || error is ArgumentException || error is FormatException || error is OverflowException || error is InvalidOperationException))throw;
                if(!File.Exists(PathName+".bak"))throw;
                var fallback=Read(PathName+".bak");fallback.LoadedBackup=true;fallback.Phase=ModePhase.RestoreRequested;
                // All originals were captured before activation. A stale backup cannot prove that
                // a planned action did not reach the operating system immediately before failure.
                foreach(var change in fallback.Changes)if(change.State==ChangeState.Planned && change.Reversible)change.State=ChangeState.Prepared;
                return fallback;
            }
        }
        public void Save(ModeSession session) {
            Validate(session);session.Revision++;
            var root=new XElement("MemoryCareExtreme",new XAttribute("version","1"),new XAttribute("id",session.Id),new XAttribute("sid",session.UserSid),new XAttribute("ownerImage",session.OwnerImage),new XAttribute("ownerPid",session.OwnerPid),new XAttribute("ownerCreation",session.OwnerCreation),new XAttribute("session",session.SessionId),new XAttribute("guardPid",session.GuardPid),new XAttribute("guardCreation",session.GuardCreation),new XAttribute("revision",session.Revision),new XAttribute("created",session.CreatedUtc),new XAttribute("phase",session.Phase),session.Changes.Select(change=>new XElement("Change",new XAttribute("id",change.Id),new XAttribute("kind",change.Kind),new XAttribute("state",change.State),new XAttribute("key",change.Key),new XAttribute("original",change.Original),new XAttribute("desired",change.Desired),new XAttribute("image",change.ExpectedImage),new XAttribute("creation",change.ProcessCreation),new XAttribute("attempts",change.Attempts),new XAttribute("error",change.Error??""))));
            string temp=PathName+"."+Guid.NewGuid().ToString("N")+".tmp";
            root.SetAttributeValue("checksum",Checksum(root));
            try {
                using(var stream=protectedFile==null?new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough):protectedFile(temp,FileMode.CreateNew)) {
                    using(var writer=XmlWriter.Create(stream,new XmlWriterSettings {Encoding=new UTF8Encoding(false),Indent=true,CloseOutput=false}))new XDocument(root).Save(writer);
                    stream.Flush(true);
                }
                if(session.LoadedBackup) {
                    if(File.Exists(PathName))File.Move(PathName,PathName+".corrupt."+Guid.NewGuid().ToString("N"));
                    File.Move(temp,PathName);session.LoadedBackup=false;
                } else if(File.Exists(PathName))File.Replace(temp,PathName,PathName+".bak",true);else File.Move(temp,PathName);
            } finally {if(File.Exists(temp))File.Delete(temp);}
        }
        public void Create(ModeSession session) {using(Lock()) {if(File.Exists(PathName)||File.Exists(PathName+".bak"))throw new InvalidOperationException("恢复记录已经存在。");Save(session);}}
    }
    public sealed class ExtremeEngine {
        readonly JournalStore store;readonly IExtremeBackend backend;
        public ExtremeEngine(JournalStore store,IExtremeBackend backend) {this.store=store;this.backend=backend;}
        public void Activate() {using(store.Lock()) {
            var session=store.Load();if(session.Phase!=ModePhase.Preparing||session.LoadedBackup)throw new InvalidOperationException("会话不允许进入极限模式。");
            if(!backend.RecoveryReady(session))throw new InvalidOperationException("独立恢复程序或开机恢复入口未就绪，拒绝修改系统。");
            session.Phase=ModePhase.Active;store.Save(session);
        }}
        public void Apply(string id) {using(store.Lock()) {
            var session=store.Load();if(session.Phase!=ModePhase.Active||session.LoadedBackup)throw new InvalidOperationException("会话正在退出或恢复，拒绝继续优化。");
            if(!backend.RecoveryReady(session)) {session.Phase=ModePhase.RestoreRequested;store.Save(session);throw new InvalidOperationException("恢复保护失联，已停止优化并请求恢复。");}
            var change=session.Changes.Single(c=>c.Id==id);if(change.State!=ChangeState.Planned)throw new InvalidOperationException("该操作已经尝试，拒绝重复执行。");
            if(change.Kind==ChangeKind.CloseExplorer && session.Changes.Any(c=>c.Kind==ChangeKind.ShellRestartPolicy&&c.State!=ChangeState.Applied)) {
                change.State=ChangeState.Skipped;change.Error="桌面重启策略未生效，保留资源管理器。";store.Save(session);return;
            }
            if(!backend.MatchesOriginal(change)){
                change.State=ChangeState.Skipped;change.Error="目标状态已变化，未执行";store.Save(session);
                if(change.Kind==ChangeKind.CloseExplorer)RestoreSkippedShellPolicy(session);
                return;
            }
            change.State=ChangeState.Prepared;store.Save(session); // Commit intent before mutation.
            try {backend.Apply(change);change.State=ChangeState.Applied;store.Save(session);}
            catch(ApplicationStillRunningException error) {
                change.State=ChangeState.CloseRequested;change.Error=error.Message;store.Save(session);
            }
            catch(ChangeSkippedException error) {
                change.State=ChangeState.Skipped;change.Error=error.Message;store.Save(session);
                if(change.Kind==ChangeKind.CloseExplorer)RestoreSkippedShellPolicy(session);
            }
            catch(Exception error) {change.State=ChangeState.RetryRequired;change.Error=error.Message.Substring(0,Math.Min(4096,error.Message.Length));session.Phase=ModePhase.RestoreRequested;store.Save(session);throw;}
        }}
        void RestoreSkippedShellPolicy(ModeSession session) {
            var policy=session.Changes.SingleOrDefault(c=>c.Kind==ChangeKind.ShellRestartPolicy&&c.State==ChangeState.Applied);
            if(policy==null)return;
            policy.Attempts++;store.Save(session);
            try {
                backend.Restore(policy);
                if(!backend.IsRestored(policy))throw new InvalidOperationException("未能核实桌面重启策略恢复。");
                policy.State=ChangeState.Restored;store.Save(session);
            } catch(Exception error) {
                policy.State=ChangeState.RetryRequired;policy.Error=error.Message.Substring(0,Math.Min(4096,error.Message.Length));
                session.Phase=ModePhase.RestoreRequested;store.Save(session);throw;
            }
        }
        public string AddMaintenance(Change proposed) {using(store.Lock()) {
            var session=store.Load();
            if(session.Phase!=ModePhase.Active||session.LoadedBackup)throw new InvalidOperationException("会话已开始恢复，不能追加关闭操作。");
            if(!backend.RecoveryReady(session)) {session.Phase=ModePhase.RestoreRequested;store.Save(session);throw new InvalidOperationException("恢复保护失联，停止追加操作。");}
            if((proposed.Kind!=ChangeKind.StopService&&proposed.Kind!=ChangeKind.CloseExplorer)||
                proposed.State!=ChangeState.Planned||proposed.Attempts!=0||proposed.Original!="Running"||proposed.Desired!="Stopped"||
                !session.Changes.Any(c=>c.Kind==proposed.Kind&&c.State==ChangeState.Applied&&c.Key.Equals(proposed.Key,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("持续管理仅限原计划中已停止的服务和桌面，不能关闭新启动的普通应用。");
            if(proposed.Kind==ChangeKind.StopService&&!session.Changes.Any(c=>c.Kind==ChangeKind.StopService&&c.State==ChangeState.Applied&&c.Key.Equals(proposed.Key,StringComparison.OrdinalIgnoreCase)&&ExtremePolicy.SameServiceImage(c.ExpectedImage,proposed.ExpectedImage,false)))throw new InvalidOperationException("服务程序身份已变化，拒绝持续停止替代程序。");
            int sameTarget=session.Changes.Count(c=>c.Kind==proposed.Kind&&c.Key.Equals(proposed.Key,StringComparison.OrdinalIgnoreCase));
            if(session.Changes.Count>=2048||sameTarget>=64) {session.Phase=ModePhase.RestoreRequested;store.Save(session);throw new InvalidOperationException("后台目标持续重启，达到重试上限，退出极限模式并恢复系统。");}
            // Copy only supported fields; caller-owned objects cannot alter the durable intent.
            var change=new Change {Kind=proposed.Kind,Key=proposed.Key,Original=proposed.Original,Desired=proposed.Desired,ExpectedImage=proposed.ExpectedImage,ProcessCreation=proposed.ProcessCreation};
            session.Changes.Add(change);store.Save(session);return change.Id;
        }}
        public void RequestRestore() {using(store.Lock()) {var session=store.Load();if(session.Phase!=ModePhase.Restored){session.Phase=ModePhase.RestoreRequested;store.Save(session);}}}
        public bool Recover(RecoveryScope scope) {using(store.Lock()) {
            var session=store.Load();if(session.Phase==ModePhase.Restored)return true;
            session.Phase=ModePhase.Recovering;store.Save(session);
            bool skippedDesktopNeedsUser=false;
            foreach(var desktop in session.Changes.Where(c=>c.Kind==ChangeKind.CloseExplorer&&c.State==ChangeState.Skipped)){
                if(scope!=RecoveryScope.InteractiveUser){skippedDesktopNeedsUser=true;continue;}
                bool present=false;
                try{present=backend.IsRestored(desktop);}catch{}
                if(!present){desktop.State=ChangeState.Prepared;desktop.Error="退出时仍需核实并恢复原用户桌面";store.Save(session);}
            }
            foreach(var previous in session.Changes.Where(c=>c.Reversible&&c.State==ChangeState.Restored&&(!c.NeedsUser||scope==RecoveryScope.InteractiveUser))) {
                bool actual=false;try{actual=backend.IsRestored(previous);}catch{}
                if(!actual){previous.State=ChangeState.RetryRequired;previous.Error="已恢复项目状态再次变化，正在重新恢复";store.Save(session);}
            }
            // Undo stopped dependants in reverse stop order; then system settings; then desktop.
            var order=session.Changes.AsEnumerable().Reverse().OrderBy(c=>c.Kind==ChangeKind.StopService?0:c.Kind==ChangeKind.PowerScheme?1:c.Kind==ChangeKind.ShellRestartPolicy?2:c.Kind==ChangeKind.CloseExplorer?3:4).ToArray();
            bool failed=false,deferred=skippedDesktopNeedsUser;
            foreach(var change in order) {
                if(change.State==ChangeState.Restored||change.State==ChangeState.Skipped||change.State==ChangeState.CloseRequested)continue;
                if(change.State==ChangeState.Planned){change.State=ChangeState.Skipped;store.Save(session);continue;}
                if(!change.Reversible){change.State=ChangeState.Restored;change.Error="普通应用按用户要求保持关闭";store.Save(session);continue;}
                if(change.NeedsUser && scope!=RecoveryScope.InteractiveUser){deferred=true;continue;}
                change.Attempts++;store.Save(session);
                try {backend.Restore(change);if(!backend.IsRestored(change))throw new InvalidOperationException("恢复后的实际状态未通过核实");change.State=ChangeState.Restored;change.Error="";}
                catch(ChangeExpiredException error){change.State=change.Kind==ChangeKind.StopService?ChangeState.Skipped:ChangeState.RetryRequired;change.Error=error.Message;failed|=change.Kind!=ChangeKind.StopService;}
                catch(Exception error){change.State=ChangeState.RetryRequired;change.Error=error.Message.Substring(0,Math.Min(4096,error.Message.Length));failed=true;}
                store.Save(session);
            }
            // Starting a later service or desktop can change an earlier restored item.
            // Verify the whole restored set again before declaring the session complete.
            foreach(var change in session.Changes.Where(c=>c.Reversible&&(c.State==ChangeState.Restored||(c.Kind==ChangeKind.CloseExplorer&&c.State==ChangeState.Skipped))&&(!c.NeedsUser||scope==RecoveryScope.InteractiveUser))) {
                try {if(!backend.IsRestored(change))throw new InvalidOperationException("整体复核发现原有状态缺失，继续恢复");}
                catch(ChangeExpiredException error){change.State=change.Kind==ChangeKind.StopService?ChangeState.Skipped:ChangeState.RetryRequired;change.Error=error.Message;failed|=change.Kind!=ChangeKind.StopService;store.Save(session);}
                catch(Exception error){change.State=ChangeState.RetryRequired;change.Error=error.Message.Substring(0,Math.Min(4096,error.Message.Length));failed=true;store.Save(session);}
            }
            session.Phase=failed?ModePhase.RecoveryFailed:deferred?ModePhase.AwaitingUser:ModePhase.Restored;store.Save(session);return session.Phase==ModePhase.Restored;
        }}
        public bool ShouldRecover() {using(store.Lock()) {var session=store.Load();
            if(session.Phase==ModePhase.Preparing&&!session.LoadedBackup&&backend.OwnerAlive(session)&&session.CreatedUtc>0&&DateTime.UtcNow.ToFileTimeUtc()-session.CreatedUtc<TimeSpan.FromSeconds(60).Ticks)return false;
            return session.Phase!=ModePhase.Restored && ((session.Phase!=ModePhase.Active&&session.Phase!=ModePhase.Preparing) || !backend.OwnerAlive(session)||!backend.RecoveryReady(session));
        }}
        public RecoveryPoll Poll(RecoveryScope scope) {
            try {
                using(store.Lock())if(store.Load().Phase==ModePhase.Restored)return RecoveryPoll.Complete;
                if(!ShouldRecover())return RecoveryPoll.Idle;
                return Recover(scope)?RecoveryPoll.Complete:RecoveryPoll.Pending;
            }catch(JournalBusyException){return RecoveryPoll.Busy;}
        }
    }
}
