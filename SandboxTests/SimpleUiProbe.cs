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
using MemoryCare.Extreme;

internal static class SimpleUiProbe {
    static readonly List<string> report=new List<string>();
    static void Check(string text,bool pass){report.Add((pass?"PASS ":"FAIL ")+text);if(!pass)throw new InvalidOperationException(text);}
    static MemorySnapshot High(){return new MemorySnapshot {Total=8*SafePolicy.GiB,Available=256*SafePolicy.MiB,Load=96,Commit=4*SafePolicy.GiB,CommitLimit=16*SafePolicy.GiB};}
    static MemorySnapshot Low(){var m=High();m.Available=6*SafePolicy.GiB;m.Load=25;return m;}
    static T Field<T>(MainForm f,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(f);}
    static void ResetDelay(MainForm f){typeof(MainForm).GetField("lastAction",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(f,DateTime.MinValue);}
    static IEnumerable<Control> All(Control root){foreach(Control c in root.Controls){yield return c;foreach(var x in All(c))yield return x;}}
    static SimpleOutcome Run(Func<MemorySnapshot> memory,bool admin,Func<int,CancellationToken,Task<StageResult>> action){return SimpleCleaner.Run(new SimpleExecution(memory,action),admin,r=>{},CancellationToken.None).GetAwaiter().GetResult();}
    static Color[] PaintGauge(MemoryGauge gauge,MethodInfo paint,ulong used,bool available) {
        if(available)gauge.SetValues(used,16*SafePolicy.GiB,"current","capacity");
        else gauge.Unavailable("unknown");
        using(var bitmap=new Bitmap(gauge.Width,gauge.Height))
        using(var graphics=Graphics.FromImage(bitmap))
        using(var args=new PaintEventArgs(graphics,gauge.ClientRectangle)) {
            graphics.Clear(Color.White);
            paint.Invoke(gauge,new object[]{args});
            float scale=Math.Max(0.5f,Math.Min(gauge.Height/100f,gauge.Width/185f));
            float width=gauge.Width/scale;
            double radius=width<200?26:29,centerX=width-12-radius,centerY=(gauge.Height/scale-100)/2+7+radius;
            return new[]{135,270,405}.Select(degrees=>{
                double angle=degrees*Math.PI/180;
                int x=(int)Math.Round((centerX+radius*Math.Cos(angle))*scale);
                int y=(int)Math.Round((centerY+radius*Math.Sin(angle))*scale);
                return bitmap.GetPixel(x,y);
            }).ToArray();
        }
    }
    static void CheckGaugePainting() {
        var paint=typeof(MemoryGauge).GetMethod("OnPaint",BindingFlags.Instance|BindingFlags.NonPublic);
        using(var gauge=new MemoryGauge("系统文件缓存","物理占比",Color.Blue)) {
            foreach(var size in new[]{new Size(312,100),new Size(186,104),new Size(216,150),new Size(410,150),new Size(624,200)}) {
                gauge.Size=size;
                var zero=PaintGauge(gauge,paint,0,true);
                foreach(ulong used in new ulong[]{1,20*4096,24*4096,131072,262144,524288,2*SafePolicy.MiB}) {
                    var tiny=PaintGauge(gauge,paint,used,true);
                    if(tiny[0].ToArgb()!=Color.Blue.ToArgb()||tiny[1]!=zero[1]||tiny[2]!=zero[2]
                        ||!gauge.HasValue||gauge.Fraction!=(double)used/(16*SafePolicy.GiB))
                        throw new InvalidOperationException("Subpixel gauge progress at "+size+" for "+used+" bytes");
                }
                var half=PaintGauge(gauge,paint,8*SafePolicy.GiB,true);
                var full=PaintGauge(gauge,paint,16*SafePolicy.GiB,true);
                var unknown=PaintGauge(gauge,paint,0,false);
                Check("Tiny, zero, half, full and unknown readings paint at "+size,zero.All(c=>c.ToArgb()!=Color.Blue.ToArgb())
                    &&half[1].ToArgb()==Color.Blue.ToArgb()&&half[2]==zero[2]&&full.All(c=>c.ToArgb()==Color.Blue.ToArgb())
                    &&unknown.SequenceEqual(zero)&&!gauge.HasValue&&gauge.AccessibleDescription.Contains("未知"));
            }
        }
    }
    static void CheckWorkingSetLists(){
        var last=DateTime.UtcNow;
        Check("All cleanup actions wait the full five seconds",!MainForm.CleanupReady(last,last.AddSeconds(5).AddTicks(-1)));
        Check("Cleanup is unlocked exactly five seconds after completion",MainForm.CleanupReady(last,last.AddSeconds(5)));
        var byId=new Dictionary<int,Candidate>();var tree=new List<ProcessRecord>();
        long started=DateTime.UtcNow.AddHours(-1).ToFileTimeUtc();
        Action<int,int,string> add=(id,parent,path)=>{
            tree.Add(new ProcessRecord {Pid=id,ParentPid=parent,Image=path,Name=Path.GetFileName(path)});
            byId.Add(id,new Candidate {Pid=id,Path=path,WorkingSet=(long)SafePolicy.MiB*(100+id),Creation=started});
        };
        // Invented PIDs cannot collide with the running test and no process handles are opened.
        int first=Native.OwnPid+1000;
        for(int n=0;n<13;n++)add(first+n,77,@"C:\Apps\Idle"+n+".exe");
        add(first+13,77,@"C:\Keep\Editor.exe");add(first+14,first+13,@"C:\Helpers\Worker.exe");
        add(first+15,first+14,@"C:\Helpers\Nested.exe");add(first+16,77,@"D:\Other\Editor.exe");
        add(first+17,77,@"C:\Work\Render.exe");add(first+18,first+17,@"C:\Helpers\Renderer.exe");
        add(first+19,77,@"C:\Unknown\Editor.exe");
        tree.Last().Image="";byId.Remove(first+19);
        add(first+20,first+19,@"C:\Helpers\Uncertain.exe");
        add(first+21,77,@"C:\Apps\Busy.exe");byId[first+21].Reason="当前前台";
        add(first+22,77,@"C:\Apps\New.exe");byId[first+22].Creation=DateTime.UtcNow.ToFileTimeUtc();
        var keep=new ExtremePreferences();keep.WhiteImages.Add(@"c:\KEEP\EDITOR.exe");
        var candidates=byId.Values.ToList();string[] none={};
        var normal=WorkingSetTargets.Select(candidates,tree,keep,"Render.exe",false,none,true);
        var safe=WorkingSetTargets.Select(candidates,tree,keep,"Render.exe",false,none,false);
        var expected=Enumerable.Range(first,13).Concat(new[]{first+16}).OrderByDescending(x=>x).ToArray();
        Check("Ordinary protects exact image, children, grandchildren, typed names and unknown-image whitelist parents",normal.Select(c=>c.Pid).SequenceEqual(expected));
        Check("The separate safe profile still caps working-set checks at ten",safe.Select(c=>c.Pid).SequenceEqual(expected.Take(10)));
        var allow=new[]{byId[first+13].Path,byId[first+14].Path,byId[first+16].Path};
        Check("Protection takes priority over positive permission; same basename elsewhere is distinct",WorkingSetTargets.Select(candidates,tree,keep,"Render.exe",true,allow,true).Select(c=>c.Pid).SequenceEqual(new[]{first+16}));
        Check("An empty enabled allowlist permits zero targets",WorkingSetTargets.Select(candidates,tree,keep,"Render.exe",true,none,true).Length==0);
        Check("The read-only Windows tree contains the real test process",WorkingSetTargets.ReadTree().Any(p=>p.Pid==Native.OwnPid));
    }
    [STAThread] static int Main(){
        string folder=AppDomain.CurrentDomain.BaseDirectory;
        try{
            var calls=new List<int>();Func<int,CancellationToken,Task<StageResult>> action=(i,c)=>{calls.Add(i);return Task.FromResult(StageResult.Make(i,StageState.Completed,"fixture-only success"));};
            CheckWorkingSetLists();
            var normalRun=SimpleCleaner.Run(new SimpleExecution(Low,action),true,r=>{},CancellationToken.None,HomeCleanup.Ordinary).GetAwaiter().GetResult();
            Check("Ordinary schedules six stages in order even with ample memory",calls.SequenceEqual(Enumerable.Range(0,6))&&normalRun.Results.All(r=>r.State==StageState.Completed));calls.Clear();
            Check("Ordinary maps only file-cache working set, priority-zero standby, volume flush, registry and page combining to global calls",Enumerable.Range(1,5).Select(SimpleCleaner.OrdinarySystemOperation).SequenceEqual(new[]{3,1,4,5,6}));
            Check("Observation export identifies the ordinary file-cache stage",new CleanupEffect(normalRun.Before,normalRun.After,normalRun.Results,false,DateTime.UtcNow).Export().Descendants("Stage").ElementAt(1).Attribute("name").Value=="系统文件缓存工作集");
            var ordinaryPlain=SimpleCleaner.Run(new SimpleExecution(Low,action),false,r=>{},CancellationToken.None,HomeCleanup.Ordinary).GetAwaiter().GetResult();
            Check("Ordinary without elevation limits calls to individual processes and explains five skipped stages",calls.SequenceEqual(new[]{0})&&ordinaryPlain.Results.Skip(1).All(r=>r.State==StageState.Skipped&&r.Message.Contains("管理员")));calls.Clear();
            MemorySnapshot pressure=High();pressure.Commit=pressure.CommitLimit;
            SimpleCleaner.Run(new SimpleExecution(()=>calls.Count==0?Low():pressure,action),true,r=>{},CancellationToken.None,HomeCleanup.Ordinary).GetAwaiter().GetResult();
            Check("A mid-run commit limit suppresses every later ordinary stage",calls.SequenceEqual(new[]{0}));calls.Clear();
            using(var stopNormal=new CancellationTokenSource()){
                var stopped=SimpleCleaner.Run(new SimpleExecution(Low,(i,t)=>{calls.Add(i);stopNormal.Cancel();return Task.FromResult(StageResult.Make(i,StageState.Completed,"fixture"));}),true,r=>{},stopNormal.Token,HomeCleanup.Ordinary).GetAwaiter().GetResult();
                Check("Cancelling ordinary prevents every pending system operation",calls.SequenceEqual(new[]{0})&&stopped.Results.Skip(1).All(x=>x.State==StageState.Cancelled));
            }calls.Clear();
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
            CheckGaugePainting();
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
                var ordinary=Field<Button>(form,"ordinaryStart");
                Check("Both ordinary and one-click safe actions are visible on the home page",ordinary.Visible&&ordinary.Enabled&&ordinary.Text=="普通清理"&&start.Visible&&start.Enabled&&start.Text=="一键安全清理");
                ordinary.PerformClick();Application.DoEvents();
                Check("Ordinary button runs its own preset and shows stage names and separate commit statistics",calls.SequenceEqual(Native.Admin?Enumerable.Range(0,6):new[]{0})&&Field<Label>(form,"simpleResult").Text.Contains("系统文件缓存工作集")&&Field<Label>(form,"simpleDelta").Text.Contains("系统已提交量"));
                start.PerformClick();Check("Changing profile cannot bypass the shared cooldown",Field<Label>(form,"simpleStatus").Text.Contains("5 秒"));Check("A cooldown notice cannot present the previous run as new",Field<Label>(form,"simpleDelta").Text.Length==0&&!Field<LinkLabel>(form,"simpleDetailsLink").Visible);calls.Clear();ResetDelay(form);
                string whitelist=Path.Combine(folder,ExtremePreferences.FileName);File.WriteAllText(whitelist,"<broken");
                ordinary.PerformClick();start.PerformClick();Application.DoEvents();Check("Corrupt path whitelist prevents both home profiles from dispatching",calls.Count==0&&Field<Label>(form,"simpleDuration").Text=="未执行清理");
                File.Delete(whitelist);
                start.PerformClick();Application.DoEvents();Check("Actual button performs cleanup even with ample memory",calls.SequenceEqual(Native.Admin?new[]{0,2}:new[]{0})&&Field<Label>(form,"simpleStatus").Text=="安全清理完成");
                using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(Path.Combine(folder,"simple-mode-preview.png"));}
                ResetDelay(form);calls.Clear();high=true;start.PerformClick();Application.DoEvents();Check("One real button click runs the fixed policy without modal confirmation",calls.SequenceEqual(Native.Admin?new[]{0,2}:new[]{0})&&Field<Label>(form,"simpleStatus").Text=="安全清理完成");
                int count=calls.Count;start.PerformClick();Check("Repeated clicks respect shared cooldown without a dialog",calls.Count==count&&Field<Label>(form,"simpleStatus").Text.Contains("5 秒"));
                var interval=System.Diagnostics.Stopwatch.StartNew();
                while(interval.ElapsedMilliseconds<5050){Application.DoEvents();Thread.Sleep(20);}
                start.PerformClick();Application.DoEvents();
                Check("A second button click dispatches after five real seconds",calls.Count>count&&Field<Label>(form,"simpleStatus").Text=="安全清理完成");
                Check("Simple mode never changes saved choices or enables automation",File.ReadAllBytes(Path.Combine(folder,"preferences.xml")).SequenceEqual(original)&&!Field<Preferences>(form,"preferences").AutoEnabled&&Field<Preferences>(form,"preferences").FullStandby);
                ResetDelay(form);calls.Clear();pending=new TaskCompletionSource<StageResult>();start.PerformClick();Application.DoEvents();
                Check("Running cleanup disables repeat actions and exposes cancellation",!ordinary.Enabled&&!start.Enabled&&stop.Enabled&&Field<bool>(form,"busy"));
                stop.PerformClick();pending.SetResult(StageResult.Make(0,StageState.Completed,"fixture finished"));
                var wait=System.Diagnostics.Stopwatch.StartNew();while(Field<bool>(form,"busy")&&wait.Elapsed.TotalSeconds<5){Application.DoEvents();Thread.Sleep(10);}
                Check("Stop waits for the current fixture and prevents further requests",calls.SequenceEqual(new[]{0})&&!Field<bool>(form,"busy")&&Field<Label>(form,"simpleStatus").Text=="已停止后续清理");
                Check("Controls recover after cancellation",start.Enabled&&!stop.Enabled);
                Field<Button>(form,"testLaunch").PerformClick();Application.DoEvents();var testing=Field<Form>(form,"testWindow");Check("Test mode is an independently owned entry with eight selected operations",testing.Visible&&testing.Owner==form&&Field<ListView>(form,"testItems").Items.Count==8&&Field<ListView>(form,"testItems").CheckedItems.Count==8);
                Check("Ordinary and automatic actions are locked while test mode is open",!ordinary.Enabled&&!start.Enabled&&!Field<TableLayoutPanel>(form,"autoPanel").Enabled);
                using(var bitmap=new Bitmap(testing.Width,testing.Height)){testing.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(Path.Combine(folder,"test-mode-preview.png"));}
                testing.Close();Application.DoEvents();Check("Closing test mode returns to ordinary cleanup",!testing.Visible&&start.Enabled);form.Close();
            }
            File.WriteAllText(Path.Combine(folder,"preferences.xml"),"<broken");
            calls.Clear();
            using(var form=new MainForm(true,execution)){
                form.Show();Application.DoEvents();Field<Button>(form,"ordinaryStart").PerformClick();Field<Button>(form,"simpleStart").PerformClick();Application.DoEvents();
                Check("Both home profiles block dispatch when the original protection settings cannot be read",calls.Count==0&&Field<Label>(form,"simpleResult").Text.Contains("preferences.xml"));form.Close();
            }
            File.WriteAllBytes(Path.Combine(folder,"preferences.xml"),original);
            File.WriteAllLines(Path.Combine(folder,"simple-ui-results.txt"),report);return 0;
        }catch(Exception error){report.Add(error.ToString());File.WriteAllLines(Path.Combine(folder,"simple-ui-results.txt"),report);return 1;}
    }
}
