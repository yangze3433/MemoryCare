using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using System.Xml.Linq;

namespace MemoryCare.Extreme {
    public static class RecoverySetup {
        public static readonly string DataRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"MemoryCareRecovery");
        public static readonly string SessionsRoot=Path.Combine(DataRoot,"Sessions");
        const string TaskFolder=@"\MemoryCareRecovery";
        const string SystemTask="SystemRecovery";
        const string TaskSecurity="O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)";
        static readonly SecurityIdentifier AdminSid=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),SystemSid=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
        sealed class SetupGate : IDisposable {readonly Mutex mutex;bool held;public SetupGate(){mutex=new Mutex(false,"Global\\MemoryCareRecoverySetup");try{held=mutex.WaitOne(TimeSpan.FromSeconds(30));}catch(AbandonedMutexException){held=true;}if(!held){mutex.Dispose();throw new IOException("恢复组件正在配置，请稍后重试。");}}public void Dispose(){if(held){mutex.ReleaseMutex();held=false;}mutex.Dispose();}}
        public static IDisposable LockSetup() {return new SetupGate();}
        public static void RejectReparse(string path) {
            string current=Path.GetFullPath(path);
            while(!string.IsNullOrEmpty(current)){if((Directory.Exists(current)||File.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("恢复目录不能使用符号链接或重解析点。");current=Path.GetDirectoryName(current);}
        }
        static void SecureDirectory(string path,string userSid,bool publicRead) {
            RejectReparse(path);
            var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);
            var admin=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);var system=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
            acl.SetOwner(admin);var inheritance=InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit;
            acl.AddAccessRule(new FileSystemAccessRule(admin,FileSystemRights.FullControl,inheritance,PropagationFlags.None,AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(system,FileSystemRights.FullControl,inheritance,PropagationFlags.None,AccessControlType.Allow));
            if(publicRead)acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid,null),FileSystemRights.ReadAndExecute,inheritance,PropagationFlags.None,AccessControlType.Allow));
            else if(!string.IsNullOrEmpty(userSid))acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(userSid),FileSystemRights.ReadAndExecute,inheritance,PropagationFlags.None,AccessControlType.Allow));
            if(!Directory.Exists(path))Directory.CreateDirectory(path,acl);
            AssertTrusted(Directory.GetAccessControl(path,AccessControlSections.Owner|AccessControlSections.Access));
        }
        static void AssertTrusted(FileSystemSecurity acl) {
            if(!RecoveryAccess.TrustedRecoveryDescriptor(acl.GetSecurityDescriptorSddlForm(AccessControlSections.Owner|AccessControlSections.Access)))throw new UnauthorizedAccessException("恢复文件权限不完整：必须允许 SYSTEM 和管理员完整访问，并禁止普通用户写入。");
            var owner=(SecurityIdentifier)acl.GetOwner(typeof(SecurityIdentifier));if(!owner.Equals(AdminSid)&&!owner.Equals(SystemSid))throw new UnauthorizedAccessException("恢复文件或目录由非管理员主体拥有，拒绝接管或使用。");
            FileSystemRights writes=FileSystemRights.Write|FileSystemRights.Delete|FileSystemRights.DeleteSubdirectoriesAndFiles|FileSystemRights.ChangePermissions|FileSystemRights.TakeOwnership;
            foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier)))if(rule.AccessControlType==AccessControlType.Allow&&(rule.FileSystemRights&writes)!=0&&!rule.IdentityReference.Equals(AdminSid)&&!rule.IdentityReference.Equals(SystemSid))throw new UnauthorizedAccessException("恢复文件或目录允许普通用户写入，拒绝使用。");
        }
        public static FileStream CreateSecureFile(string path,FileMode mode) {
            RejectReparse(path);string parent=Path.GetDirectoryName(Path.GetFullPath(path));var parentAcl=Directory.GetAccessControl(parent,AccessControlSections.Access|AccessControlSections.Owner);AssertTrusted(parentAcl);
            if(File.Exists(path))AssertTrusted(File.GetAccessControl(path,AccessControlSections.Access|AccessControlSections.Owner));
            var security=new FileSecurity();security.SetOwner(AdminSid);security.SetAccessRuleProtection(true,false);
            foreach(FileSystemAccessRule rule in parentAcl.GetAccessRules(true,true,typeof(SecurityIdentifier)))security.AddAccessRule(new FileSystemAccessRule(rule.IdentityReference,rule.FileSystemRights,rule.AccessControlType));
            return new FileStream(path,mode,FileSystemRights.Read|FileSystemRights.Write,FileShare.None,4096,FileOptions.WriteThrough,security);
        }
        public static string JournalPath(string id) {Guid guid;if(!Guid.TryParseExact(id,"N",out guid))throw new ArgumentException("会话标识无效。");string path=Path.Combine(SessionsRoot,id,"session.xml");RejectReparse(path);return path;}
        public static void CreateSessionDirectory(ModeSession session) {if(!ExtremeWindows.IsAdmin)throw new InvalidOperationException("恢复目录需要管理员权限。");SecureDirectory(DataRoot,null,true);SecureDirectory(SessionsRoot,null,true);SecureDirectory(Path.GetDirectoryName(JournalPath(session.Id)),session.UserSid,false);}
        static string Hash(byte[] bytes) {using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        public static string InstallEmbeddedHelper() {
            if(!ExtremeWindows.IsAdmin)throw new InvalidOperationException("恢复组件安装需要管理员权限。");
            byte[] image;using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("MemoryCare.Recovery.Image")) {
                if(stream==null)throw new InvalidOperationException("程序未包含独立恢复组件，拒绝进入极限模式。");using(var memory=new MemoryStream()){stream.CopyTo(memory);image=memory.ToArray();}
            }
            string hash=Hash(image);string parent=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"MemoryCareRecovery");SecureDirectory(parent,null,true);string folder=Path.Combine(parent,hash);SecureDirectory(folder,null,true);string executable=Path.Combine(folder,"MemoryCare.Recovery.exe");RejectReparse(executable);
            if(File.Exists(executable)){AssertTrusted(File.GetAccessControl(executable,AccessControlSections.Access|AccessControlSections.Owner));if(Hash(File.ReadAllBytes(executable))!=hash)throw new InvalidDataException("已安装恢复组件校验失败。");}
            else {using(var stream=CreateSecureFile(executable,FileMode.CreateNew)){stream.Write(image,0,image.Length);stream.Flush(true);}}
            return executable;
        }
        static dynamic Connect() {dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));service.Connect();return service;}
        static bool TrustedTaskSecurity(string descriptor) {return RecoveryAccess.TrustedTaskDescriptor(descriptor);}
        static dynamic Folder(dynamic service,bool create) {
            dynamic folder;try{folder=service.GetFolder(TaskFolder);}catch(Exception error){if(!create||!RecoveryAccess.MissingTaskObject(error))throw;folder=service.GetFolder(@"\").CreateFolder("MemoryCareRecovery",TaskSecurity);}
            if(!TrustedTaskSecurity((string)folder.GetSecurityDescriptor(7)))throw new UnauthorizedAccessException("恢复任务目录权限不可信，拒绝使用。");return folder;
        }
        static string UserTask(string sid) {return "UserRecovery-"+new SecurityIdentifier(sid).Value;}
        static string DesktopTask(string sid) {return "DesktopRecovery-"+new SecurityIdentifier(sid).Value;}
        static void AddPeriodicTrigger(dynamic definition) {
            dynamic trigger=definition.Triggers.Create(2);trigger.StartBoundary=DateTime.Now.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ss");trigger.DaysInterval=1;trigger.Repetition.Interval="PT1M";trigger.Repetition.Duration="P1D";trigger.Repetition.StopAtDurationEnd=false;
        }
        static dynamic Definition(dynamic service,string executable,bool system,string sid,bool desktop=false) {
            dynamic task=service.NewTask(0);task.RegistrationInfo.Description="MemoryCare 极限模式异常、重启和登录恢复；仅处理受保护目录中的未完成记录。";
            task.Settings.Enabled=true;task.Settings.StartWhenAvailable=true;task.Settings.DisallowStartIfOnBatteries=false;task.Settings.StopIfGoingOnBatteries=false;task.Settings.ExecutionTimeLimit="PT5M";task.Settings.MultipleInstances=2;task.Settings.RestartCount=3;task.Settings.RestartInterval="PT1M";
            task.Principal.UserId=system?"SYSTEM":sid;task.Principal.LogonType=system?5:3;task.Principal.RunLevel=desktop?0:1;
            if(!desktop){dynamic trigger=task.Triggers.Create(system?8:9);if(!system)trigger.UserId=sid;AddPeriodicTrigger(task);}
            dynamic action=task.Actions.Create(0);action.Path=executable;action.Arguments=desktop?"--desktop-worker":system?"--sweep-system":"--sweep-user";action.WorkingDirectory=Path.GetDirectoryName(executable);return task;
        }
        public static void RegisterTasks(string executable,string sid) {
            RejectReparse(executable);dynamic service=Connect();dynamic folder=Folder(service,true);
            // CREATE_OR_UPDATE | DONT_ADD_PRINCIPAL_ACE: preserve the explicit SY/BA-only ACL.
            folder.RegisterTaskDefinition(SystemTask,Definition(service,executable,true,sid),0x16,"SYSTEM",null,5,TaskSecurity);
            folder.RegisterTaskDefinition(UserTask(sid),Definition(service,executable,false,sid),0x16,sid,null,3,TaskSecurity);
            folder.RegisterTaskDefinition(DesktopTask(sid),Definition(service,executable,false,sid,true),0x16,sid,null,3,TaskSecurity);
            var problems=TaskProblems(executable,sid);if(problems.Length>0)throw new InvalidOperationException("恢复入口核验失败：\r\n"+string.Join("\r\n",problems));
        }
        public static bool TasksReady(string executable,string sid) {return TaskProblems(executable,sid).Length==0;}
        public static string[] TaskProblems(string executable,string sid) {
            var problems=new System.Collections.Generic.List<string>();
            try {
                RejectReparse(executable);if(!File.Exists(executable))return new[]{"恢复程序不存在："+executable};AssertTrusted(File.GetAccessControl(executable,AccessControlSections.Access|AccessControlSections.Owner));
                dynamic service=Connect();dynamic folder=Folder(service,false);
                foreach(string name in new[]{SystemTask,UserTask(sid),DesktopTask(sid)})try {
                    bool desktop=name==DesktopTask(sid),system=name==SystemTask;dynamic task=folder.GetTask(name);dynamic definition=task.Definition;
                    if(!task.Enabled)problems.Add(name+"：任务被禁用");
                    if(!TrustedTaskSecurity((string)task.GetSecurityDescriptor(7)))problems.Add(name+"：任务权限不满足 SYSTEM/管理员完整控制要求");
                    if(definition.Actions.Count!=1)problems.Add(name+"：执行动作数量应为 1，实际 "+definition.Actions.Count);
                    else {dynamic action=definition.Actions.Item(1);if(!string.Equals((string)action.Path,executable,StringComparison.OrdinalIgnoreCase))problems.Add(name+"：恢复程序路径不匹配，实际 "+(string)action.Path);if((string)action.Arguments!=(desktop?"--desktop-worker":system?"--sweep-system":"--sweep-user"))problems.Add(name+"：恢复参数不匹配");}
                    int expectedLevel=desktop?0:1,expectedLogon=system?5:3;
                    if((int)definition.Principal.RunLevel!=expectedLevel)problems.Add(name+"：运行权限级别不匹配，实际 "+definition.Principal.RunLevel+"，预期 "+expectedLevel);
                    if((int)definition.Principal.LogonType!=expectedLogon)problems.Add(name+"：登录类型不匹配，实际 "+definition.Principal.LogonType+"，预期 "+expectedLogon);
                    // COM can shorten a local SID to an unqualified name. The registered XML retains the identity.
                    var taskXml=XElement.Parse((string)definition.XmlText);
                    string user=RecoveryAccess.TaskPrincipalAccount(taskXml);
                    if(!RecoveryAccess.TaskAccountMatches(user,system?"S-1-5-18":sid))problems.Add(name+"：运行账号不匹配，实际 "+user+"，预期 "+(system?"S-1-5-18":sid));
                    if(desktop){if(definition.Triggers.Count!=0)problems.Add(name+"：桌面恢复任务不应包含自动触发器");}
                    else {
                        bool bootOrLogon=!system&&RecoveryAccess.HasUserLogonTrigger(taskXml,sid),periodic=false;
                        foreach(dynamic trigger in definition.Triggers){
                            if(!trigger.Enabled)continue;
                            if(system&&(int)trigger.Type==8)bootOrLogon=true;
                            if((int)trigger.Type==2&&(string)trigger.Repetition.Interval=="PT1M")periodic=true;
                        }
                        if(!bootOrLogon)problems.Add(name+"：缺少有效的"+(system?"开机":"当前用户登录")+"触发器");
                        if(!periodic)problems.Add(name+"：缺少每分钟兜底触发器");
                    }
                }catch(Exception error){problems.Add(name+"："+error.Message);}
            }catch(Exception error){problems.Add("恢复组件或任务目录："+error.Message);}
            return problems.ToArray();
        }
        public static string PrepareForTesting(string sid) {
            if(!ExtremeWindows.IsAdmin)throw new UnauthorizedAccessException("请以当前用户管理员身份打开后准备恢复入口。");
            if(sid!=ExtremeWindows.CurrentSid)throw new UnauthorizedAccessException("禁止为其他登录用户准备恢复入口。");
            using(LockSetup()) {
                if(HasPending())throw new InvalidOperationException("有待恢复项目，请先退出 / 重试恢复，不能覆盖恢复入口。");
                SecureDirectory(DataRoot,null,true);SecureDirectory(SessionsRoot,null,true);
                string helper=InstallEmbeddedHelper();RegisterTasks(helper,sid);return helper;
            }
        }
        static void RunUserTask(string sid,int session,bool desktop) {
            if(session<=0)throw new InvalidOperationException("恢复任务需要交互会话。");
            dynamic folder=Folder(Connect(),false);dynamic task=folder.GetTask(desktop?DesktopTask(sid):UserTask(sid));
            string executable=(string)task.Definition.Actions.Item(1).Path;
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"MemoryCareRecovery")+Path.DirectorySeparatorChar;
            if(!Path.GetFullPath(executable).StartsWith(root,StringComparison.OrdinalIgnoreCase)||!TasksReady(executable,sid))throw new UnauthorizedAccessException("恢复任务未通过完整核验。");
            task.RunEx(null,4,session,null);
        }
        public static void RunDesktopRecovery(string sid,int session) {RunUserTask(sid,session,true);}
        public static void RunInteractiveRecovery(string sid,int session) {RunUserTask(sid,session,false);}
        public static string[] Journals() {if(!Directory.Exists(SessionsRoot))return new string[0];RejectReparse(SessionsRoot);return Directory.GetDirectories(SessionsRoot).Where(folder=>{Guid id;return Guid.TryParseExact(Path.GetFileName(folder),"N",out id);}).Select(folder=>JournalPath(Path.GetFileName(folder))).Where(path=>File.Exists(path)||File.Exists(path+".bak")).ToArray();}
        public static bool HasPending() {foreach(string path in Journals())try {var store=new JournalStore(path,CreateSecureFile);using(var locked=store.Lock())if(store.Load().Phase!=ModePhase.Restored)return true;}catch{return true;}return false;}
        public static void RemoveTasksIfSafe() {
            using(LockSetup()) {
            if(HasPending())return;
            dynamic service=Connect();dynamic folder=Folder(service,false);dynamic tasks=folder.GetTasks(1);var names=new System.Collections.Generic.List<string>();foreach(dynamic task in tasks)names.Add((string)task.Name);
            foreach(string name in names)if(name==SystemTask||name.StartsWith("UserRecovery-S-1-",StringComparison.Ordinal)||name.StartsWith("DesktopRecovery-S-1-",StringComparison.Ordinal))folder.DeleteTask(name,0);
            }
        }
    }
}
