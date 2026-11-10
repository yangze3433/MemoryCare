using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Xml.Linq;
using MemoryCare;

// Runs the actual WinForms controls in a dedicated test executable directory.
// An empty allowed list, a working-set-only stage and disabled globals prevent
// automatic requests from targeting existing applications or system caches.
internal static class AutomationUiProbe {
    static readonly List<string> report=new List<string>();
    static void Check(string name,bool passed){report.Add((passed?"PASS ":"FAIL ")+name);if(!passed)throw new InvalidOperationException(name);}
    static T Field<T>(MainForm form,string name){return (T)typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);}
    static IEnumerable<Control> All(Control root){foreach(Control child in root.Controls){yield return child;foreach(var nested in All(child))yield return nested;}}
    [STAThread] static int Main(){
        string directory=AppDomain.CurrentDomain.BaseDirectory;
        string settingsFile=Path.Combine(directory,"preferences.xml");
        try{
            if(File.Exists(settingsFile))throw new InvalidOperationException("Use a new dedicated UI probe directory.");
            var initial=new Preferences {SmartAllowList=true,AutoEnabled=false,AutoGlobals=false,AutoThreshold=100,AutoMinutes=60,Stages=new[]{true,false,false,false,false,false}};
            initial.Save(settingsFile);
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using(var form=new MainForm(true)){
                form.Show();Application.DoEvents();
                var tabs=Field<TabControl>(form,"workspacePages");tabs.SelectedIndex=1;Field<TabControl>(form,"optionsTabs").SelectedIndex=1;Application.DoEvents();
                Field<CheckBox>(form,"autoEnabled").Checked=true;
                Field<ComboBox>(form,"autoMode").SelectedIndex=2;
                Field<ComboBox>(form,"autoSustain").SelectedItem=60;
                Field<ComboBox>(form,"autoCooldown").SelectedItem=10;
                var save=All(form).OfType<Button>().Single(b=>b.Text=="保存清理设置");
                Check("Settings save remains visible without scrolling",save.Visible&&save.Bottom<=tabs.SelectedTab.ClientSize.Height);
                save.PerformClick();Application.DoEvents();
                var read=Preferences.Load(settingsFile);
                Check("Real save button persists combined trigger and timing",read.AutoEnabled&&read.AutoMode==2&&read.AutoMinutes==60&&read.AutoThreshold==100&&read.AutoSustainSeconds==60&&read.AutoCooldownMinutes==10);
                Check("UI probe retains empty allowed list and refuses global operations",read.SmartAllowList&&read.Allowed.Count==0&&!read.AutoGlobals&&read.Stages.SequenceEqual(initial.Stages));
                tabs.SelectedIndex=1;Field<TabControl>(form,"optionsTabs").SelectedIndex=0;Application.DoEvents();
                var pause=Field<Button>(form,"autoPause");pause.PerformClick();Application.DoEvents();
                Check("Actual pause button pauses the live scheduler",Field<SmartSchedule>(form,"schedule").IsPaused(DateTime.UtcNow)&&pause.Text=="恢复自动清理");
                Check("Paused status is visible",Field<Label>(form,"autoStatus").Text.Contains("已暂停"));
                pause.PerformClick();Application.DoEvents();
                Check("Actual resume button restores trigger monitoring",!Field<SmartSchedule>(form,"schedule").IsPaused(DateTime.UtcNow)&&Field<Label>(form,"autoStatus").Text.Contains("自动清理已开启"));
                Field<CheckBox>(form,"autoEnabled").Checked=false;tabs.SelectedIndex=1;Field<TabControl>(form,"optionsTabs").SelectedIndex=1;Application.DoEvents();save.PerformClick();
                Check("Disabling automation persists after using pause",!Preferences.Load(settingsFile).AutoEnabled);
                Field<ListView>(form,"smartStages").Items[1].Checked=true;Field<TextBox>(form,"protection").Text="FixtureProtection.exe";
                Check("Unsaved stage selection cannot change the automatic execution plan",Field<Preferences>(form,"preferences").Stages.SequenceEqual(initial.Stages));
                string backup=settingsFile+".saved";File.Move(settingsFile,backup);Directory.CreateDirectory(settingsFile);
                try{Field<CheckBox>(form,"autoEnabled").Checked=true;save.PerformClick();Check("Failed save cannot enable automatic cleanup in memory",!Field<Preferences>(form,"preferences").AutoEnabled&&Field<Label>(form,"autoSaveStatus").Text.Contains("保存失败"));Check("Failed save preserves automatic stages and protection rules",Field<Preferences>(form,"preferences").Stages.SequenceEqual(initial.Stages)&&Field<Preferences>(form,"preferences").Protected==initial.Protected);}
                finally{Directory.Delete(settingsFile);File.Move(backup,settingsFile);}
                var saveList=typeof(MainForm).GetMethod("SavePreferences",BindingFlags.Instance|BindingFlags.NonPublic);
                var candidate=Field<Preferences>(form,"preferences").Copy();
                string fixturePath=Path.Combine(directory,"AllowedFixture.exe");
                candidate.Allowed.Add(fixturePath);
                File.Move(settingsFile,backup);Directory.CreateDirectory(settingsFile);
                try{
                    bool saved=(bool)saveList.Invoke(form,new object[]{candidate});
                    Check("Failed addition cannot authorize a new application",!saved&&Field<Preferences>(form,"preferences").Allowed.Count==0&&Field<ListBox>(form,"allowedPrograms").Items.Count==0);
                    Check("Failed list save preserves persisted protection and live extra protection",Field<Preferences>(form,"preferences").Protected==initial.Protected&&Field<TextBox>(form,"protection").Text=="FixtureProtection.exe");
                }finally{Directory.Delete(settingsFile);File.Move(backup,settingsFile);}
                Check("Retry commits the candidate list and protection",(bool)saveList.Invoke(form,new object[]{candidate})&&Preferences.Load(settingsFile).Allowed.Contains(fixturePath)&&Preferences.Load(settingsFile).Protected=="FixtureProtection.exe");
                tabs.SelectedIndex=2;Field<TabControl>(form,"protectionTabs").SelectedIndex=1;Application.DoEvents();
                var allowed=Field<ListBox>(form,"allowedPrograms");allowed.SelectedIndex=0;
                var remove=All(form).OfType<Button>().Single(b=>b.Text=="移除选中允许项");
                File.Move(settingsFile,backup);Directory.CreateDirectory(settingsFile);
                try{
                    remove.PerformClick();
                    Check("Failed removal keeps the active list and visible selection",Field<Preferences>(form,"preferences").Allowed.Contains(fixturePath)&&allowed.Items.Contains(fixturePath)&&allowed.SelectedIndex==0);
                    Check("List failure has visible feedback",Field<Label>(form,"safeStatus").Text.Contains("保存失败")&&Field<TextBox>(form,"journal").Text.Contains("保存失败"));
                }finally{Directory.Delete(settingsFile);File.Move(backup,settingsFile);}
                remove.PerformClick();
                Check("Retried removal updates memory display and disk",Field<Preferences>(form,"preferences").Allowed.Count==0&&allowed.Items.Count==0&&Preferences.Load(settingsFile).Allowed.Count==0);
                var memory=new MemorySnapshot {Total=16*SafePolicy.GiB,Available=SafePolicy.GiB,Commit=8*SafePolicy.GiB,CommitLimit=32*SafePolicy.GiB,Load=80};
                var start=typeof(MainForm).GetMethod("StartEffectObservation",BindingFlags.Instance|BindingFlags.NonPublic);
                for(int n=0;n<8;n++)start.Invoke(form,new object[]{memory,memory,new[]{StageResult.Make(0,StageState.Completed,"")},false});
                Check("Observation history is bounded to five reports",Field<ComboBox>(form,"effectHistory").Items.Count==5);
                Check("Observation is accessible from the main tab bar",tabs.TabPages.Cast<TabPage>().Any(t=>t.Text=="清理记录"));
                tabs.SelectedTab=tabs.TabPages.Cast<TabPage>().Single(t=>t.Text=="清理记录");Application.DoEvents();
                using(var bitmap=new System.Drawing.Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(Path.Combine(directory,"effects-ui-fixture.png"));}
                var actual=MemorySnapshot.Read();start.Invoke(form,new object[]{actual,actual,new[]{StageResult.Make(0,StageState.Completed,"")},false});
                var clock=System.Diagnostics.Stopwatch.StartNew();
                while(Field<CleanupEffect>(form,"currentEffect").State==EffectState.Observing&&clock.Elapsed.TotalSeconds<75){Application.DoEvents();System.Threading.Thread.Sleep(50);}
                var observation=Field<CleanupEffect>(form,"currentEffect");
                Check("Real UI timer completes sixty seconds of read-only sampling",observation.State==EffectState.Completed&&observation.Samples.Last().Seconds>=60&&observation.Samples.Count>=15);
                var evidence=observation.Export();evidence.Root.SetAttributeValue("testFixtureOnly",true);evidence.Root.SetAttributeValue("cleanupWasPerformed",false);evidence.Save(Path.Combine(directory,"readonly-observation-test.xml"));
                form.Close();
            }
            File.WriteAllLines(Path.Combine(directory,"automation-ui-results.txt"),report);return 0;
        }catch(Exception error){report.Add(error.ToString());File.WriteAllLines(Path.Combine(directory,"automation-ui-results.txt"),report);return 1;}
    }
}
