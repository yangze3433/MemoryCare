using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MemoryCare {
    internal static class TestMemoryCoordinator {
        internal static readonly string[] Names={"应用工作集","修改后的页面列表","待机列表 · 优先级 0","待机列表 · 全部","系统文件缓存工作集","修改后的文件缓存","注册表缓存","合并内存列表"};
        internal static async Task<List<StageResult>> Run(bool[] selection,bool admin,Func<int,CancellationToken,Task<StageResult>> action,Action<StageResult> update,CancellationToken token){
            if(selection==null||selection.Length!=8)throw new ArgumentException("需要八个内存测试项目。");var selected=(bool[])selection.Clone();var results=new List<StageResult>();bool stopped=false;
            for(int i=0;i<8;i++){
                StageResult result;
                if(stopped||token.IsCancellationRequested){stopped=true;result=StageResult.Make(i,StageState.Cancelled,"已停止后续测试");}
                else if(!selected[i])result=StageResult.Make(i,StageState.Skipped,"未选择");
                else if(i>0&&!admin)result=StageResult.Make(i,StageState.Skipped,"此项目需要管理员权限");
                else {update(StageResult.Make(i,StageState.Running,"正在请求 Windows 处理…"));try{result=await action(i,token);if(result==null)throw new InvalidOperationException("没有返回测试结果。");result.Index=i;}catch(OperationCanceledException){stopped=true;result=StageResult.Make(i,StageState.Cancelled,"已取消");}catch(Exception error){result=StageResult.Make(i,StageState.Failed,error.Message);}}
                results.Add(result);update(result);
            }return results;
        }
    }
    internal sealed partial class MainForm {
        Form testWindow;
        Button testLaunch,testRun,testPrepare,testExtreme,testStop;
        readonly ListView testItems=new ListView();
        readonly Label testStatus=new Label();
        readonly ComboBox testVolume=new ComboBox();
        bool TestWindowOpen {get{return testWindow!=null&&testWindow.Visible;}}
        void InitializeTestEntry(TableLayoutPanel header,Button admin){
#if EXTREME_PREVIEW
            header.ColumnCount=4;header.SetColumn(extremeLaunch,2);header.SetColumn(admin,3);
#else
            header.ColumnCount=3;header.SetColumn(admin,2);
#endif
            header.ColumnStyles.Clear();header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,140));
#if EXTREME_PREVIEW
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,145));
#endif
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,210));
            testLaunch=Button("测试模式",delegate {if(busy)return;if(testWindow==null||testWindow.IsDisposed)BuildTestWindow();testWindow.Show(this);testWindow.Activate();UpdateButtons();});testLaunch.Dock=DockStyle.Fill;header.Controls.Add(testLaunch,1,0);actionButtons.Add(testLaunch);
        }
        void BuildTestWindow(){
            testWindow=new Form {Text="测试模式 · 内存清理",Size=new Size(1040,740),MinimumSize=new Size(940,680),StartPosition=FormStartPosition.CenterParent,Font=Font,BackColor=BackColor};
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=1,RowCount=5};testWindow.Controls.Add(layout);foreach(float h in new[]{70F,46F,120F})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,64));
            layout.Controls.Add(new Label {Text="全功能测试 · 实际请求 Windows 执行\r\n八项内存功能可单独或批量测试，不依赖开机恢复任务。不会自动关闭应用或停止服务；极限模式需先准备恢复入口。",Dock=DockStyle.Fill,ForeColor=Color.FromArgb(25,48,78)},0,0);
            var actions=new FlowLayoutPanel {Dock=DockStyle.Fill};testRun=Button("测试勾选的内存项目",async delegate {await RunMemoryTests();});actions.Controls.Add(testRun);actionButtons.Add(testRun);testStop=Button("停止后续测试",delegate {if(batchCancellation!=null)batchCancellation.Cancel();UpdateButtons();});actions.Controls.Add(testStop);testStop.Enabled=false;
            actions.Controls.Add(new Label {Text="缓存写回磁盘：",AutoSize=true,Margin=new Padding(12,10,0,0)});testVolume.DropDownStyle=ComboBoxStyle.DropDownList;testVolume.Width=90;foreach(var drive in DriveInfo.GetDrives())try{if(drive.DriveType==DriveType.Fixed&&drive.IsReady)testVolume.Items.Add(drive.Name);}catch(IOException){}if(testVolume.Items.Contains(Path.GetPathRoot(Environment.SystemDirectory)))testVolume.SelectedItem=Path.GetPathRoot(Environment.SystemDirectory);else if(testVolume.Items.Count>0)testVolume.SelectedIndex=0;actions.Controls.Add(testVolume);layout.Controls.Add(actions,0,1);
            testStatus.Text="内存测试已就绪。系统级测试需要管理员权限；不会把请求成功冒充为净释放量。";testStatus.Dock=DockStyle.Fill;testStatus.AutoEllipsis=true;layout.Controls.Add(testStatus,0,2);
            testItems.Dock=DockStyle.Fill;testItems.View=View.Details;testItems.CheckBoxes=true;testItems.FullRowSelect=true;testItems.Columns.Add("测试项目",215);testItems.Columns.Add("状态",90);testItems.Columns.Add("实际结果 / 原因",610);testItems.Items.Clear();foreach(string name in TestMemoryCoordinator.Names)testItems.Items.Add(new ListViewItem(new[]{name,"待测试",""}) {Checked=true});testItems.ItemCheck+=delegate(object sender,ItemCheckEventArgs e){if(busy)e.NewValue=e.CurrentValue;};layout.Controls.Add(testItems,0,3);
            var recovery=new FlowLayoutPanel {Dock=DockStyle.Fill};testPrepare=Button("检查 / 修复恢复入口",async delegate {await PrepareTestRecovery();});recovery.Controls.Add(testPrepare);actionButtons.Add(testPrepare);
