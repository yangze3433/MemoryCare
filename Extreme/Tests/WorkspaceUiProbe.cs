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

internal static class WorkspaceUiProbe {
    static readonly List<string> report=new List<string>();
    static string Folder {get{return AppDomain.CurrentDomain.BaseDirectory;}}
    static T Field<T>(MainForm form,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);}
    static object Call(object obj,string name,params object[] args){return obj.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(obj,args);}
    static IEnumerable<Control> All(Control root){foreach(Control c in root.Controls){yield return c;foreach(var child in All(c))yield return child;}}
    static void Check(string name,bool ok){report.Add((ok?"PASS ":"FAIL ")+name);if(!ok)throw new InvalidOperationException(name);}
    static void Pump(Func<bool> ready){var clock=System.Diagnostics.Stopwatch.StartNew();while(!ready()&&clock.Elapsed.TotalSeconds<6){Application.DoEvents();Thread.Sleep(10);}if(!ready())throw new TimeoutException("UI condition timed out");Application.DoEvents();}
    static void Capture(Form form,string name){Application.DoEvents();using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));image.Save(Path.Combine(Folder,name+".png"));}}
    static void ClickLink(LinkLabel link) {
        typeof(LinkLabel).GetMethod("OnLinkClicked",BindingFlags.Instance|BindingFlags.NonPublic)
            .Invoke(link,new object[]{new LinkLabelLinkClickedEventArgs(link.Links[0])});
        Application.DoEvents();
    }
    static void CheckWindowBrand(MainForm main) {
        using(var stream=typeof(MainForm).Assembly.GetManifestResourceStream("MemoryCare.ico"))
        using(var expected=new Icon(stream,SystemInformation.IconSize))
        using(var reference=expected.ToBitmap())
        using(var actual=main.Icon.ToBitmap()) {
            bool match=actual.Size==reference.Size;
            for(int y=0;match&&y<reference.Height;y++)
                for(int x=0;x<reference.Width;x++)
                    if(actual.GetPixel(x,y)!=reference.GetPixel(x,y)){match=false;break;}
            Check("Main caption and icon match the packaged MemoryCare identity",main.Text=="MemoryCare"&&match);
        }
        Call(main,"InitializeTray");
        var notification=Field<NotifyIcon>(main,"tray");
        main.WindowState=FormWindowState.Minimized;Pump(()=>notification.Visible&&!main.Visible);
        Check("Minimizing shows the branded tray icon and status",notification.Icon==main.Icon&&notification.Text.StartsWith("MemoryCare"));
        Call(main,"RestoreWindow");Pump(()=>main.Visible&&!notification.Visible);
    }
    static void CheckScrolledStatus(MainForm main,Form mode) {
        var label=Field<Label>(main,"extremeStatus");
        var panel=(Panel)label.Parent;
        string initial=label.Text;
        Capture(mode,"extreme-window");
        label.Text=string.Join("\r\n",Enumerable.Repeat("恢复入口核验失败。UserRecovery-S-1-5-21-2233445566-1122334455-9900112233-1004 的运行账号与登录用户不一致。",10))+"\r\n最后一项";
        Application.DoEvents();
        Check("Long recovery diagnostics wrap and scroll vertically",panel.VerticalScroll.Visible&&!panel.HorizontalScroll.Visible&&label.Right<=panel.ClientSize.Width);
        panel.AutoScrollPosition=new Point(0,label.Height);
        Application.DoEvents();
        Check("Last diagnostic line and recovery action are reachable",label.Bottom<=panel.ClientSize.Height&&Field<Button>(main,"extremeExit").Visible);
        Capture(mode,"extreme-long-status");
        label.Text=initial;Application.DoEvents();
        Check("Short status releases the reserved space",!panel.VerticalScroll.Visible&&panel.Height<label.Font.Height*3);
    }
    static Button Button(Form form,string text){return All(form).OfType<Button>().Single(b=>b.Text==text);}
    static ExtremeRiskDialog OpenRisk(MainForm main,Button entry){entry.PerformClick();Pump(()=>Field<ExtremeRiskDialog>(main,"extremeRiskDialog")!=null);return Field<ExtremeRiskDialog>(main,"extremeRiskDialog");}
    static void Confirm(MainForm main,ExtremeRiskDialog risk){Button(risk,ExtremeRiskDialog.ConfirmText).PerformClick();Pump(()=>Field<ExtremeRiskDialog>(main,"extremeRiskDialog")==null);}
    [STAThread] static int Main(){
        try{
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            var config=new Preferences {AutoEnabled=false,SmartAllowList=true,Stages=new[]{true,false,false,false,false,false}};config.Allowed.Add(Path.Combine(Folder,"fixture-allowed.exe"));config.Protected="fixture-protected.exe";config.Save(Path.Combine(Folder,"preferences.xml"));byte[] saved=File.ReadAllBytes(Path.Combine(Folder,"preferences.xml"));
            var memory=new MemorySnapshot {Total=16*SafePolicy.GiB,Available=10*SafePolicy.GiB,Load=37,Commit=8*SafePolicy.GiB,CommitLimit=32*SafePolicy.GiB};int actions=0;TaskCompletionSource<StageResult> pending=null;
            using(var main=new MainForm(true,new SimpleExecution(()=>memory,(i,t)=>{actions++;return pending==null?Task.FromResult(StageResult.Make(i,StageState.Completed,"isolated UI fixture")):pending.Task;}))){
                main.Show();main.RefreshStats();Application.DoEvents();var deck=Field<TabControl>(main,"workspacePages");
                CheckWindowBrand(main);
                Check("Exactly five primary sections with the approved names",deck.TabPages.Cast<TabPage>().Select(t=>t.Text).SequenceEqual(new[]{"首页","清理选项","程序保护","清理记录","高级功能"}));
                Check("Home is default and preserves three live gauges",deck.SelectedIndex==0&&All(main).OfType<MemoryGauge>().Count()==3&&Field<Button>(main,"simpleStart").Visible);
                var resultPanel=Field<TableLayoutPanel>(main,"simpleResultPanel");
                Check("Idle home hides the result card and exposes both cleanup buttons",!resultPanel.Visible&&Field<Button>(main,"ordinaryStart").Visible&&Field<Button>(main,"simpleStart").Visible);
                var ruleLink=All(main).OfType<LinkLabel>().Single(link=>link.Text=="自动规则");
                ClickLink(ruleLink);
                Check("Home automation link opens the rules tab and leaves gauges on Home",deck.SelectedIndex==1&&Field<TabControl>(main,"optionsTabs").SelectedIndex==1&&All(main).OfType<MemoryGauge>().All(g=>!g.Visible));
                Field<WorkspaceNav[]>(main,"workspaceNav")[0].PerformClick();
                Check("Idle home hides stop and progress",!Field<Button>(main,"simpleStop").Visible&&!Field<ProgressBar>(main,"simpleProgress").Visible);
                var nav=Field<WorkspaceNav[]>(main,"workspaceNav");for(int i=0;i<5;i++){nav[i].PerformClick();Application.DoEvents();Check("Sidebar reaches "+deck.TabPages[i].Text,deck.SelectedIndex==i&&nav[i].Selected);Capture(main,"page-"+i);}
                Check("Options and protection consolidate all prior controls",Field<TabControl>(main,"optionsTabs").TabPages.Count==2&&Field<TabControl>(main,"protectionTabs").TabPages.Count==3&&All(main).OfType<Button>().Any(b=>b.Text=="保存清理设置")&&All(main).OfType<Button>().Any(b=>b.Text=="确认执行计划"));
                nav[3].PerformClick();
                Check("Empty history disables the selector",!Field<ComboBox>(main,"effectHistory").Enabled);
                Check("Empty observation disables its report export",!Field<Button>(main,"effectExport").Enabled);
                Check("Empty run disables log export",!Button(main,"导出记录").Enabled);
                Check("Browsing does not mutate settings or execute cleanup",actions==0&&File.ReadAllBytes(Path.Combine(Folder,"preferences.xml")).SequenceEqual(saved)&&!Field<Preferences>(main,"preferences").AutoEnabled);
                nav[0].PerformClick();nav[0].Focus();typeof(Control).GetMethod("OnKeyDown",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(nav[0],new object[]{new KeyEventArgs(Keys.Down)});Check("Arrow navigation changes section and keyboard focus",deck.SelectedIndex==1&&nav[1].Focused);nav[0].PerformClick();
                Check("Administrator shortcut is hidden only when already elevated",All(main).OfType<Button>().Single(b=>(string)b.Tag=="admin").Visible==!Native.Admin);
                pending=new TaskCompletionSource<StageResult>();Field<Button>(main,"simpleStart").PerformClick();Pump(()=>Field<bool>(main,"busy"));Check("Running cleanup exposes an available stop action",resultPanel.Visible&&Field<Button>(main,"simpleStop").Visible&&Field<Button>(main,"simpleStop").Enabled&&Field<ProgressBar>(main,"simpleProgress").Visible);Field<Button>(main,"simpleStop").PerformClick();pending.SetResult(StageResult.Make(0,StageState.Completed,"fixture request returned"));Pump(()=>!Field<bool>(main,"busy"));Check("Cancellation preserves result and collapses activity UI",Field<Label>(main,"simpleStatus").Text=="已停止后续清理"&&!Field<Button>(main,"simpleStop").Visible&&!Field<ProgressBar>(main,"simpleProgress").Visible);
                var history=Field<ComboBox>(main,"effectHistory");var run=history.SelectedItem as CleanupRun;Check("Execution process is associated with its memory observation",run!=null&&run.Effect!=null&&run.Source=="一键安全清理"&&run.ExecutionLog.Contains("一键安全清理：")&&!run.ExecutionLog.Contains("启动："));
                var details=Field<LinkLabel>(main,"simpleDetailsLink");ClickLink(details);Check("Home detail expansion exposes actual reasons",Field<Panel>(main,"simpleDetails").Visible);Capture(main,"home-expanded");
                nav[3].PerformClick();Check("Completed observation and log can be exported",Field<Button>(main,"effectExport").Enabled&&Button(main,"导出记录").Enabled);string export=Path.Combine(Folder,"selected-log.txt");Call(main,"SaveWorkspaceLog",export,false);Check("Selected run log exports without unrelated startup content",File.ReadAllText(export)==run.ExecutionLog);Call(main,"SaveWorkspaceLog",Path.Combine(Folder,"all-log.txt"),true);Check("All-record export retains the original journal",File.ReadAllText(Path.Combine(Folder,"all-log.txt"))==Field<TextBox>(main,"journal").Text);
                nav[0].PerformClick();var entry=Field<Button>(main,"extremeLaunch");var mode=Field<Form>(main,"extremeWindow");var risk=OpenRisk(main,entry);Capture(risk,"extreme-risk");Check("Opening asks risk before showing or scanning extreme mode",!mode.Visible&&Field<object>(main,"extremePlan")==null&&Field<object>(main,"extremeRuntime")==null);Check("Approved wording and safe default are exact",((Button)risk.AcceptButton).Text=="取消"&&((Button)risk.CancelButton).Text=="取消"&&All(risk).Single(c=>c.AccessibleName=="极限模式风险说明").AccessibleDescription==ExtremeRiskDialog.Body);((Button)risk.CancelButton).PerformClick();Pump(()=>Field<ExtremeRiskDialog>(main,"extremeRiskDialog")==null);Check("Cancel does not open or execute extreme mode",!mode.Visible&&Field<object>(main,"extremeRuntime")==null);
                risk=OpenRisk(main,entry);typeof(Form).GetMethod("ProcessDialogKey",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(risk,new object[]{Keys.Enter});Pump(()=>risk.IsDisposed);Check("Default Enter cancels rather than consents",!mode.Visible);
                risk=OpenRisk(main,entry);typeof(Form).GetMethod("ProcessDialogKey",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(risk,new object[]{Keys.Escape});Pump(()=>risk.IsDisposed);Check("Escape cancels",!mode.Visible);
                risk=OpenRisk(main,entry);risk.Close();Pump(()=>Field<ExtremeRiskDialog>(main,"extremeRiskDialog")==null);Check("Closing the prompt cancels",!mode.Visible);
                risk=OpenRisk(main,entry);Confirm(main,risk);Check("Consent opens only the independent window",mode.Visible&&Field<object>(main,"extremeRuntime")==null&&Field<object>(main,"extremePlan")==null);
                Check("Extreme mode uses the product icon and its own caption",mode.Icon==main.Icon&&mode.Text==WorkspaceWindow.ExtremeTitle);
                CheckScrolledStatus(main,mode);
                risk=OpenRisk(main,entry);Check("Reawakening an already open window asks again",mode.Visible&&!risk.Approved);risk.Close();Pump(()=>Field<ExtremeRiskDialog>(main,"extremeRiskDialog")==null);Check("Cancel while open leaves that window intact",mode.Visible);mode.Close();Application.DoEvents();risk=OpenRisk(main,entry);Confirm(main,risk);Check("Closing then reopening never remembers consent",mode.Visible);mode.Close();Application.DoEvents();
                Field<Button>(main,"testLaunch").PerformClick();Application.DoEvents();var testing=Field<Form>(main,"testWindow");risk=OpenRisk(main,Field<Button>(main,"testExtreme"));Check("Test mode and the risk prompt keep the product icon",testing.Text==WorkspaceWindow.TestTitle&&testing.Icon==main.Icon&&risk.Icon==main.Icon);Check("Test-mode shortcut shares the same risk gate",testing.Visible&&!mode.Visible);risk.Close();Pump(()=>Field<ExtremeRiskDialog>(main,"extremeRiskDialog")==null);Check("Cancelling the test shortcut preserves the test window",testing.Visible);risk=OpenRisk(main,Field<Button>(main,"testExtreme"));Confirm(main,risk);Check("Test shortcut opens only after consent",mode.Visible&&!testing.Visible);mode.Close();Application.DoEvents();
                int recoveryCalls=0;using(var runningPrompt=new ExtremeRiskDialog(()=>{recoveryCalls++;return Task.FromResult(0);})){runningPrompt.Show(main);Application.DoEvents();Button(runningPrompt,"退出 / 重试恢复").PerformClick();Application.DoEvents();Check("Recovery remains usable while risk is open",recoveryCalls==1&&runningPrompt.Visible&&!runningPrompt.Approved);runningPrompt.Close();}
                Check("Navigation and risk consent never alter saved configuration",File.ReadAllBytes(Path.Combine(Folder,"preferences.xml")).SequenceEqual(saved));
                main.Size=main.MinimumSize;nav[0].PerformClick();Application.DoEvents();var viewport=deck.RectangleToScreen(deck.ClientRectangle);
                Check("Both home actions fit in the minimum window",new[]{Field<Button>(main,"ordinaryStart"),Field<Button>(main,"simpleStart")}.All(b=>b.Visible&&viewport.Contains(b.RectangleToScreen(b.ClientRectangle))));
                Capture(main,"minimum-home");main.Close();
            }
            foreach(float scale in new[]{1.25F,1.5F})using(var scaled=new MainForm(true)){
                LayoutScale.ApplyFactor(scaled,scale);scaled.Show();Pump(()=>scaled.Visible);Field<WorkspaceNav[]>(scaled,"workspaceNav")[1].PerformClick();Field<TabControl>(scaled,"optionsTabs").SelectedIndex=1;Application.DoEvents();
                var modeChoice=Field<ComboBox>(scaled,"autoMode");var thresholdChoice=Field<ComboBox>(scaled,"autoThreshold");
                Check("Scaled automatic selectors keep real usable widths at "+scale,modeChoice.Width>=260*scale&&thresholdChoice.Width>=120*scale);
                scaled.Size=scaled.MinimumSize;Application.DoEvents();Check("Minimum scaled layout keeps automatic selectors reachable at "+scale,scaled.RectangleToScreen(scaled.ClientRectangle).Contains(modeChoice.RectangleToScreen(modeChoice.ClientRectangle)));Field<WorkspaceNav[]>(scaled,"workspaceNav")[3].PerformClick();Application.DoEvents();var geometry=new List<string>();for(Control ancestor=Field<TextBox>(scaled,"effectExecution");ancestor!=null;ancestor=ancestor.Parent){var grid=ancestor as TableLayoutPanel;geometry.Add(ancestor.GetType().Name+" bounds="+ancestor.Bounds+" client="+ancestor.ClientSize+" min="+ancestor.MinimumSize+" pref="+ancestor.PreferredSize+" dock="+ancestor.Dock+(grid==null?"":" columns="+string.Join(",",grid.GetColumnWidths())+" styles="+string.Join(",",grid.ColumnStyles.Cast<ColumnStyle>().Select(c=>c.SizeType+"="+c.Width))));}File.WriteAllLines(Path.Combine(Folder,"records-geometry-"+scale+".txt"),geometry);Capture(scaled,"scaled-records-"+scale);Check("Scaled records preserve usable execution pane at "+scale,scaled.RectangleToScreen(scaled.ClientRectangle).Contains(Field<TextBox>(scaled,"effectExecution").RectangleToScreen(Field<TextBox>(scaled,"effectExecution").ClientRectangle))&&Field<TextBox>(scaled,"effectExecution").Width>=180*scale&&Field<ComboBox>(scaled,"effectHistory").MinimumSize.Width==0);scaled.Close();
            }
            File.WriteAllLines(Path.Combine(Folder,"workspace-ui-results.txt"),report);return 0;
        }catch(Exception error){report.Add(error.ToString());File.WriteAllLines(Path.Combine(Folder,"workspace-ui-results.txt"),report);return 1;}
    }
}
