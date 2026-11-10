using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MemoryCare;

internal static class SimpleUiProbe {
    static readonly List<string> report=new List<string>();
    static void Check(string text,bool pass){report.Add((pass?"PASS ":"FAIL ")+text);if(!pass)throw new InvalidOperationException(text);}
    static MemorySnapshot High(){return new MemorySnapshot {Total=8*SafePolicy.GiB,Available=256*SafePolicy.MiB,Load=96,Commit=4*SafePolicy.GiB,CommitLimit=16*SafePolicy.GiB};}
    static MemorySnapshot Low(){var m=High();m.Available=6*SafePolicy.GiB;m.Load=25;return m;}
    static T Field<T>(MainForm f,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
    static void ResetDelay(MainForm f){typeof(MainForm).GetField("lastAction",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(f,DateTime.MinValue);}
    static IEnumerable<Control> All(Control root){foreach(Control c in root.Controls){yield return c;foreach(var x in All(c))yield return x;}}
    static SimpleOutcome Run(Func<MemorySnapshot> memory,bool admin,Func<int,CancellationToken,Task<StageResult>> action){return SimpleCleaner.Run(new SimpleExecution(memory,action),admin,r=>{},CancellationToken.None).GetAwaiter().GetResult();}
    [STAThread] static int Main(){
        string folder=AppDomain.CurrentDomain.BaseDirectory;
        try{
            var calls=new List<int>();Func<int,CancellationToken,Task<StageResult>> action=(i,c)=>{calls.Add(i);return Task.FromResult(StageResult.Make(i,StageState.Completed,"fixture-only success"));};
            Run(Low,true,action);Check("Ample memory still requests the fixed safe cleanup",calls.SequenceEqual(new[]{0,2}));calls.Clear();
            Run(()=>null,true,action);Check("Unknown memory fails closed",calls.Count==0);
            Run(High,true,action);Check("One-click policy only permits working sets and priority-zero standby",calls.SequenceEqual(new[]{0,2}));calls.Clear();
            var plain=Run(High,false,action);Check("Ordinary permissions complete working sets without UAC or global calls",calls.SequenceEqual(new[]{0})&&plain.Results.Single(r=>r.Index==2).State==StageState.Skipped);calls.Clear();
            var danger=High();danger.Commit=15*SafePolicy.GiB+SafePolicy.GiB/2;Run(()=>danger,true,action);Check("Near-limit virtual commit refuses all cleanup",calls.Count==0);
            bool relieved=false;Run(()=>relieved?Low():High(),true,(i,c)=>{calls.Add(i);relieved=true;return Task.FromResult(StageResult.Make(i,StageState.Completed,"pressure relieved"));});Check("Lower occupancy does not suppress the remaining safe request",calls.SequenceEqual(new[]{0,2}));calls.Clear();
            var failed=Run(High,true,(i,c)=>{calls.Add(i);throw new IOException("simulated fixture failure");});Check("Failed requests remain failed rather than claiming success",failed.Results.Where(r=>r.Index==0||r.Index==2).All(r=>r.State==StageState.Failed));calls.Clear();
            using(var cancel=new CancellationTokenSource()){var stopped=SimpleCleaner.Run(new SimpleExecution(High,(i,t)=>{calls.Add(i);cancel.Cancel();return Task.FromResult(StageResult.Make(i,StageState.Completed,"fixture"));}),true,r=>{},cancel.Token).GetAwaiter().GetResult();Check("Cancellation prevents the second request",calls.SequenceEqual(new[]{0})&&stopped.Results.Any(r=>r.State==StageState.Cancelled));}calls.Clear();
            var all=Enumerable.Repeat(true,8).ToArray();calls.Clear();var testResults=TestMemoryCoordinator.Run(all,true,action,r=>{},CancellationToken.None).GetAwaiter().GetResult();Check("Test mode exposes all eight real operation slots without recovery-task gating",calls.SequenceEqual(Enumerable.Range(0,8))&&testResults.All(r=>r.State==StageState.Completed));
            calls.Clear();testResults=TestMemoryCoordinator.Run(all,false,action,r=>{},CancellationToken.None).GetAwaiter().GetResult();Check("Test mode retains Windows administrator restrictions",calls.SequenceEqual(new[]{0})&&testResults.Skip(1).All(r=>r.State==StageState.Skipped));
            using(var stop=new CancellationTokenSource()){calls.Clear();testResults=TestMemoryCoordinator.Run(all,true,(i,t)=>{calls.Add(i);stop.Cancel();return Task.FromResult(StageResult.Make(i,StageState.Completed,"fixture"));},r=>{},stop.Token).GetAwaiter().GetResult();Check("Test batch cancellation prevents all remaining operations",calls.SequenceEqual(new[]{0})&&testResults.Skip(1).All(r=>r.State==StageState.Cancelled));}calls.Clear();
            testResults=TestMemoryCoordinator.Run(all,true,(i,t)=>{if(i==2)throw new IOException("fixture failed");return Task.FromResult(StageResult.Make(i,StageState.Completed,"fixture"));},r=>{},CancellationToken.None).GetAwaiter().GetResult();Check("Test mode reports each failure without hiding other results",testResults[2].State==StageState.Failed&&testResults[7].State==StageState.Completed);
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            var settings=new Preferences {AutoEnabled=false,FullStandby=true,Stages=new[]{false,true,false,true,true,true}};settings.Save(Path.Combine(folder,"preferences.xml"));byte[] original=File.ReadAllBytes(Path.Combine(folder,"preferences.xml"));
            bool high=false;TaskCompletionSource<StageResult> pending=null;
            var execution=new SimpleExecution(()=>high?High():Low(),(i,t)=>{calls.Add(i);if(pending!=null)return pending.Task;return Task.FromResult(StageResult.Make(i,StageState.Completed,"fixture-only request"));});
            using(var form=new MainForm(true,execution)){
                form.Show();Application.DoEvents();var tabs=All(form).OfType<TabControl>().First();
                report.Add("INFO tabs="+tabs.TabPages.Count+" selected="+tabs.SelectedIndex+" pages="+string.Join(",",tabs.TabPages.Cast<TabPage>().Select(t=>t.Text)));
                using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));image.Save(Path.Combine(folder,"initial-page.png"));}
                form.RefreshStats();
                Check("Three live memory dashboards replace the former text stats",All(form).OfType<MemoryGauge>().Count()==3&&Field<MemoryGauge>(form,"physicalGauge").HasValue&&Field<MemoryGauge>(form,"virtualGauge").HasValue);
                using(var gauge=new MemoryGauge("fixture","used",Color.Blue)){gauge.SetValues(SafePolicy.GiB,8*SafePolicy.GiB,"current","capacity");Check("Gauge fraction uses the supplied capacity",gauge.HasValue&&Math.Abs(gauge.Fraction-0.125)<0.0001);gauge.SetValues(9,8,"invalid","invalid");Check("Invalid gauge data is unknown rather than a false percentage",!gauge.HasValue);}
                Check("Simple mode is the default first page",tabs.SelectedIndex==0&&tabs.SelectedTab!=null&&tabs.SelectedTab.Text=="首页");
                var start=Field<Button>(form,"simpleStart");var stop=Field<Button>(form,"simpleStop");
                Check("One clear primary action is visible without selecting projects",start.Visible&&start.Enabled&&start.Text=="一键安全清理");
                start.PerformClick();Application.DoEvents();Check("Actual button performs cleanup even with ample memory",calls.SequenceEqual(Native.Admin?new[]{0,2}:new[]{0})&&Field<Label>(form,"simpleStatus").Text=="安全清理完成");
                using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(Path.Combine(folder,"simple-mode-preview.png"));}
                ResetDelay(form);calls.Clear();high=true;start.PerformClick();Application.DoEvents();Check("One real button click runs the fixed policy without modal confirmation",calls.SequenceEqual(Native.Admin?new[]{0,2}:new[]{0})&&Field<Label>(form,"simpleStatus").Text=="安全清理完成");
                int count=calls.Count;start.PerformClick();Check("Repeated clicks respect shared cooldown without a dialog",calls.Count==count&&Field<Label>(form,"simpleStatus").Text.Contains("30 秒"));
                Check("Simple mode never changes saved choices or enables automation",File.ReadAllBytes(Path.Combine(folder,"preferences.xml")).SequenceEqual(original)&&!Field<Preferences>(form,"preferences").AutoEnabled&&Field<Preferences>(form,"preferences").FullStandby);
                ResetDelay(form);calls.Clear();pending=new TaskCompletionSource<StageResult>();start.PerformClick();Application.DoEvents();
                Check("Running cleanup disables repeat actions and exposes cancellation",!start.Enabled&&stop.Enabled&&Field<bool>(form,"busy"));
                stop.PerformClick();pending.SetResult(StageResult.Make(0,StageState.Completed,"fixture finished"));
                var wait=System.Diagnostics.Stopwatch.StartNew();while(Field<bool>(form,"busy")&&wait.Elapsed.TotalSeconds<5){Application.DoEvents();Thread.Sleep(10);}
                Check("Stop waits for the current fixture and prevents further requests",calls.SequenceEqual(new[]{0})&&!Field<bool>(form,"busy")&&Field<Label>(form,"simpleStatus").Text=="已停止后续清理");
                Check("Controls recover after cancellation",start.Enabled&&!stop.Enabled);
                Field<Button>(form,"testLaunch").PerformClick();Application.DoEvents();var testing=Field<Form>(form,"testWindow");Check("Test mode is an independently owned entry with eight selected operations",testing.Visible&&testing.Owner==form&&Field<ListView>(form,"testItems").Items.Count==8&&Field<ListView>(form,"testItems").CheckedItems.Count==8);
                Check("Ordinary and automatic actions are locked while test mode is open",!start.Enabled&&!Field<TableLayoutPanel>(form,"autoPanel").Enabled);
                using(var bitmap=new Bitmap(testing.Width,testing.Height)){testing.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(Path.Combine(folder,"test-mode-preview.png"));}
                testing.Close();Application.DoEvents();Check("Closing test mode returns to ordinary cleanup",!testing.Visible&&start.Enabled);form.Close();
            }
            File.WriteAllLines(Path.Combine(folder,"simple-ui-results.txt"),report);return 0;
        }catch(Exception error){report.Add(error.ToString());File.WriteAllLines(Path.Combine(folder,"simple-ui-results.txt"),report);return 1;}
    }
}