#if EXTREME_PREVIEW
            testExtreme=Button("打开极限模式测试",async delegate {if(busy)return;await OpenExtremeWindow();UpdateButtons();});recovery.Controls.Add(testExtreme);actionButtons.Add(testExtreme);
#endif
            layout.Controls.Add(recovery,0,4);testWindow.FormClosing+=delegate(object sender,FormClosingEventArgs e){if(e.CloseReason==CloseReason.FormOwnerClosing)return;e.Cancel=true;if(busy){if(batchCancellation!=null)batchCancellation.Cancel();testStatus.Text="已请求停止后续操作，等待当前 Windows 请求返回后再关闭。";}else {testWindow.Hide();UpdateButtons();}};
        }
        void UpdateTestButtons(){if(testStop!=null)testStop.Enabled=busy&&batchCancellation!=null&&!batchCancellation.IsCancellationRequested;if(testVolume!=null)testVolume.Enabled=!busy;}
        async Task RunMemoryTests(){
            if(busy)return;if((DateTime.UtcNow-lastAction).TotalSeconds<30){testStatus.Text="请等待 30 秒操作间隔后再测试。";return;}
            var selected=testItems.Items.Cast<ListViewItem>().Select(i=>i.Checked).ToArray();if(!selected.Any(x=>x)){testStatus.Text="请至少选择一项。";return;}
            string volume=testVolume.SelectedItem as string,extra=protection.Text;var settings=preferences.Copy();
            if(MessageBox.Show(testWindow,"将实际执行勾选的内存接口，可能引发缓存重建、磁盘写回和暂时卡顿。应用保护名单不适用于全局缓存。\r\n\r\n不会关闭应用或停止服务。是否开始这批测试？","内存接口测试",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            busy=true;batchCancellation=new CancellationTokenSource();StopEffectObservation("开始内存接口测试，观察提前结束");BeginCleanupLog("内存接口测试");UpdateButtons();
            try{var results=await TestMemoryCoordinator.Run(selected,Native.Admin,async (index,token)=>{
                token.ThrowIfCancellationRequested();if(index==0)return await RunSmartStage(0,false,false,settings.SmartAllowList,false,volume,extra,settings.Allowed.ToArray(),token,false);
                string value=await Task.Run(()=>{token.ThrowIfCancellationRequested();return Native.ExecuteAdvanced(index-1,volume,true);});return StageResult.Make(index,StageState.Completed,value);
            },result=>{var row=testItems.Items[result.Index];row.SubItems[1].Text=result.State==StageState.Running?"处理中":result.State==StageState.Completed?"请求完成":result.State==StageState.Failed?"失败":result.State==StageState.Cancelled?"已停止":"跳过";row.SubItems[2].Text=result.Message;if(result.State!=StageState.Running)Log("测试模式 / "+row.Text+"："+result.Message);},batchCancellation.Token);foreach(var r in results)MarkCleanupStage(r.Index,r.State,r.Message);testStatus.Text="测试结束：请求完成 "+results.Count(r=>r.State==StageState.Completed)+"，失败 "+results.Count(r=>r.State==StageState.Failed)+"。逐项查看结果；请求完成不代表释放等量内存。";}
            catch(Exception error){testStatus.Text="测试停止："+error.Message;}
            finally{RefreshStats();FinishCleanupLog();busy=false;lastAction=DateTime.UtcNow;batchCancellation.Dispose();batchCancellation=null;UpdateButtons();}
        }
        async Task PrepareTestRecovery(){
            if(busy)return;
#if EXTREME_PREVIEW
            if(!Native.Admin){testStatus.Text="请使用主界面的管理员按钮重新打开。";return;}
            if(MessageBox.Show(testWindow,"将安装本工具的独立恢复组件，并登记开机、当前用户登录和桌面恢复三项计划任务。不会进入极限模式，也不会关闭应用或停止服务。\r\n\r\n是否准备并检查恢复入口？","准备恢复入口",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
            busy=true;UpdateButtons();try{string sid=MemoryCare.Extreme.ExtremeWindows.CurrentSid;string helper=await Task.Run(()=>MemoryCare.Extreme.RecoverySetup.PrepareForTesting(sid));testStatus.Text="三项恢复入口已通过检查，可以打开极限模式测试。\r\n"+helper;Log(testStatus.Text);}catch(Exception error){testStatus.Text=error.Message;Log("恢复入口诊断："+error.Message);}finally{busy=false;UpdateButtons();}
#else
            testStatus.Text="恢复与极限测试需要完整版；此普通版仍可测试全部八项内存接口。";await Task.FromResult(0);
#endif
        }
    }
}
