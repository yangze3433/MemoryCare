using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;
using MemoryCare;
using MemoryCare.Extreme;

// Read-only layout validation. The guest marker is mandatory; never changes host display settings.
internal static class LayoutDpiProbe {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct DisplayMode {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Device;
        public short Spec,Driver,Size,Extra;public int Fields,X,Y,Orientation,Fixed;
        public short Color,Duplex,YResolution,TTOption,Collate;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Form;
        public short LogPixels;public int Bits,Width,Height,Flags,Frequency,ICMMethod,ICMIntent,Media,Dither,Reserved1,Reserved2,PanningWidth,PanningHeight;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool EnumDisplaySettings(string device,int index,ref DisplayMode mode);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int ChangeDisplaySettings(ref DisplayMode mode,int flags);
    [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll")]static extern int GetDeviceCaps(IntPtr dc,int index);
    static T Field<T>(MainForm form,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);}
    static void Pump(){for(int i=0;i<10;i++){Application.DoEvents();Thread.Sleep(20);}}
    static void Capture(Form form,string root,string name){form.Activate();form.Refresh();Pump();using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(root,name+".png"));}}
    [STAThread]static int Main(string[] args){
        if(args.Length!=2||!ExtremeVmGate.Allowed()||Environment.MachineName!="MEMCARE-TEST")return 3;
        string root=Path.GetFullPath(args[1]);Directory.CreateDirectory(root);var proof=new XElement("LayoutValidation",new XAttribute("expectedDpi",args[0]),new XAttribute("readOnly",true));
        try{
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            var mode=new DisplayMode();mode.Size=(short)Marshal.SizeOf(typeof(DisplayMode));
            if(!EnumDisplaySettings(null,-1,ref mode))throw new Exception("Cannot inspect guest resolution");
            mode.Width=1920;mode.Height=1080;mode.Fields=0x180000;
            if(ChangeDisplaySettings(ref mode,0)!=0)throw new Exception("Guest cannot use 1920 x 1080");
            IntPtr dc=GetDC(IntPtr.Zero);int dpi;try{dpi=GetDeviceCaps(dc,88);}finally{ReleaseDC(IntPtr.Zero,dc);}
            proof.Add(new XAttribute("actualDpi",dpi));if(dpi!=int.Parse(args[0]))throw new Exception("Actual OS DPI does not match requested test.");
            using(var main=new MainForm(true)){
                main.Show();Pump();proof.Add(new XAttribute("screen",Screen.PrimaryScreen.Bounds.ToString()),new XAttribute("defaultSize",main.Size.ToString()));
                var nav=Field<WorkspaceNav[]>(main,"workspaceNav");
                proof.Add(new XAttribute("navigationWidth",nav[0].Width));if(nav[0].Width<140*dpi/96||nav[0].Width>160*dpi/96)throw new Exception("Navigation did not scale with DPI.");
                for(int size=0;size<2;size++){
                    if(size==1)main.Size=main.MinimumSize;
                    for(int i=0;i<5;i++){
                        nav[i].PerformClick();Capture(main,root,(size==0?"default-":"minimum-")+i);
                        if(i==1||i==2){var inner=Field<TabControl>(main,i==1?"optionsTabs":"protectionTabs");for(int j=1;j<inner.TabPages.Count;j++){inner.SelectedIndex=j;Capture(main,root,(size==0?"default-":"minimum-")+i+"-"+j);if(i==1&&j==1){foreach(string name in new[]{"autoMode","autoThreshold"}){var combo=Field<ComboBox>(main,name);bool shown=combo.Width>=100*dpi/96&&combo.Visible&&main.RectangleToScreen(main.ClientRectangle).Contains(combo.RectangleToScreen(combo.ClientRectangle));proof.Add(new XElement("AutomaticSelector",new XAttribute("name",name),new XAttribute("minimum",size==1),new XAttribute("visible",shown),new XAttribute("bounds",combo.Bounds.ToString()),new XAttribute("minimumSize",combo.MinimumSize.ToString())));if(!shown)throw new Exception("Automatic selector clipped: "+name);}}}inner.SelectedIndex=0;}
                    }
                    nav[3].PerformClick();Pump();var execution=Field<TextBox>(main,"effectExecution");bool recordsFit=execution.Width>=180*dpi/96&&main.RectangleToScreen(main.ClientRectangle).Contains(execution.RectangleToScreen(execution.ClientRectangle));proof.Add(new XElement("ExecutionPane",new XAttribute("minimum",size==1),new XAttribute("reachable",recordsFit),new XAttribute("width",execution.Width)));if(!recordsFit)throw new Exception("Execution log pane clipped.");var plot=Field<EffectPlot>(main,"effectPlot");proof.Add(new XElement("ObservationPlot",new XAttribute("minimum",size==1),new XAttribute("height",plot.Height)));if(plot.Height<150*dpi/96)throw new Exception("Observation plot too short for readable labels.");
                    nav[0].PerformClick();Pump();var start=Field<Button>(main,"simpleStart");Rectangle visible=main.RectangleToScreen(main.ClientRectangle);bool reachable=start.Visible&&visible.Contains(start.RectangleToScreen(start.ClientRectangle));proof.Add(new XElement("HomeAction",new XAttribute("minimum",size==1),new XAttribute("reachable",reachable)));if(!reachable)throw new Exception("Primary action clipped.");
                }
                Field<Button>(main,"extremeLaunch").PerformClick();Pump();var risk=Field<ExtremeRiskDialog>(main,"extremeRiskDialog");if(risk==null)throw new Exception("Risk prompt missing");Capture(risk,root,"risk");if(((Button)risk.AcceptButton).Text!="取消")throw new Exception("Unsafe risk default");risk.Close();Pump();main.Close();
            }
            proof.Add(new XAttribute("passed",true));new XDocument(proof).Save(Path.Combine(root,"layout-validation.xml"));return 0;
        }catch(Exception ex){proof.SetAttributeValue("passed",false);proof.Add(new XElement("Error",ex.ToString()));new XDocument(proof).Save(Path.Combine(root,"layout-validation.xml"));return 1;}
    }
}
