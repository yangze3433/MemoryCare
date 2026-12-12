using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.ServiceProcess;
using System.Threading;
using System.Xml.Linq;
using MemoryCare.Extreme;

internal static class VmFixtureChecks {
    internal const string Worker="MemoryCareLabWorker",KeptService="MemoryCareLabKept";
    internal static string ClosedImage {get{return Path.Combine(Path.GetDirectoryName(typeof(VmFixtureChecks).Assembly.Location),"MemoryCareLabFixture.exe");}}
    internal static string KeptImage {get{return Path.Combine(Path.GetDirectoryName(typeof(VmFixtureChecks).Assembly.Location),"MemoryCareLabKeptApp.exe");}}
    internal static XElement Network(string endpoint=null) {
        var allowed=new[]{"https://www.qq.com/","https://www.bing.com/","https://www.microsoft.com/"};
        if(endpoint!=null&&!allowed.Contains(endpoint))throw new InvalidDataException("Unexpected network test endpoint.");
        WebProxy proxy=null;string proxyPath=@"C:\MemoryCareLab\network-proxy.txt";
        if(File.Exists(proxyPath)){
            Uri address;string value=File.ReadAllText(proxyPath).Trim();
            if(!ExtremeVmGate.Allowed()||Environment.MachineName!="MEMCARE-TEST"||!Uri.TryCreate(value,UriKind.Absolute,out address)||address.Scheme!="http"||address.UserInfo!=""||address.Port<46000||address.Port>=47000)throw new InvalidDataException("Unexpected lab proxy configuration.");
            bool gateway=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().SelectMany(n=>n.GetIPProperties().GatewayAddresses).Any(a=>a.Address.ToString()==address.Host);
            if(!gateway)throw new InvalidDataException("Lab proxy must be on the existing guest gateway.");proxy=new WebProxy(address);
        }
        var trace=new XElement("Attempts");bool dns=false,http=false;int status=0;string error="",chosen=endpoint??allowed[0];
        foreach(string uri in endpoint==null?allowed:new[]{endpoint}) {
            chosen=uri;
            for(int attempt=0;attempt<2;attempt++) {
                dns=false;http=false;status=0;error="";
                try {
                    dns=Dns.GetHostAddresses(new Uri(uri).Host).Length>0;ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                    var request=(HttpWebRequest)WebRequest.Create(uri);request.Proxy=proxy;request.KeepAlive=false;request.UserAgent="MemoryCare isolated VM network check/1.0";request.Method="HEAD";request.Timeout=15000;request.ReadWriteTimeout=15000;
                    try{using(var response=(HttpWebResponse)request.GetResponse()){status=(int)response.StatusCode;http=true;}}
                    catch(WebException web){using(var response=web.Response as HttpWebResponse){if(response==null)throw;status=(int)response.StatusCode;http=true;}}
                }catch(Exception e){error=e.Message;}
                trace.Add(new XElement("Attempt",new XAttribute("uri",uri),new XAttribute("dns",dns),new XAttribute("https",http),new XAttribute("status",status),new XAttribute("error",error)));
                if(dns&&http)break;Thread.Sleep(500);
            }
            if(dns&&http)break;
        }
        return new XElement("Network",new XAttribute("uri",chosen),new XAttribute("proxy",proxy==null?"direct":proxy.Address.ToString()),new XAttribute("dns",dns),new XAttribute("https",http),new XAttribute("status",status),new XAttribute("error",error),trace);
    }
    internal static XElement Baseline() {
        foreach(string name in new[]{Worker,KeptService})using(var service=new ServiceController(name))if(service.Status!=ServiceControllerStatus.Running)throw new InvalidOperationException("Fixture service not running: "+name);
        var services=ExtremeWindows.Services();var processes=ExtremeWindows.Processes(services);
        var root=new XElement("Fixtures");int session=Process.GetCurrentProcess().SessionId;string sid=ExtremeWindows.CurrentSid;
        foreach(string image in new[]{ClosedImage,KeptImage}) {
            var matches=processes.Where(p=>p.Verified&&p.Session==session&&p.Sid==sid&&p.Image.Equals(image,StringComparison.OrdinalIgnoreCase)&&!p.ServiceHost).ToArray();
            if(matches.Length!=1)throw new InvalidOperationException("Expected exactly one interactive fixture: "+image);
            root.Add(new XElement("Application",new XAttribute("image",image),new XAttribute("pid",matches[0].Pid),new XAttribute("creation",matches[0].Creation),new XAttribute("kept",image==KeptImage)));
        }
        return root;
    }
    internal static XElement Observe(XElement baseline,bool during,bool reboot,bool reopened=false) {
        var result=new XElement("FixtureChecks");bool ok=true;
        foreach(string name in new[]{Worker,KeptService})using(var service=new ServiceController(name)) {
            bool expected=during&&name==Worker?service.Status==ServiceControllerStatus.Stopped:service.Status==ServiceControllerStatus.Running;
            result.Add(new XElement("Service",new XAttribute("name",name),new XAttribute("actual",service.Status),new XAttribute("passed",expected)));ok&=expected;
        }
        var services=ExtremeWindows.Services();var processes=ExtremeWindows.Processes(services);int current=Process.GetCurrentProcess().SessionId;
        foreach(var app in baseline.Element("Fixtures").Elements("Application")) {
            string image=(string)app.Attribute("image");bool kept=(bool)app.Attribute("kept");
            bool present=processes.Any(p=>p.Verified&&p.Session==current&&p.Sid==ExtremeWindows.CurrentSid&&p.Image.Equals(image,StringComparison.OrdinalIgnoreCase)&&!p.ServiceHost);
            bool expected=(kept||reopened)?present:!present;
            if(!kept&&reopened)expected&=!ExtremeWindows.Alive((int)app.Attribute("pid"),(long)app.Attribute("creation"));
            if(kept&&!reboot)expected&=ExtremeWindows.Alive((int)app.Attribute("pid"),(long)app.Attribute("creation"));
            result.Add(new XElement("Application",new XAttribute("image",image),new XAttribute("present",present),new XAttribute("passed",expected)));ok&=expected;
        }
        dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));scheduler.Connect();dynamic task=scheduler.GetFolder(@"\").GetTask("MemoryCareLab-ClosedApp");
        int code=(int)task.LastTaskResult;
        bool taskExpected=reopened?task.State==4:code==0;
        result.Add(new XElement("ClosedFixtureExit",new XAttribute("code",code),new XAttribute("passed",taskExpected)));ok&=taskExpected;
        result.SetAttributeValue("passed",ok);return result;
    }
    internal static void RestartTargets() {
        using(var service=new ServiceController(Worker)){if(service.Status!=ServiceControllerStatus.Stopped)throw new InvalidOperationException("Worker fixture was not stopped initially.");service.Start();service.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(15));}
        dynamic scheduler=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));scheduler.Connect();scheduler.GetFolder(@"\").GetTask("MemoryCareLab-ClosedApp").Run(null);
        var wait=Stopwatch.StartNew();while(wait.ElapsedMilliseconds<10000){var services=ExtremeWindows.Services();if(ExtremeWindows.Processes(services).Any(p=>p.Verified&&p.Session==Process.GetCurrentProcess().SessionId&&p.Image.Equals(ClosedImage,StringComparison.OrdinalIgnoreCase)&&!p.ServiceHost))return;Thread.Sleep(250);}
        throw new InvalidOperationException("Fixture did not restart; no maintenance coverage was exercised.");
    }
    internal static XElement ObserveInterrupted(XElement baseline){
        var result=Observe(baseline,false,false);
        var original=baseline.Element("Fixtures").Elements("Application").Single(a=>!(bool)a.Attribute("kept"));
        var matches=ExtremeWindows.Processes(ExtremeWindows.Services()).Where(p=>p.Verified&&p.Session==Process.GetCurrentProcess().SessionId&&p.Sid==ExtremeWindows.CurrentSid&&p.Image.Equals(ClosedImage,StringComparison.OrdinalIgnoreCase)&&!p.ServiceHost).ToArray();
        if(matches.Length>0){
            bool same=matches.Length==1&&matches[0].Pid==(int)original.Attribute("pid")&&matches[0].Creation==(long)original.Attribute("creation");
            var app=result.Elements("Application").Single(a=>(string)a.Attribute("image")==ClosedImage);app.SetAttributeValue("unchangedOriginal",same);app.SetAttributeValue("passed",same);
            var exit=result.Element("ClosedFixtureExit");exit.Name="OriginalFixtureStillRunning";exit.SetAttributeValue("taskResultDiagnosticOnly",true);exit.SetAttributeValue("passed",same);
        }
        result.SetAttributeValue("passed",result.Elements().All(e=>(bool?)e.Attribute("passed")==true));return result;
    }
}
