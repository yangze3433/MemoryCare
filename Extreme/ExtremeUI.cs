using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using MemoryCare.Extreme;

namespace MemoryCare {
    internal sealed partial class MainForm {
        readonly ListView extremeProcesses=new ListView(),extremeServices=new ListView();
        readonly ListView extremeWhiteList=new ListView();
        readonly ApplicationIcons extremeIcons=new ApplicationIcons();
        readonly Label extremeWhiteSummary=new Label();
        sealed class WhiteEntry {internal string Kind,Value;}
        readonly Label extremeStatus=new Label();
        readonly CheckBox extremeCloseExplorer=new CheckBox(),extremeForce=new CheckBox(),extremeStopServices=new CheckBox();
        string extremeReadError;
        Button reloadWhitelist;
        ExtremePreferences extremePreferences=new ExtremePreferences();
        ExtremePreferences savedExtremePreferences;
        ExtremePlan extremePlan;
        ExtremeRuntime extremeRuntime;
        Button extremeEnter,extremeExit,extremeLaunch;
        Form extremeWindow;
        ExtremeRiskDialog extremeRiskDialog;
        bool ExtremeRiskPending {get{return extremeRiskDialog!=null&&!extremeRiskDialog.IsDisposed;}}
        bool extremeWindowCloseRequested,extremeWindowDisposing;
        bool ExtremeWindowOpen {get {return extremeWindow!=null&&extremeWindow.Visible;}}
        readonly System.Collections.Generic.List<Control> extremeEditors=new System.Collections.Generic.List<Control>();
        bool ExtremeLocked {get {return extremeTransition||extremeRuntime!=null;}}
        bool extremeTransition,extremeCloseRequested,extremeClosePolling;
        static readonly bool ExtremeExecutionEnabled=
#if EXTREME_EXECUTION
            true;
#else
            false;
#endif
        static bool ExecutionEnvironmentAllowed {
            get {
#if EXTREME_RELEASE
                return true;
#else
                return ExtremeVmGate.Allowed();
#endif
            }
        }
        static string ExtremeConfirmationTitle {
            get {
#if EXTREME_RELEASE
                return "进入极限模式";
#else
                return "极限模式测试";
#endif
            }
        }
        void InitializeExtremeEntry(FlowLayoutPanel header) {
            extremeLaunch=Button("极限模式",async delegate {await OpenExtremeWindow();});header.Controls.Add(extremeLaunch);actionButtons.Add(extremeLaunch);
            extremeWindow=new WorkspaceWindow {Text=ExtremeTitle,Size=new Size(1100,760),MinimumSize=new Size(1000,660),Font=Font,BackColor=BackColor,StartPosition=FormStartPosition.CenterParent};
            var content=new Panel {Dock=DockStyle.Fill,Padding=new Padding(10)};extremeWindow.Controls.Add(content);BuildExtreme(content);
            extremeWindow.FormClosing+=async delegate(object sender,FormClosingEventArgs e){
                if(extremeWindowDisposing||e.CloseReason==CloseReason.FormOwnerClosing||e.CloseReason==CloseReason.WindowsShutDown)return;
                e.Cancel=true;
                if(extremeRuntime==null&&!extremeTransition){HideExtremeWindow();return;}
                extremeWindowCloseRequested=true;
                if(extremeTransition||busy){if(extremeRuntime!=null)extremeRuntime.RequestStop();if(batchCancellation!=null)batchCancellation.Cancel();extremeStatus.Text="已收到关闭请求，恢复系统后返回常态模式。";return;}
                await ExitExtreme(false);
            };
            extremeWindow.Resize+=delegate {if(extremeWindow.WindowState==FormWindowState.Minimized&&ExtremeLocked){extremeWindow.WindowState=FormWindowState.Normal;extremeWindow.Show();extremeWindow.Activate();}};
        }
        async Task<bool> OpenExtremeWindow() {
            if(extremeWindow==null||extremeWindow.IsDisposed||busy||extremeTransition)return false;
            if(ExtremeRiskPending){extremeRiskDialog.Activate();return false;}
            var prompt=new ExtremeRiskDialog(extremeRuntime==null?(Func<Task>)null:async delegate {await ExitExtreme(false);});extremeRiskDialog=prompt;var completion=new TaskCompletionSource<bool>();prompt.FormClosed+=delegate {completion.TrySetResult(prompt.Approved);};UpdateButtons();prompt.Show(this);
            try {
                bool approved=await completion.Task;
                if(!approved||IsDisposed||Disposing||extremeWindow.IsDisposed||busy||extremeTransition)return false;
                if(TestWindowOpen)testWindow.Hide();
                if(!extremeWindow.Visible)extremeWindow.Show(this);
                if(extremeWindow.WindowState==FormWindowState.Minimized)extremeWindow.WindowState=FormWindowState.Normal;
                extremeWindow.Activate();return true;
            }finally{if(extremeRiskDialog==prompt)extremeRiskDialog=null;if(!prompt.IsDisposed)prompt.Dispose();if(!IsDisposed&&!Disposing){UpdateButtons();RefreshAutomationStatus();}}
        }
        void HideExtremeWindow() {extremeForce.Checked=false;InvalidateExtremePlan();extremeWindowCloseRequested=false;extremeWindow.Hide();UpdateButtons();RefreshAutomationStatus();RestoreWindow();}
        void DisposeExtremeWindow() {extremeWindowDisposing=true;if(extremeRiskDialog!=null)extremeRiskDialog.Close();if(extremeWindow!=null)extremeWindow.Dispose();extremeIcons.Dispose();}
        internal async Task<bool> RenderExtremePreview(string path) {
            if(!await OpenExtremeWindow())return false;extremeWindow.PerformLayout();Application.DoEvents();
            using(var bitmap=new Bitmap(extremeWindow.Width,extremeWindow.Height)){extremeWindow.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));bitmap.Save(path);}
            HideExtremeWindow();return true;
        }
        internal void RenderPickerPreview(string path) {
            var choices=ApplicationChoice.FromProcesses(ExtremeWindows.Processes(ExtremeWindows.Services()),Process.GetCurrentProcess().SessionId,ExtremeWindows.CurrentSid);
            using(var picker=new ApplicationPicker(choices,extremePreferences.WhiteImages))picker.RenderPreview(path);
        }
        void BuildExtreme(Control page) {
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(12,6,12,12),ColumnCount=1,RowCount=5};page.Controls.Add(layout);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,52));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,38));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.Controls.Add(new Label {Text="极限模式",Font=new Font(Font.FontFamily,19,FontStyle.Bold),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=WorkspaceColors.Ink},0,0);
            var statusScroll=new Panel {Dock=DockStyle.Top,AutoScroll=true,Margin=new Padding(0,0,0,6),BackColor=Color.FromArgb(253,245,228)};
            extremeStatus.AutoSize=true;extremeStatus.Location=new Point(12,6);extremeStatus.ForeColor=Color.FromArgb(115,75,32);
            statusScroll.Controls.Add(extremeStatus);layout.Controls.Add(statusScroll,0,1);
            EventHandler fitStatus=delegate {
                int width=Math.Max(180,statusScroll.ClientSize.Width-26-SystemInformation.VerticalScrollBarWidth);
                extremeStatus.MaximumSize=new Size(width,0);
                statusScroll.Height=Math.Min(118,Math.Max(38,extremeStatus.GetPreferredSize(new Size(width,0)).Height+14));
            };
            statusScroll.ClientSizeChanged+=fitStatus;extremeStatus.TextChanged+=fitStatus;
            extremeStatus.Text=ExtremeExecutionEnabled?"虚拟机测试版。进入前请保存工作并核对计划。":"预览版可扫描计划、编辑白名单。";
