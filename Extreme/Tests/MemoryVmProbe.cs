using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Win32;
using MemoryCare;
using MemoryCare.Extreme;

// Actual production memory APIs, restricted to the explicitly marked guest.
internal static class MemoryVmProbe {
    static readonly string[] Required={"Audiosrv","AudioEndpointBuilder","RpcSs","Dhcp","Dnscache","BFE","MpsSvc","WinDefend","Schedule","Winmgmt"};
    static string Hash(byte[] value){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(value)).Replace("-","");}
    static XElement Services(){var root=new XElement("Services");foreach(string name in Required)using(var service=new ServiceController(name))root.Add(new XElement("Service",new XAttribute("name",name),new XAttribute("running",service.Status==ServiceControllerStatus.Running)));root.SetAttributeValue("passed",root.Elements().All(e=>(bool)e.Attribute("running")));return root;}
    static XElement Network(string chosen=null){
        var result=new XElement("Network");bool ok=false;string error="";
        foreach(string uri in chosen==null?new[]{"https://www.bing.com/","https://www.microsoft.com/"}:new[]{chosen}){
            if(uri!="https://www.bing.com/"&&uri!="https://www.microsoft.com/")throw new InvalidDataException("Unexpected endpoint.");
            try{if(Dns.GetHostAddresses(new Uri(uri).Host).Length==0)continue;ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;var request=(HttpWebRequest)WebRequest.Create(uri);request.Method="HEAD";request.Proxy=null;request.Timeout=15000;request.ReadWriteTimeout=15000;request.KeepAlive=false;request.UserAgent="MemoryCare isolated memory API check/1.0";
                try{using(var response=(HttpWebResponse)request.GetResponse())result.SetAttributeValue("status",(int)response.StatusCode);}
                catch(WebException web){using(var response=web.Response as HttpWebResponse){if(response==null)throw;result.SetAttributeValue("status",(int)response.StatusCode);}}
                result.SetAttributeValue("uri",uri);ok=true;break;
            }catch(Exception e){error=e.Message;}
        }
        result.SetAttributeValue("passed",ok);if(!ok)result.SetAttributeValue("error",error);return result;
    }
    static ulong WorkingSet(Process process){process.Refresh();return (ulong)process.WorkingSet64;}
    static string Verify(StreamWriter writer,StreamReader reader){writer.WriteLine("VERIFY");string response=reader.ReadLine();if(response!="VALID")throw new InvalidDataException("Child memory integrity response: "+response);return response;}
    [STAThread]static int Main(string[] args){
        if(!ExtremeVmGate.Allowed()||!Native.Admin)return 3;
        if(args.Length==2&&args[0]=="--sentinel")return Sentinel(args[1]);
        if(args.Length!=1)return 2;
        string root=Path.GetFullPath(args[0]);if(root.StartsWith(@"\\"))return 3;
        Directory.CreateDirectory(root);if(Directory.EnumerateFileSystemEntries(root).Any())return 2;
        var report=new XElement("MemoryApiVerification",new XAttribute("passed",false));string registryPath=@"Software\MemoryCareLab\MemoryProbe-"+Guid.NewGuid().ToString("N");string marker=Guid.NewGuid().ToString("N");Process child=null;bool passed=true;
        try{
            var services=Services();var network=Network();report.Add(new XElement("Baseline",services,network));if(!(bool)services.Attribute("passed")||!(bool)network.Attribute("passed"))throw new InvalidOperationException("Baseline services/network must be healthy before system-wide requests.");
            using(var key=Registry.CurrentUser.CreateSubKey(registryPath)){key.SetValue("Sentinel",marker,RegistryValueKind.String);}
            var fileBytes=new byte[32*1024*1024];for(int i=0;i<fileBytes.Length;i++)fileBytes[i]=(byte)(i%251);string expectedFile=Hash(fileBytes),file=Path.Combine(root,"cache-write.bin");File.WriteAllBytes(file,fileBytes);fileBytes=null;
            string pipe="MemoryCareMemoryLab-"+Guid.NewGuid().ToString("N");
            using(var server=new NamedPipeServerStream(pipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous)){
                child=Process.Start(new ProcessStartInfo(typeof(MemoryVmProbe).Assembly.Location,"--sentinel "+pipe){UseShellExecute=false,CreateNoWindow=true});
                var connection=server.BeginWaitForConnection(null,null);if(!connection.AsyncWaitHandle.WaitOne(10000))throw new System.TimeoutException("Sentinel connection timed out.");server.EndWaitForConnection(connection);
                using(var reader=new StreamReader(server))using(var writer=new StreamWriter(server){AutoFlush=true}){
                    if(reader.ReadLine()!="READY")throw new InvalidOperationException("Sentinel was not ready.");long created=NativeTime(child);Thread.Sleep(1000);
                    using(var foreground=new Native.ForegroundTracker()){
                        var selected=Enumerable.Repeat(true,6).ToArray();
                        var sixResults=SmartCoordinator.Run(selected,false,false,Native.Admin,(index,token)=>Task.Factory.StartNew(()=>{
                            var stage=new XElement("Stage",new XAttribute("index",index),new XAttribute("name",SmartCoordinator.Names[index]),new XAttribute("workingSetBefore",WorkingSet(child)));
                            bool success=false;string message="";
                            try{message=index==0?Native.Trim(child.Id,created,"",token,child.MainModule.FileName):Native.ExecuteAdvanced(index==1?0:index==2?1:index==3?4:index==4?5:6,index==3?@"C:\":null,true);success=!message.StartsWith("跳过",StringComparison.Ordinal);}
                            catch(Exception e){message=e.GetType().Name+": "+e.Message;}
                            stage.Add(new XAttribute("apiSucceeded",success),new XAttribute("workingSetAfterRequest",WorkingSet(child)),new XElement("ApiResult",message));
                            bool data=false,registry=false,disk=false;try{Verify(writer,reader);data=true;using(var key=Registry.CurrentUser.OpenSubKey(registryPath))registry=key!=null&&(string)key.GetValue("Sentinel")==marker;disk=Hash(File.ReadAllBytes(file))==expectedFile;}catch(Exception e){stage.Add(new XElement("IntegrityError",e.Message));}
                            var health=Services();stage.Add(new XAttribute("memoryIntact",data),new XAttribute("registryIntact",registry),new XAttribute("fileIntact",disk),new XAttribute("workingSetAfterIntegrityRead",WorkingSet(child)),health);bool ok=success&&data&&registry&&disk&&(bool)health.Attribute("passed");stage.SetAttributeValue("passed",ok);report.Add(stage);passed&=ok;new XDocument(report).Save(Path.Combine(root,"memory-api-results.xml"));
                            return StageResult.Make(index,success?StageState.Completed:StageState.Failed,message);
                        }),update=>{},CancellationToken.None).GetAwaiter().GetResult();
                        passed&=sixResults.Count==6&&sixResults.All(r=>r.State==StageState.Completed)&&report.Elements("Stage").Count()==6;
                    }
                    foreach(int operation in new[]{3,2}){
                        var extra=new XElement("AdditionalApi",new XAttribute("operation",operation),new XAttribute("name",operation==3?"System file cache working set":"Full standby list"));bool ok=false;try{extra.Add(new XElement("ApiResult",Native.ExecuteAdvanced(operation,null,true)));Verify(writer,reader);ok=Hash(File.ReadAllBytes(file))==expectedFile;using(var key=Registry.CurrentUser.OpenSubKey(registryPath))ok&=key!=null&&(string)key.GetValue("Sentinel")==marker;}catch(Exception e){extra.Add(new XElement("Error",e.GetType().Name+": "+e.Message));}extra.SetAttributeValue("passed",ok);report.Add(extra);passed&=ok;
                    }
                    var finalServices=Services();var finalNetwork=Network((string)network.Attribute("uri"));report.Add(finalServices,finalNetwork);passed&=(bool)finalServices.Attribute("passed")&&(bool)finalNetwork.Attribute("passed");writer.WriteLine("EXIT");
                    if(!child.WaitForExit(10000)||child.ExitCode!=0)throw new InvalidOperationException("Sentinel did not exit with its data intact.");
                    report.Add(new XElement("SentinelExit",new XAttribute("code",child.ExitCode),new XAttribute("passed",true)));
                }
            }
        }catch(Exception e){passed=false;report.Add(new XElement("HarnessError",e.ToString()));}
        finally{if(child!=null){try{if(!child.HasExited)child.Kill();}catch{}child.Dispose();}try{Registry.CurrentUser.DeleteSubKey(registryPath,false);}catch{}report.SetAttributeValue("passed",passed);new XDocument(report).Save(Path.Combine(root,"memory-api-results.xml"));}
        return passed?0:1;
    }
    static long NativeTime(Process process){return process.StartTime.ToUniversalTime().ToFileTimeUtc();}
    static int Sentinel(string pipe){
        var first=new byte[96*1024*1024];for(int i=0;i<first.Length;i++)first[i]=(byte)(i%251);var second=(byte[])first.Clone();string expected=Hash(first);
        using(var client=new NamedPipeClientStream(".",pipe,PipeDirection.InOut)){client.Connect(10000);using(var reader=new StreamReader(client))using(var writer=new StreamWriter(client){AutoFlush=true}){
            writer.WriteLine("READY");string command;while((command=reader.ReadLine())!=null){if(command=="EXIT")break;if(command!="VERIFY")return 2;bool valid=Hash(first)==expected&&Hash(second)==expected;byte original=first[12345];first[12345]^=1;valid&=second[12345]==original;first[12345]=original;writer.WriteLine(valid?"VALID":"CORRUPTED");if(!valid)return 5;}
        }}GC.KeepAlive(first);GC.KeepAlive(second);return Hash(first)==expected&&Hash(second)==expected?0:5;
    }
}
