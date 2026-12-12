using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using System.Xml;
using System.Xml.Linq;

namespace MemoryCare.Extreme {
    // Resolve only registered packages for the current user. Never infer trust from an EXE name.
    internal static class PackageImages {
        const int InsufficientBuffer=122;
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int PackageFamilyNameFromFullName(string full,ref uint length,StringBuilder family);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int GetPackagesByPackageFamily(string family,ref uint count,[Out] IntPtr[] names,ref uint length,IntPtr buffer);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int GetPackagePathByFullName(string full,ref uint length,StringBuilder path);

        static IEnumerable<string> FullNames(string family) {
            uint count=0,length=0;
            int status=GetPackagesByPackageFamily(family,ref count,null,ref length,IntPtr.Zero);
            if(status==0&&count==0)yield break;
            if(status!=InsufficientBuffer)throw new Win32Exception(status);
            var names=new IntPtr[count];
            IntPtr buffer=Marshal.AllocHGlobal(checked((int)length*2));
            try {
                status=GetPackagesByPackageFamily(family,ref count,names,ref length,buffer);
                if(status!=0)throw new Win32Exception(status);
                for(int i=0;i<count;i++)yield return Marshal.PtrToStringUni(names[i]);
            } finally {Marshal.FreeHGlobal(buffer);}
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name,uint access,FileShare share,IntPtr security,FileMode mode,uint attributes,IntPtr template);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder path,uint length,uint flags);

