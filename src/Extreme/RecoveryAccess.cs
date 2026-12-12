using System;
using System.Security.AccessControl;
using System.Security.Principal;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace MemoryCare.Extreme {
    public static class RecoveryAccess {
        static readonly XNamespace TaskSchema="http://schemas.microsoft.com/windows/2004/02/mit/task";

        public static string TaskPrincipalAccount(XElement task) {
            var principal=task.Elements(TaskSchema+"Principals").Elements(TaskSchema+"Principal").Single();
            return (string)principal.Element(TaskSchema+"UserId");
        }
        public static bool HasUserLogonTrigger(XElement task,string expectedSid) {
            var triggers=task.Elements(TaskSchema+"Triggers").Elements(TaskSchema+"LogonTrigger");
            // Task Scheduler enables triggers by default when Enabled is absent from the definition.
            return triggers.Any(t=>((bool?)t.Element(TaskSchema+"Enabled")??true)
                &&TaskAccountMatches((string)t.Element(TaskSchema+"UserId"),expectedSid));
        }
        public static bool TaskAccountMatches(string account,string expectedSid){
            try{
                SecurityIdentifier actual;
                if(string.Equals(account,"SYSTEM",StringComparison.OrdinalIgnoreCase))actual=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
                else if(account!=null&&account.StartsWith("S-1-",StringComparison.OrdinalIgnoreCase))actual=new SecurityIdentifier(account);
                else actual=(SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier));
                return actual.Equals(new SecurityIdentifier(expectedSid));
            }catch(ArgumentException){return false;}catch(IdentityNotMappedException){return false;}
        }
        public static bool TrustedRecoveryDescriptor(string descriptor) {
            try {
                var security=new RawSecurityDescriptor(descriptor);var admin=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);var system=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
                if(security.Owner==null||(!security.Owner.Equals(admin)&&!security.Owner.Equals(system))||security.DiscretionaryAcl==null)return false;
                bool adminFull=false,systemFull=false;
                int writes=(int)(FileSystemRights.Write|FileSystemRights.Delete|FileSystemRights.DeleteSubdirectoriesAndFiles|FileSystemRights.ChangePermissions|FileSystemRights.TakeOwnership);
                foreach(GenericAce entry in security.DiscretionaryAcl){var ace=entry as CommonAce;if(ace==null||ace.IsCallback||ace.AceQualifier!=AceQualifier.AccessAllowed)return false;bool trusted=ace.SecurityIdentifier.Equals(admin)||ace.SecurityIdentifier.Equals(system);if(!trusted&&((ace.AccessMask&writes)!=0||(ace.AccessMask&unchecked((int)0x50000000))!=0))return false;bool full=(ace.AccessMask&0x001F01FF)==0x001F01FF||(ace.AccessMask&0x10000000)!=0;if(full&&ace.SecurityIdentifier.Equals(admin))adminFull=true;if(full&&ace.SecurityIdentifier.Equals(system))systemFull=true;}
                return adminFull&&systemFull;
            }catch(ArgumentException){return false;}
        }
        public static bool ServiceStopRefused(Exception error) {
            var native=error as System.ComponentModel.Win32Exception;
            if(native==null&&error is InvalidOperationException)native=error.InnerException as System.ComponentModel.Win32Exception;
            return native!=null&&(native.NativeErrorCode==5||native.NativeErrorCode==1061||native.NativeErrorCode==1062);
        }
        public static bool MissingTaskObject(Exception error) {
            var com=error as COMException;
            return error is FileNotFoundException||error is DirectoryNotFoundException||(com!=null&&(com.ErrorCode==unchecked((int)0x80070002)||com.ErrorCode==unchecked((int)0x80070003)));
        }
        public static bool TrustedTaskDescriptor(string descriptor) {
            try {
                var security=new RawSecurityDescriptor(descriptor);
                var admin=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);
                var system=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
                if(security.Owner==null||(!security.Owner.Equals(admin)&&!security.Owner.Equals(system))||security.DiscretionaryAcl==null)return false;
                bool adminFull=false,systemFull=false;
                foreach(GenericAce entry in security.DiscretionaryAcl) {
                    var ace=entry as CommonAce;
                    // Reject unknown/object/callback/deny entries rather than assuming that
                    // an unfamiliar ACL cannot grant access or prevent recovery execution.
                    if(ace==null||ace.IsCallback||ace.AceQualifier!=AceQualifier.AccessAllowed||(!ace.SecurityIdentifier.Equals(admin)&&!ace.SecurityIdentifier.Equals(system)))return false;
                    bool full=(ace.AccessMask&0x001F01FF)==0x001F01FF||(ace.AccessMask&0x10000000)!=0;
                    if(full&&ace.SecurityIdentifier.Equals(admin))adminFull=true;
                    if(full&&ace.SecurityIdentifier.Equals(system))systemFull=true;
                }
                return adminFull&&systemFull;
            }catch(ArgumentException){return false;}
        }
    }
}
