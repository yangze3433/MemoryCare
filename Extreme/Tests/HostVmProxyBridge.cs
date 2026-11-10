using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

// Lab infrastructure only. Never linked into MemoryCare or its recovery helper.
// Binds only the Default Switch address and accepts one exact guest IP.
internal static class HostVmProxyBridge {
    static int Main(string[] args){
        if(args.Length!=7)return 3;
        IPAddress listen,guest;int port,pid;long creation;
        if(!IPAddress.TryParse(args[0],out listen)||!IPAddress.TryParse(args[1],out guest)||listen.AddressFamily!=AddressFamily.InterNetwork||guest.AddressFamily!=AddressFamily.InterNetwork||!int.TryParse(args[2],out port)||port<46000||port>=47000||!int.TryParse(args[3],out pid)||!long.TryParse(args[4],out creation)||!Regex.IsMatch(args[5],"^MemoryCareVmProxy-[a-f0-9]{32}$"))return 3;
        if(!NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.Name.Equals("vEthernet (Default Switch)",StringComparison.OrdinalIgnoreCase)&&n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(listen))))return 3;
        string rule=args[5],ready=Path.GetFullPath(args[6]);var clients=new List<TcpClient>();var jobs=new List<Task>();var clock=Stopwatch.StartNew();var listener=new TcpListener(listen,port);
        try{
            using(var proxy=Process.GetProcessById(pid)){
                if(proxy.StartTime.ToUniversalTime().Ticks!=creation||proxy.HasExited||!proxy.ProcessName.Equals("fireflyCore",StringComparison.OrdinalIgnoreCase))return 3;
                listener.Start(4);
                new XDocument(new XElement("Bridge",new XAttribute("pid",Process.GetCurrentProcess().Id),new XAttribute("creation",Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks),new XAttribute("listen",listen),new XAttribute("guest",guest),new XAttribute("port",port),new XAttribute("rule",rule),new XAttribute("maximumSeconds",900))).Save(ready);
                while(clock.Elapsed.TotalSeconds<900&&!proxy.HasExited){
                    if(File.Exists(ready+".stop")&&File.ReadAllText(ready+".stop").Trim()==rule)break;
                    jobs.RemoveAll(t=>t.IsCompleted);
                    if(!listener.Pending()){Thread.Sleep(100);continue;}
                    var client=listener.AcceptTcpClient();
                    if(!((IPEndPoint)client.Client.RemoteEndPoint).Address.Equals(guest)||jobs.Count>=4){client.Close();continue;}
                    clients.Add(client);
                    jobs.Add(Task.Run(async delegate {
                        using(client)using(var upstream=new TcpClient(AddressFamily.InterNetwork))try{
                            await upstream.ConnectAsync(IPAddress.Loopback,7892);
                            using(var incoming=client.GetStream())using(var outgoing=upstream.GetStream())await Task.WhenAny(incoming.CopyToAsync(outgoing),outgoing.CopyToAsync(incoming),Task.Delay(60000));
                        }catch(IOException){}catch(SocketException){}catch(ObjectDisposedException){}
                    }));
                }
            }
            return 0;
        }catch(Exception error){try{File.WriteAllText(ready+".error",error.ToString());}catch{}return 1;}
        finally{
            listener.Stop();foreach(var client in clients)try{client.Close();}catch{}
            // The caller also removes this exact rule. This fallback expires it
            // even when the orchestration process exits unexpectedly.
            try{var info=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"System32\WindowsPowerShell\v1.0\powershell.exe"),"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"Remove-NetFirewallRule -Name '"+rule+"' -ErrorAction SilentlyContinue\""){UseShellExecute=false,CreateNoWindow=true};using(var cleanup=Process.Start(info))cleanup.WaitForExit(10000);}catch{}
        }
    }
}
