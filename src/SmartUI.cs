using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using MemoryCare.Extreme;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MemoryCare {
    internal sealed partial class MainForm {
        readonly ListView smartStages=new ListView();
        readonly ProgressBar smartProgress=new ProgressBar();
        readonly Label smartSummary=new Label(),autoStatus=new Label();
        readonly CheckBox autoEnabled=new CheckBox(),autoGlobals=new CheckBox(),autoPressureOnly=new CheckBox(),autoNotify=new CheckBox(),smartAllowOnly=new CheckBox(),fullStandby=new CheckBox();
        readonly ComboBox autoMode=new ComboBox(),autoThreshold=new ComboBox(),autoMinutes=new ComboBox(),autoSustain=new ComboBox(),autoCooldown=new ComboBox(),smartVolume=new ComboBox();
        readonly SmartSchedule schedule=new SmartSchedule();
        TableLayoutPanel autoPanel;
        readonly Label autoSaveStatus=new Label();
        Button smartStart,smartStop,autoPause;
        ToolStripMenuItem trayPause,trayResume,trayState;
        NotifyIcon tray;
        bool autoEvaluating,automaticRunning;
        string lastAutoReason="";

        void BuildSmart(TabPage page) {
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=1,RowCount=5};page.Controls.Add(layout);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,8));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,55));
            autoStatus.Dock=DockStyle.Fill;autoStatus.Text="自动清理已关闭";layout.Controls.Add(autoStatus,0,0);
            var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill};
            smartStart=Button("立即清理",async delegate {await RunSmart(false);});StylePrimary(smartStart);buttons.Controls.Add(smartStart);actionButtons.Add(smartStart);
            smartStop=Button("停止后续清理",delegate {if(batchCancellation!=null)batchCancellation.Cancel();});smartStop.Enabled=false;buttons.Controls.Add(smartStop);
            autoPause=Button("暂停自动清理 30 分钟",delegate {if(schedule.IsPaused(DateTime.UtcNow))ResumeAutomation();else PauseAutomation(30);});buttons.Controls.Add(autoPause);
            layout.Controls.Add(buttons,0,1);
            smartProgress.Dock=DockStyle.Fill;layout.Controls.Add(smartProgress,0,2);
            smartStages.View=View.Details;smartStages.Dock=DockStyle.Fill;smartStages.FullRowSelect=true;smartStages.CheckBoxes=true;
            smartStages.Columns.Add("清理项目",205);smartStages.Columns.Add("状态",85);smartStages.Columns.Add("结果与说明",650);
            string[] scope={"当前用户的闲置进程，服从程序保护","将已修改页面写回磁盘","按设置回收待机页","写回选定磁盘的文件缓存","协调注册表缓存，保留键值","合并内容相同的物理页"};
            for(int i=0;i<scope.Length;i++)smartStages.Items.Add(new ListViewItem(new[]{SmartCoordinator.Names[i],"待执行",scope[i]}) {Checked=true});
            smartStages.ItemCheck+=delegate(object sender,ItemCheckEventArgs e){if(busy)e.NewValue=e.CurrentValue;};layout.Controls.Add(smartStages,0,3);
            smartSummary.Dock=DockStyle.Fill;smartSummary.Text="系统项目需要管理员权限，会影响所有应用的缓存。";smartSummary.Padding=new Padding(0,10,0,0);smartSummary.ForeColor=Color.FromArgb(51,91,117);layout.Controls.Add(smartSummary,0,4);
        }
        void BuildAutomatic(TabPage page) {
            var scroll=new Panel {Dock=DockStyle.Fill,AutoScroll=true};page.Controls.Add(scroll);
            autoPanel=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(14),ColumnCount=2};autoPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,180));autoPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));scroll.Controls.Add(autoPanel);
            int row=0;
            Action<string,Control> add=(title,control)=>{var label=new Label {Text=title,AutoSize=true,Padding=new Padding(0,10,0,0)};control.Margin=new Padding(4,6,4,6);autoPanel.Controls.Add(label,0,row);autoPanel.Controls.Add(control,1,row++);};
            Action<CheckBox,string> addCheck=(control,title)=>{control.Text=title;control.AutoSize=true;control.Margin=new Padding(3,8,3,6);autoPanel.Controls.Add(control,0,row++);autoPanel.SetColumnSpan(control,2);};
            addCheck(autoEnabled,"启用自动清理");
            autoMode.DropDownStyle=ComboBoxStyle.DropDownList;autoMode.Items.AddRange(new object[]{"按时间间隔","按内存占用阈值","定时或阈值，任一满足"});autoMode.Width=260;autoMode.MinimumSize=new Size(260,0);add("触发方式",autoMode);
            autoThreshold.DropDownStyle=ComboBoxStyle.DropDownList;foreach(int n in new[]{30,40,50,60,70,75,80,85,90,95,100})autoThreshold.Items.Add(n);autoThreshold.Width=120;autoThreshold.MinimumSize=new Size(120,0);add("物理内存阈值（%）",autoThreshold);
            autoMinutes.DropDownStyle=ComboBoxStyle.DropDownList;foreach(int n in new[]{1,3,5,10,15,20,30,60})autoMinutes.Items.Add(n);autoMinutes.Width=120;autoMinutes.MinimumSize=new Size(120,0);add("时间间隔（分钟）",autoMinutes);
            autoSustain.DropDownStyle=ComboBoxStyle.DropDownList;foreach(int n in new[]{0,15,30,60,120})autoSustain.Items.Add(n);autoSustain.Width=120;autoSustain.MinimumSize=new Size(120,0);add("阈值持续时间（秒）",autoSustain);
            autoCooldown.DropDownStyle=ComboBoxStyle.DropDownList;foreach(int n in new[]{1,3,5,10,15,30})autoCooldown.Items.Add(n);autoCooldown.Width=120;autoCooldown.MinimumSize=new Size(120,0);add("自动清理冷却（分钟）",autoCooldown);
            addCheck(autoPressureOnly,"仅在达到阈值时清理");
            addCheck(autoGlobals,"允许整理全系统共享缓存");
            addCheck(autoNotify,"完成后显示桌面通知");
            addCheck(smartAllowOnly,"仅整理允许名单中的程序");
            addCheck(fullStandby,"回收全部优先级（默认仅优先级 0）");
            smartVolume.DropDownStyle=ComboBoxStyle.DropDownList;smartVolume.Width=120;
            foreach(var d in DriveInfo.GetDrives())try {if(d.DriveType==DriveType.Fixed && d.IsReady)smartVolume.Items.Add(d.Name);}catch(IOException){}
            smartVolume.Items.Add("全部本地固定磁盘");smartVolume.Width=240;smartVolume.MinimumSize=new Size(240,0);
            add("修改文件缓存的磁盘",smartVolume);
            var description=new Label {Text="键鼠空闲 1 分钟后检查，遇到全屏或高 CPU 时顺延。\r\n阈值回落 5 个百分点后可再次触发，同一进程至少间隔 5 分钟。",AutoSize=true,Padding=new Padding(0,10,0,8)};autoPanel.Controls.Add(description,0,row);autoPanel.SetColumnSpan(description,2);row++;
            var actions=new TableLayoutPanel {Dock=DockStyle.Bottom,Height=54,ColumnCount=2,Padding=new Padding(14,6,14,6)};
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            autoSaveStatus.Dock=DockStyle.Fill;autoSaveStatus.TextAlign=ContentAlignment.MiddleLeft;autoSaveStatus.ForeColor=WorkspaceColors.Muted;actions.Controls.Add(autoSaveStatus,0,0);
            var save=Button("保存清理设置",delegate {SaveSmartSettings();});StylePrimary(save);save.Anchor=AnchorStyles.Right;actions.Controls.Add(save,1,0);actionButtons.Add(save);page.Controls.Add(actions);
        }
        void LoadSmartControls() {
            autoEnabled.Checked=preferences.AutoEnabled;autoGlobals.Checked=preferences.AutoGlobals;autoPressureOnly.Checked=preferences.AutoPressureOnly;autoNotify.Checked=preferences.Notify;smartAllowOnly.Checked=preferences.SmartAllowList;fullStandby.Checked=preferences.FullStandby;
            autoMode.SelectedIndex=preferences.AutoMode;autoThreshold.SelectedItem=preferences.AutoThreshold;autoMinutes.SelectedItem=preferences.AutoMinutes;
            autoSustain.SelectedItem=preferences.AutoSustainSeconds;autoCooldown.SelectedItem=preferences.AutoCooldownMinutes;
            if(preferences.FlushVolume=="ALL_FIXED")smartVolume.SelectedItem="全部本地固定磁盘";else if(smartVolume.Items.Contains(preferences.FlushVolume))smartVolume.SelectedItem=preferences.FlushVolume;else if(smartVolume.Items.Count>0)smartVolume.SelectedIndex=0;
            for(int i=0;i<6;i++)smartStages.Items[i].Checked=preferences.Stages[i];schedule.Reset(DateTime.UtcNow,preferences.AutoMinutes);RefreshAutomationStatus();
        }
        bool[] SelectedStages() {return smartStages.Items.Cast<ListViewItem>().Select(x=>x.Checked).ToArray();}
        void SaveSmartSettings() {
            if(busy)return;
            if(autoEnabled.Checked && !SelectedStages().Any(x=>x)){MessageBox.Show(this,"请先在手动项目中至少勾选一个项目。");return;}
            if(Native.Admin && autoGlobals.Checked && !automaticSystemConsent && MessageBox.Show(this,"系统缓存由所有应用共享，程序白名单仅保护进程工作集。自动整理这些缓存可能引发磁盘读写或短暂卡顿。\r\n\r\n是否授权本次管理员会话自动执行勾选的系统项目？重新打开后需再次保存确认。","自动清理范围",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK){autoGlobals.Checked=false;return;}
            var candidate=preferences.Copy();candidate.Protected=protection.Text;
            candidate.AutoEnabled=autoEnabled.Checked;candidate.AutoGlobals=autoGlobals.Checked;candidate.AutoPressureOnly=autoPressureOnly.Checked;candidate.Notify=autoNotify.Checked;candidate.SmartAllowList=smartAllowOnly.Checked;candidate.FullStandby=fullStandby.Checked;
            candidate.AutoMode=autoMode.SelectedIndex;candidate.AutoThreshold=(int)autoThreshold.SelectedItem;candidate.AutoMinutes=(int)autoMinutes.SelectedItem;
            candidate.AutoSustainSeconds=(int)autoSustain.SelectedItem;candidate.AutoCooldownMinutes=(int)autoCooldown.SelectedItem;
            if(smartVolume.SelectedItem!=null)candidate.FlushVolume=(string)smartVolume.SelectedItem=="全部本地固定磁盘"?"ALL_FIXED":(string)smartVolume.SelectedItem;candidate.Stages=SelectedStages();
            try {candidate.Save(preferencesPath);automaticSystemConsent=autoGlobals.Checked&&Native.Admin;preferences=candidate;preferencesReadError=null;schedule.Reset(DateTime.UtcNow,preferences.AutoMinutes);lastAutoReason="";autoSaveStatus.ForeColor=Color.FromArgb(24,115,68);autoSaveStatus.Text="已保存并应用。";Log(autoSaveStatus.Text);}
            catch(Exception error){autoSaveStatus.ForeColor=Color.Firebrick;autoSaveStatus.Text="保存失败，本次设置未应用："+error.Message;Log(autoSaveStatus.Text);}
            RefreshAutomationStatus();
        }
        void RefreshAutomationStatus() {
            try {
            bool paused=schedule.IsPaused(DateTime.UtcNow);
            if(autoPause!=null){autoPause.Enabled=preferences.AutoEnabled;autoPause.Text=paused?"恢复自动清理":"暂停自动清理 30 分钟";}
            if(trayPause!=null)trayPause.Enabled=preferences.AutoEnabled;
            if(trayResume!=null)trayResume.Enabled=preferences.AutoEnabled&&paused;
#if EXTREME_PREVIEW
            if(ExtremeWindowOpen){autoStatus.Text="极限模式已打开，自动清理暂缓。";return;}
#endif
            if(!preferences.AutoEnabled){autoStatus.Text="自动清理已关闭";return;}
            if(paused){autoStatus.Text="自动清理已暂停至 "+schedule.PausedUntil.ToLocalTime().ToString("HH:mm:ss")+"，手动清理可用。";return;}
            string interval="每 "+Math.Max(preferences.AutoMinutes,preferences.AutoCooldownMinutes)+" 分钟，下一计划 "+schedule.NextDue.ToLocalTime().ToString("HH:mm:ss");
            string threshold="内存 ≥ "+preferences.AutoThreshold+"%，持续 "+preferences.AutoSustainSeconds+" 秒";
            autoStatus.Text="自动清理已开启 · "+(preferences.AutoMode==0?interval:preferences.AutoMode==1?threshold:interval+" 或 "+threshold)+" · "+(preferences.AutoGlobals?(automaticSystemConsent?"含本次授权系统项目":"仅应用工作集，系统项目需管理员重新确认"):"仅应用工作集")+"\r\n"+(string.IsNullOrEmpty(lastAutoReason)?"等待空闲，冷却 "+preferences.AutoCooldownMinutes+" 分钟。":lastAutoReason);
            }finally{string first=autoStatus.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??"内存清理";homeAutoState.Text=preferences.AutoEnabled?first:"自动清理 · 已关闭";if(trayState!=null){trayState.Text=first.Length>90?first.Substring(0,90)+"…":first;trayState.ToolTipText=autoStatus.Text;}if(tray!=null){string tip=ProductNameText+" · "+first;tray.Text=tip.Length>63?tip.Substring(0,63):tip;}}
        }
        void PauseAutomation(int minutes) {schedule.Pause(DateTime.UtcNow,minutes);if(automaticRunning&&batchCancellation!=null)batchCancellation.Cancel();lastAutoReason="";Log("自动清理暂停 "+minutes+" 分钟。");RefreshAutomationStatus();}
        void ResumeAutomation() {schedule.Resume(DateTime.UtcNow,preferences.AutoMinutes);lastAutoReason="";Log("自动清理已恢复，重新等待触发与空闲条件。");RefreshAutomationStatus();}
        void InitializeTray() {
            tray=new NotifyIcon {Icon=this.Icon,Text=ProductNameText,Visible=false};var menu=new ContextMenuStrip();
            trayState=new ToolStripMenuItem {Enabled=false};menu.Items.Add(trayState);menu.Items.Add(new ToolStripSeparator());
            trayPause=new ToolStripMenuItem("暂停自动清理");trayPause.DropDownItems.Add("30 分钟",null,delegate {PauseAutomation(30);});trayPause.DropDownItems.Add("60 分钟",null,delegate {PauseAutomation(60);});menu.Items.Add(trayPause);
            trayResume=new ToolStripMenuItem("恢复自动清理",null,delegate {ResumeAutomation();});menu.Items.Add(trayResume);menu.Opening+=delegate {RefreshAutomationStatus();};
            menu.Items.Add("打开窗口",null,delegate {RestoreWindow();});menu.Items.Add("立即清理",null,async delegate {RestoreWindow();await RunSmart(false);});menu.Items.Add("退出",null,delegate {Close();});tray.ContextMenuStrip=menu;tray.DoubleClick+=delegate {RestoreWindow();};
            Resize+=delegate {if(WindowState==FormWindowState.Minimized){
#if EXTREME_PREVIEW
                if(ExtremeWindowOpen||ExtremeRiskPending){WindowState=FormWindowState.Normal;Show();Activate();Log("极限模式期间保留退出窗口，避免资源管理器关闭后无法访问托盘。");return;}
#endif
                tray.Visible=true;Hide();
            }};FormClosed+=delegate {tray.Dispose();};RefreshAutomationStatus();
        }
        void RestoreWindow() {Show();WindowState=FormWindowState.Normal;Activate();if(tray!=null)tray.Visible=false;}
        void UpdateSmartButtons() {bool locked=busy||TestWindowOpen;
#if EXTREME_PREVIEW
            locked|=ExtremeWindowOpen||ExtremeRiskPending;
#endif
            if(smartStop!=null){smartStop.Enabled=busy&&batchCancellation!=null&&!batchCancellation.IsCancellationRequested;smartStop.Visible=busy&&batchCancellation!=null;}smartProgress.Visible=busy&&batchCancellation!=null;if(autoPanel!=null)autoPanel.Enabled=!locked;}
        async Task PollAutomation() {
            if(TestWindowOpen)return;
#if EXTREME_PREVIEW
            if(extremeCloseRequested||ExtremeWindowOpen||ExtremeRiskPending)return;
#endif
            if(busy || autoEvaluating || !preferences.AutoEnabled)return;
            autoEvaluating=true;
            try {
                var memory=MemorySnapshot.Read();RefreshAutomationStatus();if(!schedule.IsDue(preferences,memory.Load,DateTime.UtcNow))return;
                string guard=SmartSchedule.GuardReason(preferences,memory,Native.UserIdle(),Native.FullscreenOrUnknown(),Native.ForegroundTrackingActive&&!Native.ForegroundIdentityUncertain);
                if(guard==null && await Task.Run(()=>Native.SystemBusy(CancellationToken.None)))guard="系统 CPU 忙碌，稍后重试";
                if(guard!=null){lastAutoReason=guard;schedule.Defer(DateTime.UtcNow);RefreshAutomationStatus();return;}
#if EXTREME_PREVIEW
                if(ExtremeWindowOpen||ExtremeRiskPending)return;
#endif
                if(busy || !schedule.IsDue(preferences,MemorySnapshot.Read().Load,DateTime.UtcNow))return;await RunSmart(true);
            }catch(Exception e){lastAutoReason="状态检查失败，已延后："+e.Message;schedule.Defer(DateTime.UtcNow);RefreshAutomationStatus();}
            finally {autoEvaluating=false;}
        }
        void UpdateStage(StageResult result) {
            var item=smartStages.Items[result.Index];string[] labels={"待执行","处理中","已完成","已跳过","失败","已停止"};item.SubItems[1].Text=labels[(int)result.State];item.SubItems[2].Text=result.Message+(result.ElapsedMs>0?"（"+result.ElapsedMs+" ms）":"");
            item.ForeColor=result.State==StageState.Failed?Color.Firebrick:result.State==StageState.Completed?Color.FromArgb(24,115,68):result.State==StageState.Skipped?Color.DimGray:Color.Black;
            if(result.State!=StageState.Running && result.State!=StageState.Cancelled)smartProgress.Value=Math.Min(100,(result.Index+1)*100/6);
            if(result.State!=StageState.Running)Log(SmartCoordinator.Names[result.Index]+"："+item.SubItems[1].Text+" / "+result.Message);
        }
        async Task RunSmart(bool automatic) {
#if EXTREME_PREVIEW
            if(ExtremeWindowOpen||ExtremeRiskPending)return;
#endif
            if(busy||TestWindowOpen)return;if(!CleanupReady(lastAction,DateTime.UtcNow)){if(!automatic)MessageBox.Show(this,CleanupIntervalNotice);return;}
            bool[] selected=automatic?(bool[])preferences.Stages.Clone():SelectedStages();if(!selected.Any(x=>x)){if(!automatic)MessageBox.Show(this,"请至少勾选一个项目。");return;}
            if(!automatic && selected.Skip(1).Any(x=>x) && Native.Admin && MessageBox.Show(this,"将依次请求勾选的系统缓存操作。它们影响全局，应用保护名单不适用，可能出现短暂卡顿。\r\n\r\n执行选中的系统项目？","清理六项",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            bool onlyAllowed=preferences.SmartAllowList,full=preferences.FullStandby,globals=preferences.AutoGlobals&&automaticSystemConsent;
            string extra=protection.Text,volume=preferences.FlushVolume;string[] allowed=preferences.Allowed.ToArray();
            StopEffectObservation("开始新的清理，上一轮观察提前结束");BeginCleanupLog(automatic?"自动清理":"手动项目清理");busy=true;automaticRunning=automatic;batchCancellation=new CancellationTokenSource();UpdateButtons();smartProgress.Value=0;lastAction=DateTime.UtcNow;InvalidatePlan();
            if(automatic)schedule.Started(preferences,DateTime.UtcNow);
            foreach(ListViewItem item in smartStages.Items){item.SubItems[1].Text="待执行";item.SubItems[2].Text="等待此阶段";item.ForeColor=Color.Black;}
            MemorySnapshot before=null;var watch=Stopwatch.StartNew();smartSummary.Text="正在清理，请等待各阶段返回结果。";
            try {
                before=MemorySnapshot.Read();
                var results=await SmartCoordinator.Run(selected,automatic,globals,Native.Admin,(i,token)=>RunSmartStage(i,automatic,onlyAllowed,full,volume,extra,allowed,token),UpdateStage,batchCancellation.Token);
                var after=MemorySnapshot.Read();long delta=(long)after.Available-(long)before.Available;

                smartSummary.Text="完成 "+results.Count(x=>x.State==StageState.Completed)+" 项，跳过 "+results.Count(x=>x.State==StageState.Skipped)+" 项，失败 "+results.Count(x=>x.State==StageState.Failed)+" 项，停止 "+results.Count(x=>x.State==StageState.Cancelled)+" 项 · "+watch.Elapsed.TotalSeconds.ToString("0.0")+" 秒\r\n期间可用物理内存变化 "+(delta>=0?"+":"-")+Native.Format((ulong)Math.Abs(delta))+"（含其他应用活动，不是本工具净释放量）。";Log(smartSummary.Text);StartEffectObservation(before,after,results,automatic);
                if(automatic && preferences.Notify && tray!=null && results.Any(x=>x.State==StageState.Completed||x.State==StageState.Failed)){tray.Visible=true;tray.ShowBalloonTip(5000,"内存清理",smartSummary.Text,ToolTipIcon.Info);}
            }catch(Exception e){smartSummary.Text="本批已停止："+e.Message;Log(smartSummary.Text);}
            finally {FinishCleanupLog();busy=false;automaticRunning=false;lastAction=DateTime.UtcNow;batchCancellation.Dispose();batchCancellation=null;UpdateButtons();RefreshStats();RefreshAutomationStatus();}
        }
        async Task<StageResult> RunSmartStage(int index,bool automatic,bool onlyAllowed,bool full,string volume,string extra,string[] allowed,CancellationToken token) {
            if(index==0)return await RunWorkingSets(automatic,onlyAllowed,extra,allowed,LoadWorkingSetWhitelist(),false,token);
            int operation=index==1?0:index==2?(full?2:1):index==3?4:index==4?5:6;
            return await RunSystemStage(index,operation,automatic,volume,token);
        }
        ExtremePreferences LoadWorkingSetWhitelist() {
            if(preferencesReadError!=null)throw new InvalidOperationException("程序保护设置读取失败。"+preferencesReadError);
            var config=ExtremePreferences.Load(extremePreferencesPath);
#if EXTREME_PREVIEW
            if(extremeReadError!=null)throw new InvalidOperationException(extremeReadError);
            if(savedExtremePreferences!=null&&!config.SameSettings(savedExtremePreferences))
                throw new InvalidOperationException("白名单已变化，请先在极限模式中重新加载。");
#endif
            var resolved=config.ResolvedImages();
            config.WhiteImages.Clear();config.WhiteImages.UnionWith(resolved);
            return config;
        }
        async Task<StageResult> RunWorkingSets(bool automatic,bool onlyAllowed,string extra,string[] allowed,ExtremePreferences whitelist,bool ordinary,CancellationToken token) {
            var targets=await Task.Run(()=>{
                token.ThrowIfCancellationRequested();
                var tree=WorkingSetTargets.ReadTree();
                var entries=ReadProcesses(extra);
                return WorkingSetTargets.Select(entries,tree,whitelist,extra,onlyAllowed,allowed,ordinary);
            },token);
            if(targets.Length==0)return StageResult.Make(0,StageState.Skipped,"没有通过名单、身份、前台、启动时间与工作集检查的后台程序");
            int done=0,skipped=0,failed=0;
            string stopReason=null;
            foreach(var target in targets) {
                token.ThrowIfCancellationRequested();
                if(ordinary||automatic) {
                    var memory=MemorySnapshot.Read();
                    stopReason=automatic?SmartSchedule.GuardReason(preferences,memory,Native.UserIdle(),Native.FullscreenOrUnknown(),Native.ForegroundTrackingActive&&!Native.ForegroundIdentityUncertain):SimpleCleaner.BlockReason(memory);
                    if(stopReason!=null)break;
                }
                try {
                    string message=await Task.Run(()=>Native.Trim(target.Pid,target.Creation,extra,token,target.Path));
                    Log(target.Name+" / "+message);
                    if(message.StartsWith("跳过"))skipped++;else done++;
                }catch(OperationCanceledException){throw;}
                catch(Exception error){failed++;Log(target.Name+"："+error.Message);}
            }
            string summary="整理 "+done+" 个，跳过 "+skipped+" 个，失败 "+failed+" 个";
            if(stopReason!=null)summary+="，其余 "+(targets.Length-done-skipped-failed)+" 个未处理："+stopReason;
            return StageResult.Make(0,failed>0?StageState.Failed:done>0?StageState.Completed:StageState.Skipped,summary);
        }
        string SystemStageGuard(bool automatic) {
            var memory=MemorySnapshot.Read();
            string reason=SimpleCleaner.BlockReason(memory);
            if(reason!=null)return reason;
            if(automatic)return SmartSchedule.GuardReason(preferences,memory,Native.UserIdle(),Native.FullscreenOrUnknown(),Native.ForegroundTrackingActive&&!Native.ForegroundIdentityUncertain);
            int pid;Native.GetWindowThreadProcessId(Native.GetForegroundWindow(),out pid);
            return pid==Native.OwnPid?null:"已切换到其他窗口，避免打扰当前应用";
        }
        async Task<StageResult> RunSystemStage(int index,int op,bool automatic,string volume,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            string reason=SystemStageGuard(automatic);
            if(reason!=null)return StageResult.Make(index,StageState.Skipped,reason);
            if(await Task.Run(()=>Native.SystemBusy(token)))return StageResult.Make(index,StageState.Skipped,"系统 CPU 负载较高，暂不执行系统级整理");
            reason=SystemStageGuard(automatic);
            if(reason!=null)return StageResult.Make(index,StageState.Skipped,reason);
            if(op==4 && volume=="ALL_FIXED") {
                int done=0,failed=0;
                foreach(var drive in DriveInfo.GetDrives()) {
                    token.ThrowIfCancellationRequested();
                    if(drive.DriveType!=DriveType.Fixed || !drive.IsReady)continue;
                    string guard=SystemStageGuard(automatic);
                    if(guard!=null)return StageResult.Make(index,failed>0?StageState.Failed:done>0?StageState.Completed:StageState.Skipped,"已写回 "+done+" 个固定磁盘，失败 "+failed+" 个；其余跳过："+guard);
                    try {Log(await Task.Run(()=>{token.ThrowIfCancellationRequested();return Native.ExecuteAdvanced(4,drive.Name,true);}));done++;}catch(OperationCanceledException){throw;}catch(Exception e){failed++;Log(drive.Name+"：写回失败，"+e.Message);}
                }
                return StageResult.Make(index,failed>0?StageState.Failed:done>0?StageState.Completed:StageState.Skipped,"请求写回 "+done+" 个固定磁盘，失败 "+failed+" 个；不保证释放等量内存");
            }
            string result=await Task.Run(()=>{token.ThrowIfCancellationRequested();return Native.ExecuteAdvanced(op,volume,true);});
            if(op==1||op==2)result=(op==2?"全部优先级。":"仅优先级 0。")+result;
            return StageResult.Make(index,StageState.Completed,result);
        }
        void RefreshExtraStats() {
            try {var m=MemorySnapshot.Read();latestUiSnapshot=m;latestUiSnapshotUtc=DateTime.UtcNow;virtualGauge.SetValues(m.Commit,m.CommitLimit,"已提交 "+Native.Format(m.Commit),"提交上限 "+Native.Format(m.CommitLimit));ulong current,peak;bool readable=Native.ReadSystemCache(out current,out peak);if(readable)cacheGauge.SetValues(current,m.Total,"当前 "+Native.Format(current),"峰值 "+Native.Format(peak));else cacheGauge.Unavailable("系统未开放统计");}catch(Exception e){virtualGauge.Unavailable(e.Message);cacheGauge.Unavailable("无法读取缓存状态");}
        }
    }
}
