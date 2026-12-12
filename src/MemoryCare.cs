using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly:System.Reflection.AssemblyVersion("2.0.1.0")]
[assembly:System.Reflection.AssemblyFileVersion("2.0.1.0")]

namespace MemoryCare
{
    internal sealed class Candidate {
        internal int Pid; internal string Name, Reason,Path; internal long Creation, WorkingSet;
    }
    internal sealed partial class MainForm : WorkspaceWindow
    {
        readonly Label health=new Label();
        readonly ListView processes=new ListView();
        readonly TextBox protection=new TextBox(), journal=new TextBox();
        readonly CheckBox unlock=new CheckBox();
        readonly ComboBox volumes=new ComboBox();
        readonly List<Button> actionButtons=new List<Button>();
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        Preferences preferences=new Preferences();
        string preferencesReadError;
        readonly string preferencesPath,extremePreferencesPath;
        bool automaticSystemConsent;
        readonly ListBox allowedPrograms=new ListBox();
        readonly Label allowListStatus=new Label();
        readonly ListView planView=new ListView();
        readonly Label safeStatus=new Label();
        readonly List<Candidate> preparedPlan=new List<Candidate>();
        Button executePlan,cancelBatch;
        CancellationTokenSource batchCancellation;
        DateTime planCreatedUtc;
        readonly string[] names={"修改后的页面列表","待机列表 · 仅优先级 0","待机列表 · 全部","系统文件缓存","修改后的文件缓存","注册表缓存","合并内存列表"};
        readonly string[] explanations={
            "写回已修改页面，可能引起磁盘写入和短暂卡顿。",
            "仅回收优先级 0 的待机页。",
            "清空全部待机缓存，再次打开文件或应用可能变慢。",
            "整理文件缓存工作集，后续访问可能需要重新读盘。",
            "写回所选磁盘的文件缓存，写入可能耗时。",
            "写回注册表缓存，保留键值，期间可能短暂停顿。",
            "合并相同的物理页，可能增加 CPU 占用。"};
        const int CleanupIntervalSeconds=5;
        internal static bool CleanupReady(DateTime last,DateTime now) {
            return now-last>=TimeSpan.FromSeconds(CleanupIntervalSeconds);
        }
        static string CleanupIntervalNotice {get{return "两次清理至少间隔 "+CleanupIntervalSeconds+" 秒。";}}
        bool busy; DateTime lastAction=DateTime.MinValue;
        internal static string UserSettingsDirectory {get {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MemoryCare");
        }}
        internal MainForm(bool preview=false,SimpleExecution simpleExecution=null) {
            string folder=preview?AppDomain.CurrentDomain.BaseDirectory:UserSettingsDirectory;
#if EXTREME_VM_TEST
            folder=AppDomain.CurrentDomain.BaseDirectory;
#endif
            preferencesPath=Path.Combine(folder,"preferences.xml");
            extremePreferencesPath=Path.Combine(folder,Extreme.ExtremePreferences.FileName);
            SuspendLayout();suppliedSimpleExecution=simpleExecution;
            Text=ProductNameText; Size=new Size(1120,740); MinimumSize=new Size(940,640);
            StartPosition=FormStartPosition.CenterScreen; Font=new Font("Microsoft YaHei UI",10F); BackColor=WorkspaceColors.Canvas;ForeColor=WorkspaceColors.Ink;
            AutoScaleMode=AutoScaleMode.None;
            InitializeWorkspace();
            timer.Interval=3000;timer.Tick+=async delegate {Native.ObserveForeground();RefreshStats();ObserveCleanupEffect();await PollAutomation();
#if EXTREME_PREVIEW
                await PollExtremeClose();
#endif
            };timer.Start();
            if(!preview) Shown+=async delegate {RefreshStats(); await RefreshProcesses();};
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {
                bool extremeBusy=false;
#if EXTREME_PREVIEW
                extremeBusy=extremeRuntime!=null;
#endif
                if(busy&&!extremeBusy&&e.CloseReason!=CloseReason.WindowsShutDown&&e.CloseReason!=CloseReason.TaskManagerClosing) {e.Cancel=true;MessageBox.Show(this,"Windows 正在处理当前请求，请等待完成后关闭。","操作进行中");}
            };
#if EXTREME_PREVIEW
            FormClosing+=async delegate(object sender,FormClosingEventArgs e) {
                if(extremeRuntime==null)return;
                if(e.CloseReason==CloseReason.WindowsShutDown){return;}
                extremeCloseRequested=true;
                if(extremeTransition){e.Cancel=true;extremeCloseRequested=true;extremeRuntime.RequestStop();extremeStatus.Text="已收到关闭请求，等待当前步骤结束并恢复系统。";return;}
                if(busy){e.Cancel=true;extremeRuntime.RequestStop();if(batchCancellation!=null)batchCancellation.Cancel();extremeStatus.Text="已收到关闭请求，等待当前清理结束并恢复系统。";return;}
                if(!e.Cancel){e.Cancel=true;await ExitExtreme(true);}
            };
#endif
            FormClosed+=delegate {timer.Dispose();if(testWindow!=null&&!testWindow.IsDisposed)testWindow.Dispose();
#if EXTREME_PREVIEW
                DisposeExtremeWindow();
#endif
            };
            try {preferences=Preferences.Load(preferencesPath);protection.Text=preferences.Protected;RefreshAllowList();}catch(Exception e){preferences=new Preferences {SmartAllowList=true};preferencesReadError=e.Message;Log("读取程序保护设置失败："+e.Message);}
            protection.TextChanged+=delegate {InvalidatePlan();};
            Log("启动："+(Native.Admin?"管理员模式":"普通权限模式")+"。没有执行清理操作。保存名单后可跨启动保留。");
            if(!Native.ForegroundTrackingActive)Log("前台事件监听不可用：常规运行时将保护所有目标。");
            LoadSmartControls();if(!preview)InitializeTray();
            UpdateButtons();LayoutScale.Apply(this);ResumeLayout(true);
        }
        Button Button(string text, EventHandler click) {
            var b=new Button {Text=text,AutoSize=true,MinimumSize=new Size(100,32),Padding=new Padding(8,1,8,1),FlatStyle=FlatStyle.Flat,
                BackColor=Color.White,ForeColor=WorkspaceColors.Ink,Margin=new Padding(4),Cursor=Cursors.Hand};
            b.FlatAppearance.BorderColor=WorkspaceColors.Rule;b.UseVisualStyleBackColor=false;b.Click+=click;return b;
        }
        static void StylePrimary(Button button) {
            button.BackColor=WorkspaceColors.Accent;button.ForeColor=Color.White;button.FlatAppearance.BorderColor=WorkspaceColors.Accent;
        }
        void BuildWorking(TabPage page) {
            var panel=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=1,RowCount=4};
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute,30));panel.RowStyles.Add(new RowStyle(SizeType.Absolute,40));panel.RowStyles.Add(new RowStyle(SizeType.Percent,100));panel.RowStyles.Add(new RowStyle(SizeType.Absolute,50));page.Controls.Add(panel);
            panel.Controls.Add(new Label {Text="额外保护的程序名（用分号分隔，编辑立即生效）",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,0);
            protection.Text="";protection.Dock=DockStyle.Fill;panel.Controls.Add(protection,0,1);
            processes.Dock=DockStyle.Fill;processes.View=View.Details;processes.CheckBoxes=true;processes.FullRowSelect=true;processes.HideSelection=false;
            processes.Columns.Add("程序",190);processes.Columns.Add("PID",70);processes.Columns.Add("工作集",110);processes.Columns.Add("检查结果",490);
            processes.ItemCheck+=delegate(object sender,ItemCheckEventArgs e) {var c=processes.Items[e.Index].Tag as Candidate;if(c!=null && c.Reason!=null)e.NewValue=CheckState.Unchecked;};panel.Controls.Add(processes,0,2);
            var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill};
            var refresh=Button("刷新进程列表",async delegate {await RefreshProcesses();});buttons.Controls.Add(refresh);actionButtons.Add(refresh);
            var trim=Button("整理选中的工作集",async delegate {await TrimSelected();});buttons.Controls.Add(trim);actionButtons.Add(trim);
            var add=Button("勾选程序加入允许名单",delegate {AddAllowed();});buttons.Controls.Add(add);actionButtons.Add(add);
            var save=Button("保存保护名单",delegate {SavePreferences();});buttons.Controls.Add(save);actionButtons.Add(save);panel.Controls.Add(buttons,0,3);
        }
        void BuildConservative(TabPage page) {
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=1,RowCount=4};page.Controls.Add(layout);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,47));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,38));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.Controls.Add(new Label {Dock=DockStyle.Fill,Text="内存紧张时，从允许名单中选取最多 10 个闲置进程。确认计划后开始整理。"},0,0);
            safeStatus.Dock=DockStyle.Fill;safeStatus.ForeColor=Color.FromArgb(34,89,123);safeStatus.Text="等待生成计划。";layout.Controls.Add(safeStatus,0,1);
            var row=new FlowLayoutPanel {Dock=DockStyle.Fill};
            var prepare=Button("生成整理计划",async delegate {await PreparePlan();});row.Controls.Add(prepare);actionButtons.Add(prepare);
            executePlan=Button("确认执行计划",async delegate {await ExecutePlan();});executePlan.Tag="plan";row.Controls.Add(executePlan);actionButtons.Add(executePlan);
            cancelBatch=Button("停止后续整理",delegate {if(batchCancellation!=null)batchCancellation.Cancel();});cancelBatch.Enabled=false;row.Controls.Add(cancelBatch);layout.Controls.Add(row,0,2);
            planView.Dock=DockStyle.Fill;planView.View=View.Details;planView.FullRowSelect=true;planView.Columns.Add("程序",150);planView.Columns.Add("PID",65);planView.Columns.Add("工作集快照",100);planView.Columns.Add("检查结果 / 完整程序路径",630);layout.Controls.Add(planView,0,3);
        }
        void BuildAllowList(TabPage page) {
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=1,RowCount=4};page.Controls.Add(layout);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,47));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
            allowListStatus.Dock=DockStyle.Fill;layout.Controls.Add(allowListStatus,0,3);
            layout.Controls.Add(new Label {Dock=DockStyle.Fill,Text="允许名单按 EXE 完整路径匹配。保护名单优先，前台和忙碌的程序会跳过。"},0,0);
            allowedPrograms.Dock=DockStyle.Fill;allowedPrograms.SelectionMode=SelectionMode.MultiExtended;allowedPrograms.HorizontalScrollbar=true;layout.Controls.Add(allowedPrograms,0,1);
            var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill};var remove=Button("移除选中允许项",delegate {var candidate=preferences.Copy();foreach(var p in allowedPrograms.SelectedItems.Cast<string>().ToArray())candidate.Allowed.Remove(p);SavePreferences(candidate);});buttons.Controls.Add(remove);actionButtons.Add(remove);
            var save=Button("保存当前名单",delegate {SavePreferences();});buttons.Controls.Add(save);actionButtons.Add(save);layout.Controls.Add(buttons,0,2);
            var browse=Button("选择程序加入允许名单",delegate {using(var dialog=new OpenFileDialog {Filter="Windows 程序|*.exe",CheckFileExists=true,Multiselect=false})if(dialog.ShowDialog(this)==DialogResult.OK){string path=System.IO.Path.GetFullPath(dialog.FileName);if(path.StartsWith(@"\\")){MessageBox.Show(this,"请选择本地程序。");return;}var candidate=preferences.Copy();candidate.Allowed.Add(path);SavePreferences(candidate);}});buttons.Controls.Add(browse);actionButtons.Add(browse);
        }
        void RefreshAllowList() {allowedPrograms.Items.Clear();foreach(var path in preferences.Allowed.OrderBy(x=>x))allowedPrograms.Items.Add(path);}
        void InvalidatePlan() {preparedPlan.Clear();planView.Items.Clear();safeStatus.Text="允许名单 "+preferences.Allowed.Count+" 个程序。请先生成计划。";if(executePlan!=null)executePlan.Enabled=false;}
        bool SavePreferences(Preferences candidate=null) {
            if(busy)return false;
            candidate=candidate??preferences.Copy();
            candidate.Protected=protection.Text;
            try {
                candidate.Save(preferencesPath);
                preferences=candidate;preferencesReadError=null;
                RefreshAllowList();
                InvalidatePlan();
                allowListStatus.ForeColor=Color.FromArgb(24,115,68);
                allowListStatus.Text="已保存并应用清理设置与任务名单。";
                Log(allowListStatus.Text);
                return true;
            }catch(Exception error){
                string message="保存失败，允许名单保留原值；输入框中的额外保护仍在本次运行生效："+error.Message;
                safeStatus.Text=message;
                allowListStatus.ForeColor=Color.Firebrick;
                allowListStatus.Text=message;
                Log(message);
                return false;
            }
        }
        void AddAllowed() {
            if(busy)return;
            var candidate=preferences.Copy();
            foreach(var item in processes.CheckedItems.Cast<ListViewItem>()) {
                var c=(Candidate)item.Tag;IntPtr h=Native.OpenProcess(0x1000,false,c.Pid);
                if(h==IntPtr.Zero){Log(c.Name+"：无法核实身份，不加入允许名单。");continue;}
                try {long creation;string reason=Native.Validate(h,c.Pid,c.Creation,protection.Text,out creation);if(reason!=null){Log(c.Name+"："+reason);continue;}string path=Native.ImagePath(h);candidate.Allowed.Add(path);Log("待保存允许项："+path);}catch(Exception e){Log("未加入："+e.Message);}finally {Native.CloseHandle(h);}
            }
            SavePreferences(candidate);
        }
        List<Candidate> ReadProtectedProcesses(string extra) {
            var whitelist=LoadWorkingSetWhitelist();
            var tree=WorkingSetTargets.ReadTree();
            var entries=ReadProcesses(extra);
            WorkingSetTargets.ApplyProtection(entries,tree,whitelist,extra);
            return entries;
        }
        async Task<Candidate[]> RecheckSelection(Candidate[] selected,string extra) {
            var current=(await Task.Run(()=>ReadProtectedProcesses(extra))).ToDictionary(c=>c.Pid);
            var verified=new List<Candidate>();
            foreach(var previous in selected) {
                Candidate live;
                if(!current.TryGetValue(previous.Pid,out live)||live.Creation!=previous.Creation||
                   !string.Equals(live.Path,previous.Path,StringComparison.OrdinalIgnoreCase)) {
                    Log(previous.Name+" 已退出或身份变化，跳过。");continue;
                }
                if(live.Reason!=null){Log(live.Name+" 已保护，跳过。"+live.Reason);continue;}
                verified.Add(live);
            }
            return verified.ToArray();
        }
        async Task PreparePlan() {
            if(busy)return;InvalidatePlan();busy=true;UpdateButtons();string extra=protection.Text;
            try {
                var memory=MemorySnapshot.Read();string blocked=SafePolicy.BlockReason(memory);
                if(blocked!=null){safeStatus.Text=blocked+"。目标可用内存："+Native.Format(SafePolicy.Target(memory.Total))+"。";Log("保守整理："+blocked);return;}
                var allowed=preferences.Allowed.ToArray();var entries=await Task.Run(()=>ReadProtectedProcesses(extra));
                foreach(var c in entries.Where(x=>!string.IsNullOrEmpty(x.Path) && allowed.Contains(x.Path,StringComparer.OrdinalIgnoreCase)).OrderByDescending(x=>x.WorkingSet)) {
                    string reason=SafePolicy.CandidateReason(c.Reason,c.Path,c.WorkingSet,c.Creation,allowed)??Native.CooldownReason(c.Pid,c.Creation);
                    if(reason==null && preparedPlan.Count>=10)reason="超过本批 10 个目标限制";
                    if(reason==null)preparedPlan.Add(c);
                    var item=new ListViewItem(new[]{c.Name,c.Pid.ToString(),Native.Format((ulong)Math.Max(0,c.WorkingSet)),(reason??"候选 · 执行前继续检查 CPU / I/O")+" / "+c.Path});if(reason!=null)item.ForeColor=Color.Gray;planView.Items.Add(item);
                }
                safeStatus.Text="计划包含 "+preparedPlan.Count+" 个候选，目标可用内存 "+Native.Format(SafePolicy.Target(memory.Total))+"。工作集快照不等于可释放量。";Log(safeStatus.Text);
                planCreatedUtc=DateTime.UtcNow;
            }catch(Exception e){InvalidatePlan();safeStatus.Text="生成计划失败："+e.Message;Log(safeStatus.Text);}finally {busy=false;UpdateButtons();}
        }
        async Task ExecutePlan() {
            if(busy || preparedPlan.Count==0 || !Cooldown())return;
            if(DateTime.UtcNow-planCreatedUtc>TimeSpan.FromMinutes(2)){InvalidatePlan();MessageBox.Show(this,"计划已超过两分钟，请重新生成。");return;}
            var entries=preparedPlan.ToArray();string extra=protection.Text;
            if(MessageBox.Show(this,"将逐个检查 "+entries.Length+" 个允许名单中的目标。活跃目标会跳过，内存达到目标后停止。\r\n\r\n程序的页面可能在之后重新载入；请确认候选当前没有重要任务。","执行保守整理",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            StopEffectObservation("开始保守整理，观察提前结束");BeginCleanupLog("保守计划整理");busy=true;batchCancellation=new CancellationTokenSource();UpdateButtons();int skipped=0;lastAction=DateTime.UtcNow;
            try {
                var memory=MemorySnapshot.Read();string blocked=SafePolicy.BlockReason(memory);if(blocked!=null){Log("执行前停止："+blocked);return;}
                foreach(var c in await RecheckSelection(entries,extra)) {
                    batchCancellation.Token.ThrowIfCancellationRequested();memory=MemorySnapshot.Read();string stop=SafePolicy.StopReason(memory);if(stop!=null){Log(stop);break;}
                    string eligibility=SafePolicy.CandidateReason(null,c.Path,c.WorkingSet,c.Creation,preferences.Allowed);if(eligibility!=null){Log(c.Name+"：跳过，"+eligibility);continue;}
                    string message=await Task.Run(()=>Native.Trim(c.Pid,c.Creation,extra,batchCancellation.Token,c.Path));Log(c.Name+" / "+message);MarkCleanupStage(0,message.StartsWith("跳过")?StageState.Skipped:StageState.Completed,message);
                    if(message.StartsWith("跳过"))skipped++;else skipped=0;
                    if(skipped>=3){Log("连续三个目标处于保护或活动状态，结束本批整理。");break;}
                    await Task.Delay(800,batchCancellation.Token);RefreshStats();
                }
            }catch(OperationCanceledException){Log("已停止后续整理。已完成的操作不回滚。");}catch(Exception e){Log("出现异常，已停止本批整理："+e.Message);}
            finally {RefreshStats();FinishCleanupLog();busy=false;lastAction=DateTime.UtcNow;batchCancellation.Dispose();batchCancellation=null;InvalidatePlan();UpdateButtons();}
        }
        void BuildAdvanced(TabPage page) {
            page.AutoScroll=true;
            var layout=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Padding=new Padding(12)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,150));page.Controls.Add(layout);
            var note=new Label {Text="系统缓存由所有应用共享。操作需要管理员权限，可能造成磁盘读写或短暂卡顿。",AutoSize=true,Dock=DockStyle.Fill,Padding=new Padding(0,0,0,10)};layout.Controls.Add(note,0,0);layout.SetColumnSpan(note,2);
            unlock.Text="解锁本次高级操作（逐项确认）";unlock.AutoSize=true;unlock.Margin=new Padding(0,5,0,12);unlock.CheckedChanged+=delegate {UpdateButtons();};layout.Controls.Add(unlock,0,1);layout.SetColumnSpan(unlock,2);
            for(int i=0;i<names.Length;i++) {
                int op=i;var text=new Label {Text=names[i]+"\r\n"+explanations[i],AutoSize=true,Dock=DockStyle.Fill,Padding=new Padding(0,9,10,12),MinimumSize=new Size(400,68)};
                layout.Controls.Add(text,0,i+2);
                var b=Button("执行",async delegate {await Advanced(op);});b.Tag="advanced";layout.Controls.Add(b,1,i+2);actionButtons.Add(b);
            }
            volumes.DropDownStyle=ComboBoxStyle.DropDownList;volumes.Width=115;
            foreach(var drive in DriveInfo.GetDrives()) {try {if(drive.DriveType==DriveType.Fixed && drive.IsReady)volumes.Items.Add(drive.Name);}catch(IOException){} }
            if(volumes.Items.Count>0)volumes.SelectedIndex=0;
            var volumeRow=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true};volumeRow.Controls.Add(new Label {Text="文件缓存写回磁盘",AutoSize=true,Padding=new Padding(0,6,0,0)});volumeRow.Controls.Add(volumes);layout.Controls.Add(volumeRow,0,9);layout.SetColumnSpan(volumeRow,2);UpdateButtons();
        }
        void UpdateButtons() {
            bool ordinaryLocked=busy||TestWindowOpen;
#if EXTREME_PREVIEW
            ordinaryLocked|=ExtremeWindowOpen||ExtremeRiskPending;
#endif
            foreach(var b in actionButtons){bool windowAllowed=true;
#if EXTREME_PREVIEW
                windowAllowed=(!ExtremeWindowOpen||b.FindForm()==extremeWindow||b==extremeLaunch)&&!ExtremeRiskPending;
#endif
                windowAllowed&=!TestWindowOpen||b.FindForm()==testWindow||b==testLaunch;
                b.Enabled=windowAllowed&&!busy&&((string)b.Tag!="advanced"||(unlock.Checked&&Native.Admin))&&((string)b.Tag!="admin"||!Native.Admin)&&((string)b.Tag!="plan"||preparedPlan.Count>0);
            }
            unlock.Enabled=protection.Enabled=volumes.Enabled=allowedPrograms.Enabled=!ordinaryLocked;
            if(cancelBatch!=null)cancelBatch.Enabled=busy&&batchCancellation!=null&&!batchCancellation.IsCancellationRequested;UpdateSmartButtons();UpdateSimpleButtons();UpdateTestButtons();
#if EXTREME_PREVIEW
            UpdateExtremeButtons();
#endif
        }
        void Log(string text) {journal.AppendText(DateTime.Now.ToString("HH:mm:ss")+"  "+text+Environment.NewLine);}
        internal void RefreshStats() {
            try {
                var m=new Native.MemoryStatus {Length=(uint)Marshal.SizeOf(typeof(Native.MemoryStatus))};Native.Check(Native.GlobalMemoryStatusEx(ref m));
                physicalGauge.SetValues(m.Total-m.Available,m.Total,"已用 "+Native.Format(m.Total-m.Available)+" / "+Native.Format(m.Total),"可用 "+Native.Format(m.Available));RefreshExtraStats();
                IntPtr buffer=Marshal.AllocHGlobal(22*IntPtr.Size);
                try {int n;int status=Native.NtQuerySystemInformation(80,buffer,22*IntPtr.Size,out n);
                    if(status>=0) {
                        ulong standby=0;for(int i=5;i<13;i++)standby+=(ulong)Marshal.ReadIntPtr(buffer,i*IntPtr.Size).ToInt64();
                        ulong modified=(ulong)Marshal.ReadIntPtr(buffer,2*IntPtr.Size).ToInt64();
                        health.Text="待机 "+Native.Format(standby*(ulong)Environment.SystemPageSize)+"    ·    已修改 "+Native.Format(modified*(ulong)Environment.SystemPageSize);
                    } else health.Text="系统未提供待机与已修改页面统计";
                } finally {Marshal.FreeHGlobal(buffer);}
            }catch(Exception e) {latestUiSnapshot=null;physicalGauge.Unavailable("无法读取物理内存");virtualGauge.Unavailable("无法读取提交状态");cacheGauge.Unavailable("无法读取缓存状态");health.Text="读取状态失败："+e.Message;}
        }
        async Task RefreshProcesses() {
            if(busy)return;InvalidatePlan();busy=true;UpdateButtons();string extra=protection.Text;
            try {
                var list=await Task.Run(()=>ReadProtectedProcesses(extra));
                processes.BeginUpdate();try {processes.Items.Clear();foreach(var c in list.OrderByDescending(x=>x.WorkingSet)) {
                    var item=new ListViewItem(new[]{c.Name,c.Pid.ToString(),Native.Format((ulong)Math.Max(0,c.WorkingSet)),c.Reason==null?"可手动选择 · 执行前再次检查":("已保护 · "+c.Reason)}) {Tag=c};
                    if(c.Reason!=null)item.ForeColor=Color.Gray;processes.Items.Add(item);
                }}finally {processes.EndUpdate();}
                Log("已刷新 "+list.Count+" 个进程；未执行整理。");
            } catch(Exception e) {processes.Items.Clear();processes.Items.Add("读取进程失败："+e.Message);Log("读取进程失败："+e.Message);}finally {busy=false;UpdateButtons();}
        }
        static List<Candidate> ReadProcesses(string extra) {
            var list=new List<Candidate>();
            foreach(var process in Process.GetProcesses()) using(process) {
                try {
                    var c=new Candidate {Pid=process.Id,Name=process.ProcessName,WorkingSet=process.WorkingSet64};
                    IntPtr h=Native.OpenProcess(0x1000,false,c.Pid);
                    if(h==IntPtr.Zero)c.Reason="无法读取，按保护处理";
                    else {try {c.Reason=Native.Validate(h,c.Pid,0,extra,out c.Creation);c.Path=Native.ImagePath(h);c.WorkingSet=(long)Native.ReadProcessMemory(h).WorkingSet.ToUInt64();}finally {Native.CloseHandle(h);}}
                    list.Add(c);
                }catch(InvalidOperationException){}catch(Win32Exception){}
            }
            return list;
        }
        bool Cooldown() {
            if(CleanupReady(lastAction,DateTime.UtcNow))return true;
            MessageBox.Show(this,CleanupIntervalNotice,"稍候再试");return false;
        }
        async Task TrimSelected() {
            if(busy || !Cooldown())return;
            var selected=processes.CheckedItems.Cast<ListViewItem>().Select(x=>(Candidate)x.Tag).ToArray();
            if(selected.Length==0) {MessageBox.Show(this,"请先勾选需要整理的后台进程。");return;}
            if(selected.Length>10){MessageBox.Show(this,"每批最多整理 10 个目标，请减少勾选数量。");return;}
            if(MessageBox.Show(this,"将整理以下进程的工作集：\r\n"+string.Join("\r\n",selected.Select(x=>x.Name+" ("+x.Pid+")"))+"\r\n\r\n程序会继续运行，重新访问页面可能变慢。请确认它们当前没有重要任务。","确认工作集整理",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            StopEffectObservation("开始其他工作集整理，观察提前结束");BeginCleanupLog("选中工作集整理");busy=true;batchCancellation=new CancellationTokenSource();UpdateButtons();string extra=protection.Text;lastAction=DateTime.UtcNow;
            try {foreach(var c in await RecheckSelection(selected,extra)) {batchCancellation.Token.ThrowIfCancellationRequested();string message=await Task.Run(()=>Native.Trim(c.Pid,c.Creation,extra,batchCancellation.Token,c.Path));Log(c.Name+" / "+message);MarkCleanupStage(0,message.StartsWith("跳过")?StageState.Skipped:StageState.Completed,message);}}
            catch(OperationCanceledException){Log("已停止后续工作集整理。");}catch(Exception e){Log("异常，本批已停止："+e.Message);}
            finally {RefreshStats();FinishCleanupLog();busy=false;lastAction=DateTime.UtcNow;batchCancellation.Dispose();batchCancellation=null;UpdateButtons();}
            await RefreshProcesses();
        }
        async Task Advanced(int op) {
            if(busy || !unlock.Checked || !Native.Admin || !Cooldown())return;
            string volume=volumes.SelectedItem as string;
            if(op==4 && volume==null) {MessageBox.Show(this,"没有可用的本地固定磁盘。");return;}
            if(MessageBox.Show(this,names[op]+(op==4?"（"+volume+"）":"")+"\r\n\r\n"+explanations[op]+"\r\n\r\n这是系统级操作，应用保护名单不适用。是否执行一次？","确认系统操作",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            StopEffectObservation("开始单项缓存操作，观察提前结束");BeginCleanupLog("高级缓存 · "+names[op]);busy=true;UpdateButtons();lastAction=DateTime.UtcNow;
            var before=new Native.MemoryStatus {Length=(uint)Marshal.SizeOf(typeof(Native.MemoryStatus))};bool haveBefore=Native.GlobalMemoryStatusEx(ref before);
            Log("开始："+names[op]+(op==4?" / "+volume:""));
            try {string result=await Task.Run(()=>Native.ExecuteAdvanced(op,volume,true));Log(result);MarkCleanupStage(op+1,StageState.Completed,result);
                var after=new Native.MemoryStatus {Length=(uint)Marshal.SizeOf(typeof(Native.MemoryStatus))};
                if(haveBefore && Native.GlobalMemoryStatusEx(ref after)) {long delta=(long)after.Available-(long)before.Available;Log("期间系统可用内存变化："+(delta>=0?"+":"-")+Native.Format((ulong)Math.Abs(delta))+"（包含其他程序活动，不代表本操作净释放量）。");}
            }catch(Exception e) {Log("未完成："+e.Message);MessageBox.Show(this,e.Message,"请求未完成",MessageBoxButtons.OK,MessageBoxIcon.Information);}
            finally {RefreshStats();FinishCleanupLog();busy=false;lastAction=DateTime.UtcNow;unlock.Checked=false;UpdateButtons();}
        }
        internal void RenderPreview(string path, int tab) {
            timer.Stop();Opacity=0;ShowInTaskbar=false;CreateControl();RefreshStats();Show();Application.DoEvents();
            foreach(var c in ReadProcesses("").OrderByDescending(x=>x.WorkingSet)) {
                var item=new ListViewItem(new[]{c.Name,c.Pid.ToString(),Native.Format((ulong)Math.Max(0,c.WorkingSet)),c.Reason==null?"可手动选择 · 执行前再次检查":("已保护 · "+c.Reason)}) {Tag=c};
                if(c.Reason!=null)item.ForeColor=Color.Gray;processes.Items.Add(item);
            }
            if(tab==0){NavigateWorkspace(1);optionsTabs.SelectedIndex=0;}else if(tab==1){NavigateWorkspace(1);optionsTabs.SelectedIndex=1;}else if(tab==3){NavigateWorkspace(2);protectionTabs.SelectedIndex=0;}else if(tab==4){NavigateWorkspace(2);protectionTabs.SelectedIndex=1;}else if(tab==5)NavigateWorkspace(4);else NavigateWorkspace(0);Application.DoEvents();
            using(var bitmap=new Bitmap(Width,Height)) {DrawToBitmap(bitmap,new Rectangle(0,0,Width,Height));bitmap.Save(path);}
            Hide();
        }
    }
    internal static class Installation {
        internal static string InstalledPath {
            get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"MemoryCare",Path.GetFileName(Application.ExecutablePath));}
        }
        static bool Trusted(SecurityIdentifier sid) {
            return sid.IsWellKnown(WellKnownSidType.LocalSystemSid)||
                sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)||
                sid.Value=="S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"; // TrustedInstaller
        }
        static void CheckAccess(string path,bool directory) {
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new UnauthorizedAccessException("管理员入口不支持重定向的安装路径。");
            var sections=AccessControlSections.Access|AccessControlSections.Owner;
            FileSystemSecurity acl=directory?
                (FileSystemSecurity)Directory.GetAccessControl(path,sections):File.GetAccessControl(path,sections);
            var sd=new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(),0);
            if(sd.Owner==null||!Trusted(sd.Owner)||sd.DiscretionaryAcl==null)
                throw new UnauthorizedAccessException("程序所有者或权限不受信任。");
            const int writes=(int)(FileSystemRights.Write|FileSystemRights.Delete|FileSystemRights.DeleteSubdirectoriesAndFiles|
                FileSystemRights.ChangePermissions|FileSystemRights.TakeOwnership)|0x50000000; // generic write or full control
            foreach(GenericAce item in sd.DiscretionaryAcl) {
                if((item.AceFlags&AceFlags.InheritOnly)!=0)continue;
                var ace=item as CommonAce;
                if(ace==null||ace.IsCallback||(ace.AceQualifier==AceQualifier.AccessAllowed&&
                    !Trusted(ace.SecurityIdentifier)&&(ace.AccessMask&writes)!=0))
                    throw new UnauthorizedAccessException("安装目录或程序允许非管理员修改，已禁止提权。");
            }
        }
        internal static void RequireProtected(string path) {
            if(!string.Equals(Path.GetFullPath(path),InstalledPath,StringComparison.OrdinalIgnoreCase)||!File.Exists(path))
                throw new UnauthorizedAccessException("请先使用 MemoryCare 安装包安装到 Program Files，再使用管理员功能。普通权限下仍可整理工作集。");
            string directory=Path.GetDirectoryName(path);
            CheckAccess(Path.GetDirectoryName(directory),true);
            CheckAccess(directory,true);
            CheckAccess(path,false);
            foreach(var file in Directory.EnumerateFiles(directory)) {
                if(file.EndsWith(".config",StringComparison.OrdinalIgnoreCase)||file.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))
                    CheckAccess(file,false);
            }
        }
    }
    internal static class Program {
        [STAThread] static int Main(string[] args) {
#if !EXTREME_VM_TEST
            if(Native.Admin) {
                try {Installation.RequireProtected(Application.ExecutablePath);}
                catch(Exception error){MessageBox.Show(error.Message,"MemoryCare · 管理员启动受限");return 1;}
            }
#else
            if(!Extreme.ExtremeVmGate.Allowed())return 1;
#endif
            if(args.Length>0 && args[0]=="--fixture")return Fixture();
            if(args.Length>0 && args[0]=="--self-test")return SelfTest(args.Length>1?args[1]:null);
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using(var tracking=new Native.ForegroundTracker()) {
#if EXTREME_PREVIEW
                if(args.Length==2&&args[0]=="--preview-extreme"){bool rendered=false;using(var form=new MainForm(true)){form.Shown+=async delegate {try{rendered=await form.RenderExtremePreview(args[1]);}finally{form.Close();}};Application.Run(form);}return rendered?0:2;}
                if(args.Length==2&&args[0]=="--preview-picker"){using(var form=new MainForm(true))form.RenderPickerPreview(args[1]);return 0;}
#endif
                if(args.Length==2 && (args[0]=="--preview-home" || args[0]=="--preview" || args[0]=="--preview-settings" || args[0]=="--preview-advanced" || args[0]=="--preview-working" || args[0]=="--preview-allow")) {using(var form=new MainForm(true))form.RenderPreview(args[1],args[0]=="--preview-home"?-1:args[0]=="--preview"?0:args[0]=="--preview-settings"?1:args[0]=="--preview-working"?3:args[0]=="--preview-allow"?4:5);return 0;}
                if(args.Length==2 && args[0]=="--wait-for-exit") {int previous;if(int.TryParse(args[1],out previous))try {using(var old=Process.GetProcessById(previous))if(!old.WaitForExit(10000))return 2;}catch(ArgumentException){}}
                string sid;using(var identity=WindowsIdentity.GetCurrent())sid=identity.User.Value;
                bool created;using(var instance=new Mutex(true,"Local\\MemoryCare-"+sid,out created)) {
                    if(!created){MessageBox.Show("内存清理已经打开，请使用已有窗口。","MemoryCare");return 0;}
                    try {
#if !EXTREME_VM_TEST
                        try {Directory.CreateDirectory(MainForm.UserSettingsDirectory);}
                        catch(Exception error){MessageBox.Show("无法打开个人设置目录。"+error.Message,"MemoryCare");return 1;}
#endif
                        Application.Run(new MainForm());
                    }finally {instance.ReleaseMutex();}
                }
            }
            return 0;
        }
        static int SelfTest(string path) {
            var report=new StringBuilder();int failed=0;
            Action<string,bool> check=(name,ok)=>{report.AppendLine((ok?"PASS ":"FAIL ")+name);if(!ok)failed++;};
            check("x64 native ABI",IntPtr.Size==8 && Marshal.SizeOf(typeof(Native.Combine))==24 && Marshal.SizeOf(typeof(Native.Privileges))==16);
            var status=new Native.MemoryStatus {Length=(uint)Marshal.SizeOf(typeof(Native.MemoryStatus))};
            check("physical memory query",Native.GlobalMemoryStatusEx(ref status) && status.Total>0 && status.Available<=status.Total);
            check("protected process names",Native.BlockedName("svchost","") && Native.BlockedName("MYAPP","myapp.exe;editor") && !Native.BlockedName("unknown-demo",""));
            IntPtr h=Native.OpenProcess(0x1000,false,Native.OwnPid);
            try {long creation;check("production code refuses to trim itself",h!=IntPtr.Zero && Native.Validate(h,Native.OwnPid,0,"",out creation)!=null);}finally {if(h!=IntPtr.Zero)Native.CloseHandle(h);}
            try {Native.ExecuteAdvanced(0,null,false);check("locked advanced request rejected",false);}catch(InvalidOperationException) {check("locked advanced request rejected",true);}
            if(!Native.Admin) {try {Native.ExecuteAdvanced(0,null,true);check("non-admin advanced request rejected",false);}catch(InvalidOperationException) {check("non-admin advanced request rejected",true);}}
            // The ONLY mutation in tests: trim this dedicated test process, never an existing user process.
            byte[] memory=new byte[32*1024*1024];for(int i=0;i<memory.Length;i+=4096)memory[i]=(byte)((i/4096)%251+1);
            var pin=GCHandle.Alloc(memory,GCHandleType.Pinned);
            try {check("working set API on dedicated test process",Native.EmptyWorkingSet(Process.GetCurrentProcess().Handle));bool intact=true;for(int i=0;i<memory.Length;i+=4096)if(memory[i]!=(byte)((i/4096)%251+1))intact=false;check("test data preserved and process remains alive",intact);}
            finally {pin.Free();GC.KeepAlive(memory);}
            try {
                var start=new ProcessStartInfo(Application.ExecutablePath,"--fixture") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
                using(var child=Process.Start(start)) {
                    try {
                        var ready=child.StandardOutput.ReadLineAsync();
                        if(!ready.Wait(10000) || ready.Result!="READY")throw new InvalidOperationException("test fixture did not start");
                        IntPtr target=Native.OpenProcess(0x1000,false,child.Id);long creation=0;
                        if(target==IntPtr.Zero)throw new InvalidOperationException("test fixture handle unavailable");
                        try {
                            string reason=Native.Validate(target,child.Id,0,"",out creation);
                            check("dedicated same-user fixture passes production eligibility",reason==null);
                            long ignored;
                            check("PID reuse is refused",Native.Validate(target,child.Id,creation+1,"",out ignored)=="进程已退出，编号被重新使用");
                            check("custom protection is enforced",Native.Validate(target,child.Id,creation,"MemoryCare.exe",out ignored)=="保护名单中的程序");
                        } finally {Native.CloseHandle(target);}
                        string result=Native.Trim(child.Id,creation,"");
                        check("production trim succeeds on idle dedicated fixture",result.Contains("请求已完成"));
                        child.StandardInput.WriteLine("VERIFY");child.StandardInput.Flush();
                        var verified=child.StandardOutput.ReadLineAsync();
                        check("child memory survives production trim",verified.Wait(10000) && verified.Result=="INTACT");
                    } finally {child.StandardInput.Close();child.WaitForExit(20000);}
                }
            }catch(Exception e) {check("production fixture integration: "+e.Message,false);}
            report.AppendLine("System-wide cache operations were NOT executed during tests.");
            if(path!=null)File.WriteAllText(path,report.ToString(),Encoding.UTF8);
            return failed==0?0:1;
        }
        static int Fixture() {
            byte[] data=new byte[32*1024*1024];for(int i=0;i<data.Length;i++)data[i]=(byte)(i%251);
            var pin=GCHandle.Alloc(data,GCHandleType.Pinned);
            try {
                using(var writer=new StreamWriter(Console.OpenStandardOutput()) {AutoFlush=true}) using(var reader=new StreamReader(Console.OpenStandardInput())) {
                    writer.WriteLine("READY");var signal=reader.ReadLineAsync();if(!signal.Wait(15000))return 2;
                    bool intact=true;for(int i=0;i<data.Length;i++)if(data[i]!=(byte)(i%251)){intact=false;break;}
                    writer.WriteLine(intact?"INTACT":"CORRUPT");return intact?0:1;
                }
            }finally {pin.Free();GC.KeepAlive(data);}
        }
    }
}
