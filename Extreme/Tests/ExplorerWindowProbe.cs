using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Xml.Linq;

// Creates only its own small test windows. Never closes Explorer or other apps.
class ExplorerWindowProbe {
 delegate IntPtr WindowProc(IntPtr h,uint msg,IntPtr w,IntPtr l);
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct WindowClass {public uint size,style;public WindowProc procedure;public int classBytes,windowBytes;public IntPtr instance,icon,cursor,background;public string menu,className;public IntPtr smallIcon;}
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern ushort RegisterClassEx(ref WindowClass c);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string name);
 [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateWindowEx(uint ex,string kind,string title,uint style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
 [DllImport("user32.dll")]static extern bool DestroyWindow(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr DefWindowProc(IntPtr h,uint msg,IntPtr w,IntPtr l);
 [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int size);
 [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
 static readonly WindowProc proc=DefWindowProc;
 static readonly HashSet<string> classes=new HashSet<string>();
 static MethodInfo inspect;
 static IntPtr process;
 static readonly XElement report=new XElement("ExplorerWindowTests");
 sealed class Window:IDisposable {
  public readonly IntPtr Handle;
  public Window(string kind,string title,bool visible,int w,int h,IntPtr parent) {
   if(classes.Add(kind)){var c=new WindowClass {size=(uint)Marshal.SizeOf(typeof(WindowClass)),procedure=proc,instance=GetModuleHandle(null),className=kind};if(RegisterClassEx(ref c)==0)throw new Win32Exception(Marshal.GetLastWin32Error());}
   Handle=CreateWindowEx(0x08000080,kind,title,(visible?0x10000000u:0)|(parent==IntPtr.Zero?0x80000000u:0x40000000u),0,0,w,h,parent,IntPtr.Zero,GetModuleHandle(null),IntPtr.Zero);
   if(Handle==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
  }
  public void Cloak(){int value=1;int hr=DwmSetWindowAttribute(Handle,13,ref value,4);if(hr!=0)Marshal.ThrowExceptionForHR(hr);}
  public void Dispose(){DestroyWindow(Handle);}
 }
 static void Check(string name,bool expected) {
  bool passed;string reason="";
  try{inspect.Invoke(null,new object[]{process,Process.GetCurrentProcess().Id});passed=true;}
  catch(TargetInvocationException e){if(e.InnerException.GetType().Name!="ChangeSkippedException")throw;passed=false;reason=e.InnerException.Message;}
  report.Add(new XElement("Check",new XAttribute("name",name),new XAttribute("passed",passed==expected),new XAttribute("idle",passed),new XAttribute("reason",reason)));
  if(passed!=expected)throw new InvalidOperationException(name);
 }
 [STAThread]static int Main(string[] args) {
  string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);
  try {
   var product=Assembly.LoadFile(Path.GetFullPath(args[0]));
   inspect=product.GetType("MemoryCare.Extreme.ExtremeWindows",true).GetMethod("RequireIdleExplorer",BindingFlags.Static|BindingFlags.NonPublic);
   process=OpenProcess(0x1000,false,Process.GetCurrentProcess().Id);if(process==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
   Check("No active windows is idle",true);
   using(var w=new Window("ThumbnailDeviceHelperWnd","",true,1,1,IntPtr.Zero)){w.Cloak();Check("Cloaked one-pixel thumbnail helper is idle",true);}
   using(var w=new Window("ThumbnailDeviceHelperWnd","",true,20,20,IntPtr.Zero)){w.Cloak();Check("Larger unknown thumbnail surface stays protected",false);}
   using(var w=new Window("ApplicationFrameWindow","",true,1,1,IntPtr.Zero))
   using(var title=new Window("ApplicationFrameTitleBarWindow","",true,1,1,w.Handle))
   using(var input=new Window("ApplicationFrameInputSinkWindow","",true,1,1,w.Handle)){
    w.Cloak();Check("Unused cloaked shell frame is idle",true);
    using(var content=new Window("ForeignContentWindow","",true,1,1,w.Handle))Check("Frame with app content stays protected",false);
   }
   using(var w=new Window("OperationStatusWindow","50% complete",false,1,1,IntPtr.Zero))Check("Hidden unfinished transfer stays protected",false);
   using(var w=new Window("OperationStatusWindow","Paused",false,1,1,IntPtr.Zero))Check("Hidden paused transfer stays protected",false);
   using(var w=new Window("OperationStatusWindow","100% complete",false,1,1,IntPtr.Zero))Check("Hidden completed transfer can be ignored",true);
   using(var w=new Window("OperationStatusWindow","Progress",false,1,1,IntPtr.Zero))Check("Hidden generic progress without inspected content stays protected",false);
   using(var w=new Window("UnknownConfirmation","Confirm",true,1,1,IntPtr.Zero))Check("Unknown confirmation stays protected",false);
   using(var stop=new ManualResetEvent(false))using(var ready=new ManualResetEvent(false)){
    var writer=new Thread(()=>{using(var stream=new FileStream(Path.Combine(folder,"io-fixture.bin"),FileMode.Create,FileAccess.Write,FileShare.Read,4096,FileOptions.WriteThrough)){var block=new byte[4096];while(!stop.WaitOne(0)){stream.Write(block,0,block.Length);stream.Flush();ready.Set();Thread.Sleep(10);}}});
    writer.Start();ready.WaitOne();
    try{Check("Real file writes still block shutdown",false);}finally{stop.Set();writer.Join();}
   }
   report.SetAttributeValue("passed",true);return 0;
  }catch(Exception error){report.SetAttributeValue("passed",false);report.Add(new XElement("Error",error.ToString()));return 1;}
  finally{if(process!=IntPtr.Zero)CloseHandle(process);new XDocument(report).Save(Path.Combine(folder,"result.xml"));}
 }
}