#if EXTREME_RELEASE
            extremeStatus.Text=Native.Admin?"先扫描计划，确认要关闭的应用和要暂停的服务。":"可编辑白名单。启用极限模式需在主窗口提升权限。";
#endif
            var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill};
            var scan=Button("扫描并生成只读计划",async delegate {await ScanExtreme();});buttons.Controls.Add(scan);actionButtons.Add(scan);
            extremeEnter=Button("进入极限模式",async delegate {await EnterExtreme();});extremeEnter.Tag="extreme-enter";buttons.Controls.Add(extremeEnter);actionButtons.Add(extremeEnter);
            extremeExit=Button("退出 / 重试恢复",async delegate {await ExitExtreme(false);});extremeExit.Tag="extreme-exit";buttons.Controls.Add(extremeExit);actionButtons.Add(extremeExit);
            var save=Button("保存极限模式白名单",delegate {SaveExtremePreferences();});buttons.Controls.Add(save);actionButtons.Add(save);layout.Controls.Add(buttons,0,2);
            reloadWhitelist=Button("重新加载",delegate {ReloadWhitelist();});buttons.Controls.Add(reloadWhitelist);
            StylePrimary(extremeEnter);
            var options=new FlowLayoutPanel {Dock=DockStyle.Fill};extremeCloseExplorer.Text="空闲时关闭资源管理器";extremeCloseExplorer.AutoSize=true;extremeForce.Text="本次允许强制结束拒绝退出的应用";extremeForce.AutoSize=true;extremeForce.ForeColor=Color.FromArgb(150,50,35);extremeStopServices.Text="临时停止已确认的可选服务";extremeStopServices.AutoSize=true;options.Controls.AddRange(new Control[]{extremeCloseExplorer,extremeForce,extremeStopServices});layout.Controls.Add(options,0,3);
            var tabs=new TabControl {Dock=DockStyle.Fill,Padding=new Point(16,8)};layout.Controls.Add(tabs,0,4);var processesTab=new TabPage("应用计划");var servicesTab=new TabPage("服务计划");var whiteTab=new TabPage("自选白名单");var defaultTab=new TabPage("默认白名单");tabs.TabPages.AddRange(new[]{defaultTab,whiteTab,processesTab,servicesTab});BuildDefaultWhitelist(defaultTab);
            extremeProcesses.Dock=DockStyle.Fill;extremeProcesses.View=View.Details;extremeProcesses.FullRowSelect=true;extremeProcesses.MultiSelect=true;extremeProcesses.Columns.Add("程序",180);extremeProcesses.Columns.Add("PID",65);extremeProcesses.Columns.Add("判定",280);extremeProcesses.Columns.Add("完整路径",470);processesTab.Controls.Add(extremeProcesses);
            var protect=Button("把选中应用加入白名单",delegate {if(ExtremeLocked)return;foreach(ListViewItem item in extremeProcesses.SelectedItems){var p=item.Tag as ProcessRecord;if(p!=null&&p.Verified&&!string.IsNullOrEmpty(p.Image))extremePreferences.WhiteImages.Add(p.Image);}SaveExtremePreferences();});protect.Dock=DockStyle.Bottom;processesTab.Controls.Add(protect);actionButtons.Add(protect);
            extremeServices.Dock=DockStyle.Fill;extremeServices.View=View.Details;extremeServices.FullRowSelect=true;extremeServices.MultiSelect=true;extremeServices.Columns.Add("服务名",215);extremeServices.Columns.Add("名称",280);extremeServices.Columns.Add("判定",420);servicesTab.Controls.Add(extremeServices);
            var protectService=Button("把选中服务加入白名单",delegate {if(ExtremeLocked)return;foreach(ListViewItem item in extremeServices.SelectedItems){var service=item.Tag as ServiceRecord;if(service!=null)extremePreferences.WhiteServices.Add(service.Name);}SaveExtremePreferences();});protectService.Dock=DockStyle.Bottom;servicesTab.Controls.Add(protectService);actionButtons.Add(protectService);
            var approveService=Button("允许临时停止选中服务",delegate {
                if(ExtremeLocked)return;
                var selected=extremeServices.SelectedItems.Cast<ListViewItem>().Select(item=>item.Tag as ServiceRecord).Where(s=>s!=null).ToArray();
                if(selected.Length==0)return;
                if(selected.Any(s=>s.PerUser||s.SystemManaged||ExtremePolicy.IsCoreService(s.Name)||ExtremePolicy.HasProtectedRole(s.Name,s.Image))){MessageBox.Show(this,"选中项包含系统或受保护组件，保持运行。请只选择用途已经确认的第三方服务。");return;}
                if(MessageBox.Show(this,"这些服务可能被其他应用使用，即使没有声明依赖。请先确认无需它们提供的功能：\r\n\r\n"+string.Join("\r\n",selected.Select(s=>s.Name+" — "+s.DisplayName))+"\r\n\r\n允许在极限模式中临时停止？白名单和安全保护仍优先。","服务停止范围",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
                foreach(var service in selected)extremePreferences.ApprovedServices.Add(service.Name);SaveExtremePreferences();
            });approveService.Dock=DockStyle.Bottom;servicesTab.Controls.Add(approveService);actionButtons.Add(approveService);
            var whiteLayout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=3};whiteLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,38));whiteLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));whiteLayout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));whiteTab.Controls.Add(whiteLayout);
            extremeWhiteSummary.Dock=DockStyle.Fill;extremeWhiteSummary.ForeColor=Color.FromArgb(65,78,94);whiteLayout.Controls.Add(extremeWhiteSummary,0,0);
            extremeWhiteList.Dock=DockStyle.Fill;extremeWhiteList.View=View.LargeIcon;extremeWhiteList.LargeImageList=extremeIcons.Images;extremeWhiteList.MultiSelect=true;extremeWhiteList.HideSelection=false;extremeWhiteList.ShowItemToolTips=true;extremeWhiteList.BackColor=Color.White;extremeWhiteList.AccessibleName="自选白名单中等图标";whiteLayout.Controls.Add(extremeWhiteList,0,1);
            var whiteButtons=new FlowLayoutPanel {Dock=DockStyle.Fill};var choose=Button("批量选择运行应用",async delegate {await SelectExtremeApplications();});whiteButtons.Controls.Add(choose);actionButtons.Add(choose);
            var browse=Button("浏览程序（多选）",delegate {if(ExtremeLocked)return;using(var dialog=new OpenFileDialog {Title="批量选择要保留的程序",Filter="Windows 程序|*.exe",CheckFileExists=true,Multiselect=true})if(dialog.ShowDialog(extremeWindow)==DialogResult.OK)try{AddExtremeApplications(dialog.FileNames);}catch(Exception error){MessageBox.Show(extremeWindow,error.Message,"未添加应用");}});whiteButtons.Controls.Add(browse);actionButtons.Add(browse);
            var remove=Button("移除选中的任务",delegate {if(ExtremeLocked)return;foreach(ListViewItem item in extremeWhiteList.SelectedItems){var entry=(WhiteEntry)item.Tag;if(entry.Kind=="Application")extremePreferences.WhiteImages.Remove(entry.Value);else if(entry.Kind=="Service")extremePreferences.WhiteServices.Remove(entry.Value);else extremePreferences.ApprovedServices.Remove(entry.Value);}SaveExtremePreferences();});whiteButtons.Controls.Add(remove);actionButtons.Add(remove);whiteLayout.Controls.Add(whiteButtons,0,2);
            extremeEditors.AddRange(new Control[]{scan,save,protect,protectService,approveService,choose,browse,remove});
            ReloadWhitelist();
            extremeCloseExplorer.CheckedChanged+=delegate {InvalidateExtremePlan();};extremeForce.CheckedChanged+=delegate {InvalidateExtremePlan();};extremeStopServices.CheckedChanged+=delegate {InvalidateExtremePlan();};UpdateExtremeButtons();
        }
        void BlockWhitelist(Exception error) {
            extremePlan=null;extremeProcesses.Items.Clear();extremeServices.Items.Clear();
            extremeForce.Checked=false;
            extremeReadError="白名单读取失败，已禁止进入和保存。修复后请重新加载。"+error.Message;
            extremeStatus.Text=extremeReadError;Log(extremeReadError);UpdateExtremeButtons();
        }
        void ReloadWhitelist() {
            if(busy||ExtremeLocked)return;
            try {
                var config=ExtremePreferences.Load(extremePreferencesPath);
                if(!config.SavedFilePresent&&(extremeReadError!=null||(savedExtremePreferences!=null&&savedExtremePreferences.SavedFilePresent)))
                    throw new InvalidDataException("已保存的白名单文件丢失。");
                extremePreferences=config;savedExtremePreferences=config.Copy();
                extremeReadError=null;extremePlan=null;
                extremeCloseExplorer.Checked=config.CloseExplorer;extremeForce.Checked=false;
                extremeStopServices.Checked=config.StopOptionalServices;
                extremeProcesses.Items.Clear();extremeServices.Items.Clear();
                RefreshExtremeWhiteList();InvalidatePlan();UpdateExtremeButtons();
            } catch(Exception error){BlockWhitelist(error);}
        }
        bool VerifyWhitelist() {
            if(extremeReadError!=null)return false;
            try {
                if(!ExtremePreferences.Load(extremePreferencesPath).SameSettings(savedExtremePreferences))
                    throw new InvalidDataException("文件已发生变化。");
                return true;
            } catch(Exception error){BlockWhitelist(error);return false;}
        }
        void BuildDefaultWhitelist(TabPage page) {
            var panel=new Panel {Dock=DockStyle.Fill,Padding=new Padding(12)};page.Controls.Add(panel);
            var note=new Label {Text="这些组件始终受保护。",Dock=DockStyle.Top,Height=38,TextAlign=ContentAlignment.MiddleLeft,ForeColor=WorkspaceColors.Muted};
            var list=new ListView {Dock=DockStyle.Fill,View=View.Tile,TileSize=new Size(425,76),LargeImageList=extremeIcons.Images,MultiSelect=false,ShowItemToolTips=true,BackColor=Color.White,AccessibleName="基础功能默认白名单"};list.Columns.Add("基础功能");list.Columns.Add("保护范围");
            foreach(var group in ExtremePolicy.DefaultWhitelist()){var item=new ListViewItem(new[]{group.Title,group.Description},"protected");item.ToolTipText="进程："+string.Join("、",group.Processes)+"\r\n服务："+string.Join("、",group.Services);list.Items.Add(item);}panel.Controls.Add(list);panel.Controls.Add(note);
        }
        void RefreshExtremeWhiteList(){
            int missing=0;
            extremeWhiteList.BeginUpdate();try{extremeWhiteList.Items.Clear();extremeWhiteList.Groups.Clear();var apps=new ListViewGroup("保留的应用");var services=new ListViewGroup("保留的服务");var approved=new ListViewGroup("允许临时停止的服务");extremeWhiteList.Groups.AddRange(new[]{apps,services,approved});
                foreach(string path in extremePreferences.WhiteImages.OrderBy(x=>x)){
                    var current=PackageImages.Resolve(path).ToArray();
                    bool invalid=current.Length==0;
                    if(invalid)missing++;
                    string display=invalid?path:current[0];
                    string label=invalid?"[失效] "+Path.GetFileName(path):ApplicationChoice.FromPath(display).Name;
                    var entry=new ListViewItem(label,invalid?"application":extremeIcons.Key(display)){
                        Tag=new WhiteEntry {Kind="Application",Value=path},ToolTipText=invalid?path:string.Join("\r\n",current),Group=apps};
                    if(invalid)entry.ForeColor=Color.Firebrick;
                    extremeWhiteList.Items.Add(entry);
                }
                foreach(string name in extremePreferences.WhiteServices.OrderBy(x=>x))extremeWhiteList.Items.Add(new ListViewItem(name,"service"){Tag=new WhiteEntry {Kind="Service",Value=name},ToolTipText="保留服务："+name,Group=services});
                foreach(string name in extremePreferences.ApprovedServices.OrderBy(x=>x))extremeWhiteList.Items.Add(new ListViewItem(name,"service"){Tag=new WhiteEntry {Kind="ApprovedService",Value=name},ToolTipText="允许停止；默认保护与白名单仍优先："+name,Group=approved});
            }finally{extremeWhiteList.EndUpdate();}
            extremeWhiteSummary.Text="有效应用 "+(extremePreferences.WhiteImages.Count-missing)+" 个，服务 "+extremePreferences.WhiteServices.Count+" 个。"+
                (missing==0?"添加和移除自动保存。":"有 "+missing+" 条失效路径，请重新选择并移除旧项。");
            extremeStatus.Text=missing==0?(Native.Admin?"请先扫描并核对关闭计划。":"可编辑白名单和查看计划，执行需要管理员权限。"):"白名单路径失效，暂不能执行。请检查自选白名单。";
        }
        void AddExtremeApplications(string[] paths) {
            if(ExtremeLocked)return;if(paths.Any(path=>!ApplicationChoice.LocalExecutable(path)))throw new InvalidDataException("请选择本地 EXE 程序；不支持网络路径。");
            var full=paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();foreach(var path in full)extremePreferences.WhiteImages.Add(path);SaveExtremePreferences();
        }
        async Task SelectExtremeApplications() {
            if(busy||ExtremeLocked)return;busy=true;UpdateButtons();ApplicationChoice[] choices=null;
            try {int session=Process.GetCurrentProcess().SessionId;string sid=ExtremeWindows.CurrentSid;choices=await Task.Run(()=>ApplicationChoice.FromProcesses(ExtremeWindows.Processes(ExtremeWindows.Services()),session,sid));}
            catch(Exception error){MessageBox.Show(extremeWindow,"读取运行应用失败，可使用“浏览程序”批量选择本地 EXE。\r\n"+error.Message,"应用选择");}
            finally {busy=false;UpdateButtons();}
            if(choices==null||!ExtremeWindowOpen)return;using(var picker=new ApplicationPicker(choices,extremePreferences.WhiteImages))if(picker.ShowDialog(extremeWindow)==DialogResult.OK)AddExtremeApplications(picker.SelectedPaths);
        }
        void InvalidateExtremePlan(){extremePlan=null;UpdateExtremeButtons();}
        void SaveExtremePreferences() {
            if(ExtremeLocked){MessageBox.Show(this,"请先退出极限模式再修改白名单，避免执行中的计划和名单不一致。");return;}
            if(!VerifyWhitelist()){
                if(savedExtremePreferences!=null)extremePreferences=savedExtremePreferences.Copy();
                extremeStatus.Text="保存失败。"+extremeReadError;return;
            }
            extremePreferences.CloseExplorer=extremeCloseExplorer.Checked;extremePreferences.StopOptionalServices=extremeStopServices.Checked;
            string failure=null;
            try {
                extremePreferences.Save(extremePreferencesPath);savedExtremePreferences=extremePreferences.Copy();
                Log("极限模式白名单已保存。应用子进程和服务依赖一并保留。");
            } catch(Exception error) {
                extremePreferences=savedExtremePreferences.Copy();
                extremeCloseExplorer.Checked=extremePreferences.CloseExplorer;extremeForce.Checked=false;
                extremeStopServices.Checked=extremePreferences.StopOptionalServices;
                failure="保存失败，继续使用上次保存的白名单。"+error.Message;Log(failure);
            }
            try {RefreshExtremeWhiteList();if(failure!=null)extremeStatus.Text=failure;}catch(Exception error){BlockWhitelist(error);}
            InvalidateExtremePlan();InvalidatePlan();
        }
        async Task ScanExtreme() {
            if(busy||ExtremeLocked||!VerifyWhitelist())return;busy=true;UpdateButtons();extremePlan=null;extremeProcesses.Items.Clear();extremeServices.Items.Clear();extremeStatus.Text="正在扫描应用和服务…";
            try {
                extremePreferences.CloseExplorer=extremeCloseExplorer.Checked;extremePreferences.ForceApplications=extremeForce.Checked;extremePreferences.StopOptionalServices=extremeStopServices.Checked;
                var options=extremePreferences.Options();var plan=await Task.Run(()=>new ExtremePlan(options));extremePlan=plan;
                extremeProcesses.BeginUpdate();extremeServices.BeginUpdate();try {
                    extremeProcesses.Items.Clear();foreach(var p in plan.Processes.OrderBy(p=>plan.KeepProcesses[p.Pid]!=null).ThenBy(p=>p.Name)){string reason=plan.KeepProcesses[p.Pid];var item=new ListViewItem(new[]{p.Name,p.Pid.ToString(),reason??(p.Name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)?"仅空闲时关闭桌面；退出时恢复":"拟关闭；退出后保持关闭"),p.Image}) {Tag=p};if(reason!=null)item.ForeColor=Color.Gray;extremeProcesses.Items.Add(item);}
                    extremeServices.Items.Clear();foreach(var s in plan.Services.Where(s=>s.Running).OrderBy(s=>plan.KeepServices.ContainsKey(s.Name)).ThenBy(s=>s.Name)){string reason;bool kept=plan.KeepServices.TryGetValue(s.Name,out reason);var item=new ListViewItem(new[]{s.Name,s.DisplayName,kept?reason:extremeStopServices.Checked?"拟临时停止；退出时恢复运行":"不停止服务"}) {Tag=s};if(kept)item.ForeColor=Color.Gray;extremeServices.Items.Add(item);}
                }finally {extremeProcesses.EndUpdate();extremeServices.EndUpdate();}
                string summary="只读计划：候选应用 "+plan.Session.Changes.Count(c=>c.Kind==ChangeKind.CloseApplication)+" 个、候选服务 "+plan.ServicesToStop.Count+" 个；没有执行关闭或系统变更。";extremeStatus.Text=summary+"\r\n"+(plan.BlockingReason??(ExtremeExecutionEnabled?"执行前会要求确认丢失未保存内容的风险。":"当前构建仅预览；退出、崩溃和重启恢复已通过隔离虚拟机测试。"));Log(summary);
            }catch(Exception error){extremePlan=null;extremeStatus.Text="扫描失败："+error.Message;Log(extremeStatus.Text);}
            finally {busy=false;UpdateButtons();UpdateExtremeButtons();}
        }
        void UpdateExtremeButtons() {
            if(extremeEnter==null)return;bool active=extremeRuntime!=null;
            extremeEnter.Enabled=extremeReadError==null&&ExtremeExecutionEnabled&&!ExtremeRiskPending&&!busy&&!extremeTransition&&!active&&extremePlan!=null&&extremePlan.BlockingReason==null&&Native.Admin;
            extremeEnter.BackColor=extremeEnter.Enabled?Color.FromArgb(0,103,192):Color.FromArgb(225,230,236);extremeEnter.ForeColor=extremeEnter.Enabled?Color.White:Color.DimGray;
            bool editable=!active&&!busy&&!extremeTransition&&!ExtremeRiskPending;
            reloadWhitelist.Enabled=editable;
            foreach(var editor in extremeEditors)editor.Enabled=editable&&extremeReadError==null;
            extremeExit.Enabled=!busy&&!extremeTransition&&(active||(ExtremeExecutionEnabled&&Native.Admin));extremeCloseExplorer.Enabled=extremeForce.Enabled=extremeStopServices.Enabled=extremeWhiteList.Enabled=editable&&extremeReadError==null;
        }
        async Task EnterExtreme() {
            if(!ExtremeExecutionEnabled||busy||ExtremeLocked||extremePlan==null||extremePlan.BlockingReason!=null||!Native.Admin||!VerifyWhitelist())return;
            if(!ExecutionEnvironmentAllowed){MessageBox.Show(this,"此执行构建只允许在已明确标记的隔离 Windows 虚拟机中测试，宿主机禁止启用。");return;}
            var plan=extremePlan;
            if(MessageBox.Show(this,"将关闭计划中的非白名单应用，并临时停止非核心服务。"+(plan.Options.ForceApplications?"已开启强制结束：未保存内容可能丢失，不能恢复。":"没有授权强制结束，拒绝退出的应用会保留。")+"\r\n\r\n退出后只恢复系统、服务和桌面，不重新打开普通应用。请确认已检查计划和白名单，保存当前工作。是否进入？",ExtremeConfirmationTitle,MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            if(!VerifyWhitelist())return;
            try {
                if(!plan.Options.WhiteImages.SetEquals(extremePreferences.ResolvedImages()))throw new InvalidDataException("应用版本已变化，请重新扫描。");
            } catch(Exception error){InvalidateExtremePlan();extremeStatus.Text=error.Message;Log(error.Message);return;}
            extremeForce.Checked=false;InvalidateExtremePlan();
            StopEffectObservation("进入极限模式，常态清理观察提前结束");extremeTransition=true;busy=true;UpdateButtons();UpdateExtremeButtons();if(extremeRuntime!=null)extremeRuntime.Dispose();extremeRuntime=new ExtremeRuntime();
            var elapsed=Stopwatch.StartNew();bool entering=true;string currentStep="正在核验恢复入口并启动守护程序";
            using(var progressTimer=new System.Windows.Forms.Timer {Interval=1000}) {
                Action showProgress=()=>extremeStatus.Text=currentStep+" · 已用 "+(int)elapsed.Elapsed.TotalSeconds+" 秒";
                progressTimer.Tick+=(sender,args)=>showProgress();showProgress();progressTimer.Start();
                Action<string> notify=message=>{try {BeginInvoke((Action)(()=>{Log(message);currentStep=message;if(entering)showProgress();else extremeStatus.Text=message;}));}catch(InvalidOperationException){}};
                try {await Task.Run(()=>extremeRuntime.Enter(plan,notify));extremeStatus.Text="极限模式运行中 · 本次进入用时 "+elapsed.Elapsed.TotalSeconds.ToString("0.0")+" 秒";}
                catch(Exception error){
                    if(!extremeRuntime.HasSession){extremeRuntime.Dispose();extremeRuntime=null;}
                    extremeStatus.Text="未能进入："+error.Message;Log(extremeStatus.Text);}
                finally {progressTimer.Stop();entering=false;extremeTransition=false;busy=false;UpdateButtons();UpdateExtremeButtons();}
            }
            if(extremeCloseRequested||extremeWindowCloseRequested)await ExitExtreme(extremeCloseRequested);
        }
        async Task<bool> ExitExtreme(bool closing) {
            if(extremeTransition)return false;
            if(!ExtremeExecutionEnabled||!ExecutionEnvironmentAllowed)return false;
            extremeTransition=true;busy=true;UpdateButtons();UpdateExtremeButtons();bool complete=false;
            Action<string> notify=message=>{try{BeginInvoke((Action)(()=>{Log(message);extremeStatus.Text=message;}));}catch(InvalidOperationException){}};
            try {
                bool historical=extremeRuntime==null||!extremeRuntime.HasSession;
                bool hadPending=false;
                complete=await Task.Run(()=>{
                    if(!historical)return extremeRuntime.Exit(notify);
                    if(!ExtremeWindows.IsAdmin)throw new InvalidOperationException("需要管理员权限检查历史恢复记录。");
                    return ExtremeRuntime.RecoverPending(notify,out hadPending);
                });
                if(complete){
                    if(extremeRuntime!=null)extremeRuntime.Dispose();
                    extremeRuntime=null;InvalidateExtremePlan();
                    extremeStatus.Text=historical&&!hadPending?"没有待恢复会话。":"系统、服务和桌面恢复通过检查。";
                } else extremeStatus.Text="还有待恢复的会话，请查看记录后重试。";
            }
            catch(Exception error){extremeStatus.Text="恢复未通过核验。"+error.Message;Log(extremeStatus.Text);}
            finally {extremeTransition=false;busy=false;UpdateButtons();UpdateExtremeButtons();}
            if(complete&&extremeWindowCloseRequested)HideExtremeWindow();
            if(complete&&extremeCloseRequested){extremeCloseRequested=false;if(!IsDisposed&&!Disposing)BeginInvoke((Action)(()=>Close()));}
            return complete;
        }
        async Task PollExtremeClose(){
            if((!extremeCloseRequested&&!extremeWindowCloseRequested)||extremeTransition||extremeClosePolling||busy)return;
            extremeClosePolling=true;
            try{
                var current=extremeRuntime;
                if(current==null){bool pending=await Task.Run(()=>RecoverySetup.HasPending());if(!pending&&extremeWindowCloseRequested&&!IsDisposed&&!Disposing)HideExtremeWindow();return;}
                var phase=await Task.Run(()=>current.Phase);
                if(IsDisposed||Disposing||(!extremeCloseRequested&&!extremeWindowCloseRequested)||extremeTransition||busy)return;
                if(!phase.HasValue||phase==ModePhase.Active||phase==ModePhase.Restored)await ExitExtreme(extremeCloseRequested);
            }catch(JournalBusyException){}
            catch(Exception error){if(!IsDisposed)Log("等待独立恢复完成："+error.Message);}
            finally{extremeClosePolling=false;}
        }
    }
}
