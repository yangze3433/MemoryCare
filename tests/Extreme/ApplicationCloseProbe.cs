using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

// Exercises only disposable processes created by this probe. No services,
// recovery tasks, desktop, power settings, or unrelated applications are changed.
static class ApplicationCloseProbe {
    static Assembly product;
    static Type windows,optionsType,planType;
    static string fixtureExe;
    static readonly XDocument report=new XDocument(new XElement("ApplicationCloseTests"));
    static object Field(object value,string name) {return value.GetType().GetField(name).GetValue(value);}
    static void Set(object value,string name,object data) {value.GetType().GetField(name).SetValue(value,data);}
    static object Call(string method,params object[] args) {
        try {return windows.GetMethod(method,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);}
        catch(TargetInvocationException error) {throw error.InnerException;}
    }
    static void Check(string name,bool passed) {
        report.Root.Add(new XElement("Check",new XAttribute("name",name),new XAttribute("passed",passed)));
        if(!passed)throw new InvalidOperationException(name);
    }
    static object Options() {
        var value=Activator.CreateInstance(optionsType);
        Set(value,"UserSid",windows.GetProperty("CurrentSid").GetValue(null,null));
        Set(value,"Session",Process.GetCurrentProcess().SessionId);
        Set(value,"ForceApplications",false);Set(value,"StopOptionalServices",false);
        return value;
    }
    static string Close(object change,object options) {
        // Never let this harness submit anything except its own fixture targets.
        Check("Only fixture image submitted",string.Equals((string)Field(change,"ExpectedImage"),fixtureExe,StringComparison.OrdinalIgnoreCase));
        try {Call("CloseApplication",change,options);return "Applied";}
        catch(Exception error) {
            if(error.GetType().FullName!="MemoryCare.Extreme.ChangeSkippedException")throw;
            return "Skipped";
        }
    }
    sealed class Fixture : IDisposable {
        public readonly string DirectoryPath,EventName;
        public readonly EventWaitHandle Stop;
        public readonly Process Root;
        public readonly HashSet<int> Pids;
        public Fixture(string directory) {
            DirectoryPath=directory;Directory.CreateDirectory(directory);
            EventName=@"Local\MemoryCareClose-"+Guid.NewGuid().ToString("N");
            Stop=new EventWaitHandle(false,EventResetMode.ManualReset,EventName);
            Root=Launch("--fixture-root",directory,EventName);
            string ready=Path.Combine(directory,"ready.txt");
            var clock=Stopwatch.StartNew();
            while(!File.Exists(ready)&&!Root.HasExited&&clock.ElapsedMilliseconds<12000)Thread.Sleep(25);
            if(!File.Exists(ready))throw new InvalidOperationException("Fixture did not become ready: "+directory);
            Pids=new HashSet<int>(File.ReadAllLines(ready).Select(int.Parse));
        }
        public void Dispose() {
            Stop.Set();
            if(!Root.WaitForExit(5000))throw new InvalidOperationException("Fixture root did not exit after its cleanup signal.");
            Root.Dispose();Stop.Dispose();
        }
    }
    static Process Launch(string role,string directory,string eventName) {
        return Process.Start(new ProcessStartInfo(fixtureExe,role+" \""+directory+"\" \""+eventName+"\"") {
            UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden
        });
    }
    [STAThread] static int Main(string[] args) {
        fixtureExe=Assembly.GetExecutingAssembly().Location;
        if(args[0].StartsWith("--fixture-",StringComparison.Ordinal))return RunFixture(args);
        string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);
        try {
            product=Assembly.LoadFile(Path.GetFullPath(args[0]));
            windows=product.GetType("MemoryCare.Extreme.ExtremeWindows",true);
            optionsType=product.GetType("MemoryCare.Extreme.ExtremeOptions",true);
            planType=product.GetType("MemoryCare.Extreme.ExtremePlan",true);
            report.Root.Add(new XAttribute("assembly",Path.GetFullPath(args[0])));
            var inventory=new XElement("Inventory");
            foreach(string method in new[]{"Services","ServiceProcessIds"}) {
                if(windows.GetMethod(method,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static)==null)continue;
                for(int pass=0;pass<3;pass++) {
                    var watch=Stopwatch.StartNew();var result=(IEnumerable)Call(method);int count=result.Cast<object>().Count();watch.Stop();
                    inventory.Add(new XElement("Sample",new XAttribute("method",method),new XAttribute("milliseconds",watch.Elapsed.TotalMilliseconds.ToString("F2",CultureInfo.InvariantCulture)),new XAttribute("count",count)));
                }
            }
            report.Root.Add(inventory);
            using(var fixture=new Fixture(Path.Combine(output,"family"))) {
                var options=Options();
                var plan=Activator.CreateInstance(planType,new[]{options});
                var changes=((IEnumerable)Field(Field(plan,"Session"),"Changes")).Cast<object>()
                    .Where(c=>Field(c,"Kind").ToString()=="CloseApplication"&&fixture.Pids.Contains(int.Parse((string)Field(c,"Key")))).ToArray();
                Check("All four owned fixture processes included",changes.Length==4);
                Check("Actual plan uses expected order",int.Parse((string)Field(changes[args[2]=="root-first"?0:3],"Key"))==fixture.Root.Id);
                // Whitelisting must still stop the root from being closed.
                var protectedOptions=Options();((HashSet<string>)Field(protectedOptions,"WhiteImages")).Add(fixtureExe);
                var rootChange=changes.Single(c=>int.Parse((string)Field(c,"Key"))==fixture.Root.Id);
                Check("Whitelisted fixture remains running",Close(rootChange,protectedOptions)=="Skipped"&&!fixture.Root.HasExited);
                long creation=(long)Field(rootChange,"ProcessCreation");Set(rootChange,"ProcessCreation",creation+1);
                Check("Changed process identity remains running",Close(rootChange,options)=="Skipped"&&!fixture.Root.HasExited);
                Set(rootChange,"ProcessCreation",creation);
                var hidden=changes.First(c=>int.Parse((string)Field(c,"Key"))!=fixture.Root.Id);
                Check("An invisible helper is never asked to close",Close(hidden,options)=="Skipped"&&IsAlive(int.Parse((string)Field(hidden,"Key"))));
                Thread.Sleep(120);
                Check("The hidden window received no close message",!File.Exists(Path.Combine(fixture.DirectoryPath,"hidden-close.txt")));
                var watch=Stopwatch.StartNew();int applied=0,skipped=0;
                foreach(var change in changes) {
                    string state=Close(change,options);if(state=="Applied")applied++;else skipped++;
                }
                watch.Stop();
                Check("Normal root exit completes",fixture.Root.WaitForExit(1000));
                Check("Children finish after root signal",fixture.Pids.All(pid=>!IsAlive(pid)));
                Check("Only root closed directly",applied==1&&skipped==3);
                report.Root.Add(new XElement("Family",new XAttribute("milliseconds",watch.Elapsed.TotalMilliseconds.ToString("F2",CultureInfo.InvariantCulture)),new XAttribute("applied",applied),new XAttribute("skipped",skipped),new XAttribute("forceApplications",false)));
            }
            report.Root.SetAttributeValue("passed",true);return 0;
        } catch(Exception error) {
            report.Root.SetAttributeValue("passed",false);report.Root.Add(new XElement("Error",error.ToString()));return 1;
        } finally {report.Save(Path.Combine(output,"result.xml"));}
    }
    static bool IsAlive(int pid) {
        try {using(var process=Process.GetProcessById(pid))return !process.HasExited;}
        catch(ArgumentException) {return false;}
    }
    sealed class FixtureWindow : NativeWindow,IDisposable {
        readonly bool child;readonly EventWaitHandle done;
        public FixtureWindow(bool isChild,EventWaitHandle stop) {
            child=isChild;done=stop;
            CreateHandle(new CreateParams {Caption="MemoryCare disposable close fixture",Style=isChild?0:0x10C00000,X=-8000,Y=-8000,Width=180,Height=80});
        }
        protected override void WndProc(ref Message message) {
            if(message.Msg==0x10) {
                if(!child){done.Set();Application.ExitThread();}
                else File.WriteAllText(Path.Combine(Environment.GetCommandLineArgs()[2],"hidden-close.txt"),"unexpected");
                return;
            }
            base.WndProc(ref message);
        }
        public void Dispose(){DestroyHandle();}
    }
    static int RunFixture(string[] args) {
        bool child=args[0]=="--fixture-child";
        using(var done=EventWaitHandle.OpenExisting(args[2]))
        using(var window=new FixtureWindow(child,done))
        using(var timer=new System.Windows.Forms.Timer {Interval=50}) {
            var clock=Stopwatch.StartNew();var children=new List<Process>();
            try {
                timer.Tick+=(sender,e)=>{if(done.WaitOne(0)||clock.ElapsedMilliseconds>=60000)Application.ExitThread();};
                timer.Start();
                if(child)File.WriteAllText(Path.Combine(args[1],Process.GetCurrentProcess().Id+".ready"),"ready");
                else {
                    for(int index=0;index<3;index++)children.Add(Launch("--fixture-child",args[1],args[2]));
                    while(children.Any(p=>!File.Exists(Path.Combine(args[1],p.Id+".ready")))&&clock.ElapsedMilliseconds<10000)Thread.Sleep(25);
                    if(children.Any(p=>!File.Exists(Path.Combine(args[1],p.Id+".ready"))))throw new InvalidOperationException("Child fixture not ready.");
                    // The observer treats the file's existence as the signal that all PIDs can be read.
                    string ready=Path.Combine(args[1],"ready.txt");
                    File.WriteAllLines(ready+".tmp",new[]{Process.GetCurrentProcess().Id.ToString()}.Concat(children.Select(p=>p.Id.ToString())));
                    File.Move(ready+".tmp",ready);
                }
                Application.Run();return 0;
            } catch(Exception error) {File.WriteAllText(Path.Combine(args[1],"fixture-error-"+Process.GetCurrentProcess().Id+".txt"),error.ToString());return 1;}
            finally {if(!child)done.Set();foreach(var process in children){process.WaitForExit(5000);process.Dispose();}}
        }
    }
}