        // A WindowsApps junction and the path reported by the running process can be on different drives.
        static IEnumerable<string> Aliases(string image) {
            var path=new StringBuilder(32768);
            using(var file=CreateFile(image,0,FileShare.ReadWrite|FileShare.Delete,IntPtr.Zero,FileMode.Open,0,IntPtr.Zero)) {
                if(file.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
                uint count=GetFinalPathNameByHandle(file,path,(uint)path.Capacity,0);
                if(count==0)throw new Win32Exception(Marshal.GetLastWin32Error());
                if(count>=path.Capacity)throw new PathTooLongException(image);
            }
            string final=path.ToString();
            if(!final.StartsWith(@"\\?\",StringComparison.Ordinal)||final.Length<7||final[5]!=':')
                throw new InvalidDataException("白名单仅支持本地程序。");
            yield return image;
            yield return final.Substring(4);
        }
        internal static IEnumerable<string> Resolve(string image) {
            return InstalledImages(image).SelectMany(Aliases).Distinct(StringComparer.OrdinalIgnoreCase);
        }
        static IEnumerable<string> InstalledImages(string image) {
            if(File.Exists(image))yield return image;
            const string marker=@"\WindowsApps\";
            int start=image.IndexOf(marker,StringComparison.OrdinalIgnoreCase);
            if(start<0)yield break;
            start+=marker.Length;
            int end=image.IndexOf('\\',start);
            if(end<0)yield break;
            string full=image.Substring(start,end-start),relative=image.Substring(end+1);
            if(Path.IsPathRooted(relative)||relative.Contains(':'))yield break;
            var family=new StringBuilder(256);uint size=(uint)family.Capacity;
            int parsed=PackageFamilyNameFromFullName(full,ref size,family);
            if(parsed==87)yield break; // A plain path may also contain a WindowsApps folder.
            if(parsed!=0)throw new Win32Exception(parsed);
            foreach(string name in FullNames(family.ToString())) {
                size=0;
                int status=GetPackagePathByFullName(name,ref size,null);
                if(status!=InsufficientBuffer)throw new Win32Exception(status);
                var root=new StringBuilder(checked((int)size));
                status=GetPackagePathByFullName(name,ref size,root);
                if(status!=0)throw new Win32Exception(status);
                string candidate=Path.Combine(root.ToString(),relative);
                if(!string.Equals(candidate,image,StringComparison.OrdinalIgnoreCase)&&File.Exists(candidate))yield return candidate;
            }
        }
    }
    public sealed partial class ExtremePreferences {
        public const string FileName="extreme-whitelist.xml";
        public bool CloseExplorer=true,ForceApplications,StopOptionalServices=true;
        public readonly HashSet<string> WhiteImages=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> WhiteServices=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> ApprovedServices=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public ExtremePreferences Copy() {var copy=new ExtremePreferences {SavedFilePresent=SavedFilePresent,CloseExplorer=CloseExplorer,ForceApplications=ForceApplications,StopOptionalServices=StopOptionalServices};foreach(string path in WhiteImages)copy.WhiteImages.Add(path);foreach(string service in WhiteServices)copy.WhiteServices.Add(service);foreach(string service in ApprovedServices)copy.ApprovedServices.Add(service);return copy;}
        public bool SameSettings(ExtremePreferences other) {
            return SavedFilePresent==other.SavedFilePresent&&CloseExplorer==other.CloseExplorer&&StopOptionalServices==other.StopOptionalServices&&
                WhiteImages.SetEquals(other.WhiteImages)&&WhiteServices.SetEquals(other.WhiteServices)&&ApprovedServices.SetEquals(other.ApprovedServices);
        }
        public HashSet<string> ResolvedImages() {
            var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string image in WhiteImages) {
                var resolved=PackageImages.Resolve(image).ToArray();
                if(resolved.Length==0)throw new InvalidDataException("找不到白名单程序 "+Path.GetFileName(image)+"，请在自选白名单重新选择或移除失效路径。");
                result.UnionWith(resolved);
            }
            return result;
        }
        public bool SavedFilePresent {get;private set;}
        public static ExtremePreferences Load(string path) {
            var value=new ExtremePreferences();
            FileStream input;
            try {input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);}
            catch(FileNotFoundException){return value;}
            value.SavedFilePresent=true;
            using(input) {
            if(input.Length>256*1024)throw new InvalidDataException("极限模式白名单过大。");
            using(var reader=XmlReader.Create(input,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=256*1024})) {
                var root=XDocument.Load(reader).Root;if(root==null||root.Name!="ExtremePreferences"||(string)root.Attribute("version")!="1")throw new InvalidDataException("极限模式设置无效。");
                if(root.Elements().Any(e=>e.Name!="Application"&&e.Name!="Service"&&e.Name!="ApprovedService"||e.HasElements)||
                    root.Nodes().OfType<XText>().Any(e=>!string.IsNullOrWhiteSpace(e.Value)))
                    throw new InvalidDataException("白名单包含无法识别的项目。");
                value.CloseExplorer=(bool?)root.Attribute("closeExplorer")??true;value.StopOptionalServices=(bool?)root.Attribute("stopServices")??true;
                foreach(var item in root.Elements("Application")){string exe=(string)item;if(exe.Length<4||!char.IsLetter(exe[0])||exe[1]!=':'||exe[2]!='\\'||exe.IndexOf(':',2)>=0||!exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("白名单应用必须使用本地 EXE 完整路径。");value.WhiteImages.Add(Path.GetFullPath(exe));}
                foreach(var item in root.Elements("Service")){string name=(string)item;if(string.IsNullOrWhiteSpace(name)||name.Length>256||name.IndexOfAny(new[]{'\\','/','\0','\r','\n'})>=0)throw new InvalidDataException("服务白名单格式无效。");value.WhiteServices.Add(name);}
                foreach(var item in root.Elements("ApprovedService")){string name=(string)item;if(string.IsNullOrWhiteSpace(name)||name.Length>256||name.IndexOfAny(new[]{'\\','/','\0','\r','\n'})>=0)throw new InvalidDataException("服务允许名单格式无效。");value.ApprovedServices.Add(name);}
            }
            }
            return value;
        }
        public void Save(string path) {
            var root=new XElement("ExtremePreferences",new XAttribute("version","1"),new XAttribute("closeExplorer",CloseExplorer),new XAttribute("stopServices",StopOptionalServices),WhiteImages.OrderBy(x=>x).Select(x=>new XElement("Application",x)),WhiteServices.OrderBy(x=>x).Select(x=>new XElement("Service",x)),ApprovedServices.OrderBy(x=>x).Select(x=>new XElement("ApprovedService",x)));
            string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var buffer=new MemoryStream()){
                    new XDocument(root).Save(buffer);if(buffer.Length>256*1024)throw new InvalidDataException("自选设置超过 256 KB，原设置未更改。");
                    using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)){buffer.Position=0;buffer.CopyTo(output);output.Flush(true);}
                }
                Load(temporary);if(File.Exists(path))File.Replace(temporary,path,null);else File.Move(temporary,path);
                SavedFilePresent=true;
            }finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
    }
}
