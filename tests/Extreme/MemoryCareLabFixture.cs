using System;
using System.Drawing;
using System.IO;
using System.ServiceProcess;
using System.Windows.Forms;
using MemoryCare.Extreme;

// Disposable fixtures. No registration, power, registry or process-ending API.
// The executable refuses to run outside the explicitly marked test VM.
internal static class MemoryCareLabFixture {
    sealed class Worker : ServiceBase {
        public Worker(string name) {ServiceName=name;CanStop=true;AutoLog=false;}
        protected override void OnStart(string[] args) {
            const string marker=@"C:\MemoryCareLab\worker-start-failure.request";
            if(ServiceName=="MemoryCareLabWorker"&&File.Exists(marker)){
                string token=File.ReadAllText(marker).Trim();Guid id;if(!Guid.TryParseExact(token,"N",out id))throw new InvalidDataException("Invalid lab failure token.");
                File.Move(marker,Path.Combine(@"C:\MemoryCareLab","worker-start-failed-"+id.ToString("N")+".proof"));
                throw new InvalidOperationException("Disposable lab-only single service start failure.");
            }
        }
        protected override void OnStop() {}
    }
    [STAThread] static int Main(string[] args) {
        if(!ExtremeVmGate.Allowed())return 3;
        if(args.Length==2&&args[0]=="--service"&&(args[1]=="MemoryCareLabWorker"||args[1]=="MemoryCareLabKept")) {
            ServiceBase.Run(new Worker(args[1]));return 0;
        }
        if(args.Length!=1||args[0]!="--app")return 2;
        var data=new byte[64*1024*1024];for(int i=0;i<data.Length;i+=4096)data[i]=73;
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var form=new Form {Text=AppDomain.CurrentDomain.FriendlyName+" - disposable VM fixture",Size=new Size(440,160),StartPosition=FormStartPosition.CenterScreen}) {
            form.Controls.Add(new Label {Dock=DockStyle.Fill,Text="MemoryCare isolated VM test fixture\r\nContains no documents. Normal WM_CLOSE is safe.",TextAlign=ContentAlignment.MiddleCenter});
            Application.Run(form);
        }
        for(int i=0;i<data.Length;i+=4096)if(data[i]!=73)return 5;
        GC.KeepAlive(data);return 0;
    }
}
