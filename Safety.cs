using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;

namespace MemoryCare {
    internal sealed class MemorySnapshot {
        internal ulong Total,Available,Commit,CommitLimit;
        internal uint Load;
        internal static MemorySnapshot Read() {
            var m=new Native.MemoryStatus {Length=(uint)Marshal.SizeOf(typeof(Native.MemoryStatus))};Native.Check(Native.GlobalMemoryStatusEx(ref m));
            var p=new Native.Performance {Size=(uint)Marshal.SizeOf(typeof(Native.Performance))};Native.Check(Native.GetPerformanceInfo(ref p,p.Size));
            return new MemorySnapshot {Total=m.Total,Available=m.Available,Load=m.Load,Commit=p.CommitTotal.ToUInt64()*p.PageSize.ToUInt64(),CommitLimit=p.CommitLimit.ToUInt64()*p.PageSize.ToUInt64()};
        }
    }
    internal static class SafePolicy {
        internal const ulong MiB=1048576,GiB=1073741824;
        internal static ulong PressureFloor(ulong total) {return Math.Max(512*MiB,Math.Min(2*GiB,total/10));}
        internal static ulong Target(ulong total) {return Math.Max(GiB,Math.Min(4*GiB,total/5));}
        internal static string BlockReason(MemorySnapshot memory) {
            if(memory==null || memory.Total==0 || memory.CommitLimit==0 || memory.Available>memory.Total || memory.Commit>memory.CommitLimit || memory.Load>100)return "无法可靠读取内存压力，停止整理";
            if(memory.Commit>=memory.CommitLimit*0.95)return "虚拟内存提交接近上限；请先保存任务并正常退出高占用应用";
            if(memory.Load<80 || memory.Available>=PressureFloor(memory.Total))return "当前可用物理内存充足，不建议整理";
            return null;
        }
        internal static string CandidateReason(string existing,string path,long workingSet,long creation,ICollection<string> allowed) {
            if(existing!=null)return existing;
            if(string.IsNullOrEmpty(path) || allowed==null || !allowed.Contains(path,StringComparer.OrdinalIgnoreCase))return "未加入明确允许的程序名单";
            if(workingSet<(long)(64*MiB))return "工作集不足 64 MB，无需整理";
            try {if(creation<=0 || DateTime.UtcNow-DateTime.FromFileTimeUtc(creation)<TimeSpan.FromMinutes(2))return "程序启动不足两分钟或身份时间异常";}catch(ArgumentOutOfRangeException) {return "身份时间异常";}
            return null;
        }
        internal static string StopReason(MemorySnapshot memory) {
            if(memory==null || memory.Total==0 || memory.CommitLimit==0 || memory.Available>memory.Total || memory.Commit>memory.CommitLimit)return "无法可靠读取内存状态";
            if(memory.Commit>=memory.CommitLimit*0.95)return "虚拟内存提交接近上限，停止整理";
            if(memory.Available>=Target(memory.Total))return "已达到可用内存目标，停止整理";
            return null;
        }
    }
    internal sealed class Preferences {
        internal string Protected="";
        internal bool AutoEnabled,AutoGlobals,SmartAllowList,FullStandby,Notify=true,AutoPressureOnly=true;
        internal int AutoMode=1,AutoThreshold=80,AutoMinutes=15;
        internal int AutoSustainSeconds=30,AutoCooldownMinutes=5;
        internal string FlushVolume=Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        internal bool[] Stages={true,true,true,true,true,true};
        internal readonly HashSet<string> Allowed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        
        internal Preferences Copy() {var copy=new Preferences {Protected=Protected,AutoEnabled=AutoEnabled,AutoGlobals=AutoGlobals,SmartAllowList=SmartAllowList,FullStandby=FullStandby,Notify=Notify,AutoPressureOnly=AutoPressureOnly,AutoMode=AutoMode,AutoThreshold=AutoThreshold,AutoMinutes=AutoMinutes,AutoSustainSeconds=AutoSustainSeconds,AutoCooldownMinutes=AutoCooldownMinutes,FlushVolume=FlushVolume,Stages=(bool[])Stages.Clone()};foreach(string item in Allowed)copy.Allowed.Add(item);return copy;}
        internal static Preferences Load(string path) {
            var result=new Preferences();
            FileStream input;
            try {input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);}
            catch(FileNotFoundException){return result;}
            using(input) {
            if(input.Length>65536)throw new InvalidDataException("设置文件过大。");
            using(var reader=XmlReader.Create(input,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536})) {
                var doc=XDocument.Load(reader);
                if(doc.Root==null || doc.Root.Name!="MemoryCarePreferences" || (string)doc.Root.Attribute("version")!="1")throw new InvalidDataException("设置文件格式不受支持。");
                result.Protected=(string)doc.Root.Element("Protected")??"";
                var auto=doc.Root.Element("Automatic");
                if(auto!=null) {
                    result.AutoEnabled=(bool?)auto.Attribute("enabled")??false;result.AutoGlobals=(bool?)auto.Attribute("systemOperations")??false;
                    result.AutoMode=(int?)auto.Attribute("mode")??1;result.AutoThreshold=(int?)auto.Attribute("threshold")??80;result.AutoMinutes=(int?)auto.Attribute("minutes")??15;
                    result.AutoSustainSeconds=(int?)auto.Attribute("sustainSeconds")??0;result.AutoCooldownMinutes=(int?)auto.Attribute("cooldownMinutes")??5;
                    result.AutoPressureOnly=(bool?)auto.Attribute("pressureOnly")??true;result.Notify=(bool?)auto.Attribute("notify")??true;
                    if(result.AutoMode<0||result.AutoMode>2||!new[]{30,40,50,60,70,75,80,85,90,95,100}.Contains(result.AutoThreshold)||!new[]{1,3,5,10,15,20,30,60}.Contains(result.AutoMinutes)||!new[]{0,15,30,60,120}.Contains(result.AutoSustainSeconds)||!new[]{1,3,5,10,15,30}.Contains(result.AutoCooldownMinutes))throw new InvalidDataException("自动清理参数不受支持。");
                }
                var smart=doc.Root.Element("Smart");if(smart!=null) {
                    result.SmartAllowList=(bool?)smart.Attribute("allowListOnly")??false;result.FullStandby=(bool?)smart.Attribute("fullStandby")??false;
                    result.FlushVolume=(string)smart.Attribute("volume")??result.FlushVolume;
                    if(result.FlushVolume!="ALL_FIXED" && (result.FlushVolume.Length!=3 || !char.IsLetter(result.FlushVolume[0]) || result.FlushVolume[1]!=':' || result.FlushVolume[2]!='\\'))throw new InvalidDataException("缓存磁盘格式无效。");
                    string selected=(string)smart.Attribute("stages")??"111111";if(selected.Length!=6 || selected.Any(c=>c!='0'&&c!='1'))throw new InvalidDataException("清理项目格式无效。");result.Stages=selected.Select(c=>c=='1').ToArray();
                }
                foreach(var node in doc.Root.Elements("Allowed")) {
                    string full=(string)node;
                    if(!Path.IsPathRooted(full) || full.StartsWith(@"\\") || !full.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("允许名单必须包含本地程序的完整路径。");
                    result.Allowed.Add(Path.GetFullPath(full));
                }
            }
            }
            return result;
        }
        internal void Save(string path) {
            var doc=new XDocument(new XElement("MemoryCarePreferences",new XAttribute("version","1"),new XElement("Protected",Protected),
                new XElement("Automatic",new XAttribute("enabled",AutoEnabled),new XAttribute("systemOperations",AutoGlobals),new XAttribute("mode",AutoMode),new XAttribute("threshold",AutoThreshold),new XAttribute("minutes",AutoMinutes),new XAttribute("sustainSeconds",AutoSustainSeconds),new XAttribute("cooldownMinutes",AutoCooldownMinutes),new XAttribute("pressureOnly",AutoPressureOnly),new XAttribute("notify",Notify)),
                new XElement("Smart",new XAttribute("allowListOnly",SmartAllowList),new XAttribute("fullStandby",FullStandby),new XAttribute("volume",FlushVolume),new XAttribute("stages",new string(Stages.Select(x=>x?'1':'0').ToArray()))),Allowed.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).Select(x=>new XElement("Allowed",x))));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using(var buffer=new MemoryStream()){
                    doc.Save(buffer);if(buffer.Length>65536)throw new InvalidDataException("设置超过 64 KB，原设置未更改。");
                    using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.WriteThrough)){buffer.Position=0;buffer.CopyTo(output);output.Flush(true);}
                }
                Load(temp); // Never publish settings this version cannot read back.
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }
            finally {if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
