using System;using System.Collections.Generic;using System.Diagnostics;using System.IO;using System.Reflection;using System.Runtime.InteropServices;using System.Threading.Tasks;using System.Windows.Forms;using System.Xml.Linq;using MemoryCare;
internal static class UiResourceProbe {
 [DllImport("user32.dll")]static extern uint GetGuiResources(IntPtr process,uint flags);
 static T Field<T>(MainForm form,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);}
 [STAThread]static int Main(){
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);int code=1;
  var memory=new MemorySnapshot {Total=16*SafePolicy.GiB,Available=10*SafePolicy.GiB,Load=37,Commit=8*SafePolicy.GiB,CommitLimit=32*SafePolicy.GiB};
  using(var foreground=new Native.ForegroundTracker())using(var form=new MainForm(true,new SimpleExecution(()=>memory,async(i,t)=>{await Task.Delay(80,t);return StageResult.Make(i,StageState.Completed,"resource benchmark fixture; no cleanup performed");}))){
   form.Shown+=async delegate {
    try{
     await Task.Delay(3000);form.RefreshStats();var process=Process.GetCurrentProcess();var samples=new List<XElement>();long peakWorking=0,peakPrivate=0;
     Action<string> sample=stage=>{process.Refresh();peakWorking=Math.Max(peakWorking,process.WorkingSet64);peakPrivate=Math.Max(peakPrivate,process.PrivateMemorySize64);samples.Add(new XElement("Sample",new XAttribute("stage",stage),new XAttribute("workingSet",process.WorkingSet64),new XAttribute("privateCommit",process.PrivateMemorySize64),new XAttribute("cpuMs",process.TotalProcessorTime.TotalMilliseconds),new XAttribute("gdi",GetGuiResources(process.Handle,0)),new XAttribute("user",GetGuiResources(process.Handle,1))));};
     process.Refresh();double startCpu=process.TotalProcessorTime.TotalMilliseconds;var idle=Stopwatch.StartNew();for(int i=0;i<12;i++){sample("idle");await Task.Delay(1000);}idle.Stop();process.Refresh();double cpu=(process.TotalProcessorTime.TotalMilliseconds-startCpu)/idle.Elapsed.TotalMilliseconds/Environment.ProcessorCount*100;
     File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"probe-stage.txt"),"click");Field<Button>(form,"simpleStart").PerformClick();var action=Stopwatch.StartNew();do{sample("fixture-action");await Task.Delay(50);if(action.Elapsed.TotalSeconds>30)throw new Exception("Fixture action timeout");}while(action.Elapsed.TotalSeconds<3||Field<bool>(form,"busy"));sample("after-action");
     new XDocument(new XElement("UiResourceObservation",new XAttribute("fixtureOnly",true),new XAttribute("cleanupPerformed",false),new XAttribute("logicalProcessors",Environment.ProcessorCount),new XAttribute("idleSeconds",idle.Elapsed.TotalSeconds),new XAttribute("idleCpuPercent",cpu),new XAttribute("peakWorkingSet",peakWorking),new XAttribute("peakPrivateCommit",peakPrivate),new XAttribute("timerIntervalMs",Field<System.Windows.Forms.Timer>(form,"timer").Interval),samples)).Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui-resources.xml"));code=0;
    }catch(Exception ex){File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"resource-error.txt"),ex.ToString());}
    finally{if(!Field<bool>(form,"busy"))form.Close();else Application.ExitThread();}
   };Application.Run(form);
  }return code;
 }
}