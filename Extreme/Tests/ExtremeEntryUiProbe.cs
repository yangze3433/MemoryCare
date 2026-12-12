using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using MemoryCare;
using MemoryCare.Extreme;
internal static class ExtremeEntryUiProbe {
    static readonly List<string> report=new List<string>();
    static T Field<T>(MainForm form,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form);}
    static IEnumerable<Control> All(Control root){foreach(Control child in root.Controls){yield return child;foreach(var item in All(child))yield return item;}}
    static void Check(string name,bool passed){report.Add((passed?"PASS ":"FAIL ")+name);if(!passed)throw new InvalidOperationException(name);}
    static T Part<T>(object target,string name){return (T)target.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(target);}
    static void WhitelistChecks(MainForm main,Form mode){
        var defaults=All(mode).OfType<ListView>().Single(l=>l.AccessibleName=="基础功能默认白名单");
        Check("Default protection catalog is present on first open",defaults.Visible&&defaults.Items.Count==6&&defaults.View==View.Tile);
        Check("Input method protection is visible by default",defaults.Items.Cast<ListViewItem>().Any(item=>item.Text=="输入法（始终保留）"));
        var white=Field<ListView>(main,"extremeWhiteList");
        Check("Personal whitelist uses Windows medium icons with multi-selection",white.View==View.LargeIcon&&white.LargeImageList.ImageSize.Width==48&&white.MultiSelect);
        string directory=AppDomain.CurrentDomain.BaseDirectory;
        string[] paths={Path.Combine(directory,"FixtureAlpha.exe"),Path.Combine(directory,"FixtureBeta.exe"),Path.Combine(directory,"FixtureGamma.exe")};foreach(string path in paths)File.Copy(typeof(ExtremeEntryUiProbe).Assembly.Location,path);
        var candidates=paths.Select((path,index)=>new ApplicationChoice {Path=path,Name=new[]{"Alpha Test App","Beta Test App","Gamma Test App"}[index]}).ToArray();
        using(var picker=new ApplicationPicker(candidates,new string[0])){
            picker.Show(mode);Application.DoEvents();var list=Part<ListView>(picker,"applications");var search=Part<TextBox>(picker,"search");
            Check("Picker caption uses the application icon",picker.Icon==main.Icon&&picker.Text=="选择保留的应用");
            Check("Picker displays real application icon keys at medium size",list.View==View.LargeIcon&&list.LargeImageList.ImageSize.Width==48&&list.Items.Count==3&&list.Items.Cast<ListViewItem>().All(i=>i.ImageKey!="application"));
            list.Items[0].Checked=true;list.Items[1].Checked=true;search.Text="Gamma";Application.DoEvents();
            Check("Searching retains multiple checked applications",list.Items.Count==1&&picker.SelectedPaths.Length==2);
            search.Text="";Application.DoEvents();
            Check("Checked state survives clearing the search",list.Items[0].Checked&&list.Items[1].Checked);
            Part<Button>(picker,"add").PerformClick();Application.DoEvents();
            Check("One Add action accepts the whole checked batch",picker.DialogResult==DialogResult.OK&&picker.SelectedPaths.Length==2);
            typeof(MainForm).GetMethod("AddExtremeApplications",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(main,new object[]{picker.SelectedPaths});
        }
        var saved=ExtremePreferences.Load(Path.Combine(directory,"extreme-whitelist.xml"));
        Check("Bulk application choices are persisted as exact paths",saved.WhiteImages.SetEquals(paths.Take(2))&&white.Items.Count==2);
        var modeTabs=All(mode).OfType<TabControl>().First();modeTabs.SelectedTab=modeTabs.TabPages.Cast<TabPage>().Single(t=>t.Text=="自选白名单");Application.DoEvents();
        Check("Saved personal entries retain application icons",white.Items.Cast<ListViewItem>().All(i=>i.ImageKey!="application"&&white.LargeImageList.Images.ContainsKey(i.ImageKey)));
        using(var bitmap=new System.Drawing.Bitmap(mode.Width,mode.Height)){mode.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(Path.Combine(directory,"personal-whitelist-preview.png"));}
        string whitelistFile=Path.Combine(directory,"extreme-whitelist.xml"),backup=whitelistFile+".saved";
        File.Move(whitelistFile,backup);Directory.CreateDirectory(whitelistFile);
        try {
            foreach(ListViewItem item in white.Items)item.Selected=true;
            All(mode).OfType<Button>().Single(b=>b.Text=="移除选中的任务").PerformClick();Application.DoEvents();
            Check("Failed whitelist save restores the previously protected applications",Field<ExtremePreferences>(main,"extremePreferences").WhiteImages.SetEquals(paths.Take(2))&&white.Items.Count==2);
            Check("Failed whitelist save is reported visibly",Field<Label>(main,"extremeStatus").Text.Contains("保存失败"));
            Check("An unreadable whitelist locks saving until it is reloaded",!All(mode).OfType<Button>().Single(b=>b.Text=="保存极限模式白名单").Enabled);
        } finally {Directory.Delete(whitelistFile);File.Move(backup,whitelistFile);}
        All(mode).OfType<Button>().Single(b=>b.Text=="重新加载").PerformClick();Application.DoEvents();
        foreach(ListViewItem item in white.Items)item.Selected=true;
        All(mode).OfType<Button>().Single(b=>b.Text=="移除选中的任务").PerformClick();Application.DoEvents();
        Check("Multiple personal choices can be removed in one operation",ExtremePreferences.Load(Path.Combine(directory,"extreme-whitelist.xml")).WhiteImages.Count==0&&defaults.Items.Count==6);
        using(var picker=new ApplicationPicker(candidates,new string[0])){
            picker.Show(mode);Application.DoEvents();var list=Part<ListView>(picker,"applications");list.Items[0].Selected=true;list.Items[2].Selected=true;
            Check("Explorer-style multi-selection is accepted without checkboxes",list.MultiSelect&&picker.SelectedPaths.Length==2);
            All(picker).OfType<Button>().Single(b=>b.Text=="清空选择").PerformClick();Check("Clear selection resets the complete batch",picker.SelectedPaths.Length==0);picker.Close();
        }
        using(var picker=new ApplicationPicker(candidates.Concat(new[]{candidates[0]}),new[]{paths[0].ToUpperInvariant()})){
            picker.Show(mode);Application.DoEvents();var list=Part<ListView>(picker,"applications");
            Check("Existing personal choices are excluded and duplicate paths collapse",list.Items.Count==2);
            Part<TextBox>(picker,"search").Text="Beta";Application.DoEvents();All(picker).OfType<Button>().Single(b=>b.Text=="全选当前结果").PerformClick();
            Check("Select-all applies only to the current filtered results",picker.SelectedPaths.Length==1&&picker.SelectedPaths[0]==paths[1]);picker.Close();
        }
        using(var icons=new ApplicationIcons())Check("Missing application icons fall back safely",icons.Key(Path.Combine(directory,"missing-program.exe"))=="application");
        var records=new[]{new ProcessRecord {Pid=11,Verified=true,Session=1,Sid="user",Name="FixtureAlpha.exe",Image=paths[0]},new ProcessRecord {Pid=12,Verified=true,Session=1,Sid="user",Name="FixtureAlpha.exe",Image=paths[0]},new ProcessRecord {Pid=13,Verified=true,Session=1,Sid="user",Name="FixtureBeta.exe",Image=paths[1]},new ProcessRecord {Pid=14,Verified=false,Session=1,Sid="user",Name="FixtureGamma.exe",Image=paths[2]},new ProcessRecord {Pid=15,Verified=true,Session=2,Sid="other",Name="FixtureGamma.exe",Image=paths[2]}};
        Check("Running application list deduplicates subprocesses and rejects other identities",ApplicationChoice.FromProcesses(records,1,"user").Length==2);
    }
    static void InvalidConfigChecks(){
        var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,ExtremePreferences.FileName);
        string invalid="<ExtremePreferences version=\"1\"><Application>";
        File.WriteAllText(path,invalid);
        using(var app=new MainForm(true)) {
            var mode=Field<Form>(app,"extremeWindow");
            var editors=All(mode).OfType<Button>().ToList();
            Check("Broken XML explicitly locks plan and save actions",!editors.Single(b=>b.Text=="扫描并生成只读计划").Enabled&&
                !editors.Single(b=>b.Text=="保存极限模式白名单").Enabled&&!Field<Button>(app,"extremeEnter").Enabled);
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(MainForm).GetMethod("SaveExtremePreferences",flags).Invoke(app,null);
            var task=(System.Threading.Tasks.Task)typeof(MainForm).GetMethod("ScanExtreme",flags).Invoke(app,null);
            Check("Broken XML cannot be overwritten or scanned by a direct call",task.IsCompleted&&Field<ExtremePlan>(app,"extremePlan")==null&&File.ReadAllText(path)==invalid);
            File.WriteAllText(path,"<ExtremePreferences version=\"1\" forceApplications=\"true\" />");
            typeof(MainForm).GetMethod("ReloadWhitelist",flags).Invoke(app,null);
            Check("A repaired file explicitly reloads and never authorizes force",editors.Single(b=>b.Text=="保存极限模式白名单").Enabled&&!Field<CheckBox>(app,"extremeForce").Checked);
            File.WriteAllText(path,"<ExtremePreferences version=\"1\"><Unknown/></ExtremePreferences>");
            Check("Unsupported entries invalidate the saved plan",!(bool)typeof(MainForm).GetMethod("VerifyWhitelist",flags).Invoke(app,null));
            var missing=new ExtremePreferences();missing.WhiteImages.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Gone.exe"));missing.Save(path);
            typeof(MainForm).GetMethod("ReloadWhitelist",flags).Invoke(app,null);
            bool refused=false;
            try {missing.Options();}catch(InvalidDataException){refused=true;}
            Check("A stale path is visible and cannot authorize a plan",refused&&Field<Label>(app,"extremeWhiteSummary").Text.Contains("失效"));
            File.Delete(path);
            typeof(MainForm).GetMethod("ReloadWhitelist",flags).Invoke(app,null);
            Check("Disappeared settings cannot be accepted during a session",Field<string>(app,"extremeReadError")!=null);
            typeof(MainForm).GetMethod("DisposeExtremeWindow",flags).Invoke(app,null);
        }
        using(var empty=new ExtremeRuntime()){
            bool failed=false;
            try{empty.Exit(s=>{});}catch(InvalidOperationException){failed=true;}
            Check("A new runtime cannot certify a recovery without a session",!empty.HasSession&&failed);
        }
        bool denied=false;
        try {Installation.RequireProtected(Application.ExecutablePath);}catch(UnauthorizedAccessException){denied=true;}
        Check("Test and portable binaries cannot elevate themselves",denied);
    }
    [STAThread] static int Main(){
        try{
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using(var main=new MainForm(true)){
                main.Show();Application.DoEvents();
                var tabs=All(main).OfType<TabControl>().First();
                var launch=All(main).OfType<Button>().Single(b=>b.Text=="极限模式");
                Form risk=null;
                Check("Extreme mode is a separate header entry",launch.Visible&&!tabs.TabPages.Cast<TabPage>().Any(t=>t.Text.Contains("极限")));
                launch.PerformClick();Application.DoEvents();risk=Field<Form>(main,"extremeRiskDialog");if(risk==null)throw new InvalidOperationException("Risk confirmation missing");All(risk).OfType<Button>().Single(b=>b.Text==ExtremeRiskDialog.ConfirmText).PerformClick();Application.DoEvents();
                var mode=Field<Form>(main,"extremeWindow");
                Check("Entry opens an independently owned window",mode.Visible&&mode!=main&&mode.Owner==main);
                Check("Opening entry never enters the mode",Field<object>(main,"extremeRuntime")==null);
                Check("Normal cleanup actions wait while mode window is open",!Field<Button>(main,"smartStart").Enabled&&!Field<Button>(main,"simpleStart").Enabled&&!Field<TableLayoutPanel>(main,"autoPanel").Enabled);
                Check("Mode has its own whitelist and recovery controls",All(mode).OfType<TabPage>().Any(t=>t.Text=="自选白名单")&&All(mode).OfType<Button>().Any(b=>b.Text=="退出 / 重试恢复"));
                WhitelistChecks(main,mode);
                mode.Close();Application.DoEvents();
                Check("Closing inactive mode window returns to normal without exiting",main.Visible&&!mode.Visible&&!mode.IsDisposed&&Field<Button>(main,"smartStart").Enabled&&Field<Button>(main,"simpleStart").Enabled);
                launch.PerformClick();Application.DoEvents();risk=Field<Form>(main,"extremeRiskDialog");if(risk==null)throw new InvalidOperationException("Risk confirmation missing");All(risk).OfType<Button>().Single(b=>b.Text==ExtremeRiskDialog.ConfirmText).PerformClick();Application.DoEvents();
                Check("Reopening reuses the same intact mode window",mode.Visible&&mode==Field<Form>(main,"extremeWindow"));
                mode.Close();main.Close();Application.DoEvents();
                Check("Closing main window disposes the separate mode window",mode.IsDisposed);
            }
            InvalidConfigChecks();
            File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"extreme-entry-ui-results.txt"),report);return 0;
        }catch(Exception e){report.Add(e.ToString());File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"extreme-entry-ui-results.txt"),report);return 1;}
    }
}
