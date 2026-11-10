using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MemoryCare {
    internal sealed partial class MainForm {
        readonly Label simpleStatus=new Label(),simpleResult=new Label();
        readonly ProgressBar simpleProgress=new ProgressBar();
        readonly SimpleExecution suppliedSimpleExecution;
        Button simpleStart,simpleStop;
        bool simpleRunning;
        readonly Label simpleDuration=new Label(),simpleDelta=new Label();
        Panel simpleDetails;
        LinkLabel simpleDetailsLink;
        void BuildSimple(TabPage page,TabControl tabs,TabPage detailed){
            page.AutoScroll=true;var stack=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Padding=new Padding(2,8,2,10)};page.Controls.Add(stack);
            var operation=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Padding=new Padding(20),BackColor=Color.White,Margin=new Padding(0,0,0,12)};stack.Controls.Add(operation,0,0);
            operation.Controls.Add(new Label {Text="日常内存清理",AutoSize=true,Font=new Font(Font.FontFamily,14,FontStyle.Bold),ForeColor=Color.FromArgb(30,48,71),Margin=new Padding(0,0,0,10)},0,0);
            var note=new Label {Text="点击即整理闲置后台程序和低优先级缓存，保留前台与忙碌任务。",AutoSize=true,Margin=new Padding(0,0,0,14),ForeColor=Color.FromArgb(71,85,105)};operation.Controls.Add(note,0,1);
            var actions=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Margin=Padding.Empty};simpleStart=Button("一键安全清理",async delegate {await RunSimpleCleanup();});simpleStart.Size=new Size(208,52);simpleStart.AutoSize=false;simpleStart.Font=new Font(Font.FontFamily,13,FontStyle.Bold);simpleStart.BackColor=Color.FromArgb(37,99,235);simpleStart.ForeColor=Color.White;simpleStart.AccessibleName="一键安全清理";simpleStart.Margin=new Padding(0,0,12,8);actions.Controls.Add(simpleStart);actionButtons.Add(simpleStart);
            simpleStop=Button("停止后续清理",delegate {if(batchCancellation!=null)batchCancellation.Cancel();simpleStatus.Text="已收到停止请求，等待当前步骤返回。";UpdateButtons();});simpleStop.Visible=false;simpleStop.Enabled=false;simpleStop.Margin=new Padding(0,8,0,8);actions.Controls.Add(simpleStop);operation.Controls.Add(actions,0,2);
            simpleProgress.Dock=DockStyle.Top;simpleProgress.Height=6;simpleProgress.Visible=false;simpleProgress.Margin=new Padding(0,4,0,8);operation.Controls.Add(simpleProgress,0,3);homeAutoState.AutoSize=true;homeAutoState.ForeColor=Color.FromArgb(100,116,139);homeAutoState.Margin=new Padding(0,8,0,0);operation.Controls.Add(homeAutoState,0,4);
            var result=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Padding=new Padding(20),BackColor=Color.White,Margin=new Padding(0,0,0,12)};stack.Controls.Add(result,0,1);
            result.Controls.Add(new Label {Text="本次结果",AutoSize=true,ForeColor=Color.FromArgb(100,116,139),Margin=new Padding(0,0,0,8)},0,0);simpleStatus.Text="准备就绪";simpleStatus.AutoSize=true;simpleStatus.Font=new Font(Font.FontFamily,12,FontStyle.Bold);simpleStatus.ForeColor=Color.FromArgb(30,48,71);simpleStatus.Margin=new Padding(0,0,0,8);result.Controls.Add(simpleStatus,0,1);
            simpleDuration.Text="尚未执行清理";simpleDuration.AutoSize=true;simpleDuration.ForeColor=Color.FromArgb(100,116,139);result.Controls.Add(simpleDuration,0,2);simpleDelta.AutoSize=true;simpleDelta.ForeColor=Color.FromArgb(71,85,105);simpleDelta.Margin=new Padding(0,6,0,6);result.Controls.Add(simpleDelta,0,3);
            simpleDetailsLink=new LinkLabel {Text="查看详细原因",AutoSize=true,LinkColor=Color.FromArgb(37,99,235),Margin=new Padding(0,8,0,4),AccessibleName="展开清理详情"};simpleDetails=new Panel {Dock=DockStyle.Top,AutoSize=true,Visible=false,Padding=new Padding(12),BackColor=Color.FromArgb(246,248,251)};simpleResult.AutoSize=true;simpleResult.Dock=DockStyle.Top;simpleResult.ForeColor=Color.FromArgb(71,85,105);simpleDetails.Controls.Add(simpleResult);simpleDetailsLink.LinkClicked+=delegate {simpleDetails.Visible=!simpleDetails.Visible;simpleDetailsLink.Text=simpleDetails.Visible?"收起详细原因":"查看详细原因";};result.Controls.Add(simpleDetailsLink,0,4);result.Controls.Add(simpleDetails,0,5);
            var footer=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(4,2,4,8)};footer.Controls.Add(new Label {Text="不关闭应用，不停止服务。内存变化包含系统和其他应用活动，不是净释放量。",AutoSize=true,ForeColor=Color.FromArgb(100,116,139)});var more=new LinkLabel {Text="查看清理选项",AutoSize=true,LinkColor=Color.FromArgb(37,99,235),Margin=new Padding(0,10,0,0)};more.LinkClicked+=delegate {tabs.SelectedTab=detailed;optionsTabs.SelectedIndex=0;};footer.Controls.Add(more);stack.Controls.Add(footer,0,2);
            EventHandler fit=delegate {int width=Math.Max(260,page.ClientSize.Width-60);foreach(var label in new[]{note,homeAutoState,simpleStatus,simpleDelta,simpleResult})if(label.MaximumSize.Width!=width)label.MaximumSize=new Size(width,0);};page.Resize+=fit;fit(null,EventArgs.Empty);
        }
        void UpdateSimpleButtons(){if(simpleStop!=null){simpleStop.Enabled=simpleRunning&&batchCancellation!=null&&!batchCancellation.IsCancellationRequested;simpleStop.Visible=simpleRunning;}simpleProgress.Visible=simpleRunning;if(simpleDetailsLink!=null)simpleDetailsLink.Visible=simpleResult.Text.Length>0;}
        async Task RunSimpleCleanup(){
            if(busy||TestWindowOpen)return;
#if EXTREME_PREVIEW
            if(ExtremeWindowOpen||ExtremeRiskPending){simpleStatus.Text="请先关闭极限模式窗口，再使用简单清理。";return;}
#endif
            if((DateTime.UtcNow-lastAction).TotalSeconds<30){simpleStatus.Text="刚完成一次操作，请稍等 30 秒再试。";return;}
            var settings=preferences.Copy();string extra=protection.Text;
            var environment=suppliedSimpleExecution??new SimpleExecution(MemorySnapshot.Read,(index,token)=>RunSmartStage(index,false,true,settings.SmartAllowList,false,settings.FlushVolume,extra,settings.Allowed.ToArray(),token,false));
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            try {var memory=environment.Read();string reason=SimpleCleaner.BlockReason(memory);if(reason!=null){simpleStatus.Text="暂不清理，请查看原因";simpleResult.Text=reason+"。\r\n没有执行清理，应用和设置保持原样。";simpleProgress.Value=0;simpleDuration.Text="未执行清理";simpleDelta.Text="";simpleDetailsLink.Visible=true;return;}}
            catch(Exception error){simpleStatus.Text="无法安全检查内存，未开始清理。";simpleResult.Text=error.Message;return;}
            StopEffectObservation("开始简单清理，上一轮观察提前结束");BeginCleanupLog("一键安全清理");busy=true;simpleRunning=true;batchCancellation=new CancellationTokenSource();lastAction=DateTime.UtcNow;InvalidatePlan();UpdateButtons();simpleProgress.Value=0;simpleStatus.Text="正在检查并安全整理，请稍候…";simpleResult.Text="";
            try {
                var outcome=await SimpleCleaner.Run(environment,Native.Admin,result=>{if(result.State==StageState.Running)simpleStatus.Text=result.Index==0?"正在整理合格的闲置后台程序…":"正在回收最低优先级缓存…";else simpleProgress.Value=Math.Min(100,(result.Index+1)*100/6);},batchCancellation.Token);
                var selected=outcome.Results.Where(r=>r.Index==0||r.Index==2).ToArray();int completed=selected.Count(r=>r.State==StageState.Completed),failed=selected.Count(r=>r.State==StageState.Failed);
                bool cancelled=outcome.Results.Any(r=>r.State==StageState.Cancelled);
                simpleStatus.Text=cancelled?"已停止后续清理":failed>0?(completed>0?"部分完成，有项目未能处理":"本次未能完成清理"):completed>0?"安全清理完成":"未完成清理，请查看原因";
                simpleResult.Text=string.Join("\r\n",selected.Select(r=>SmartCoordinator.Names[r.Index]+"："+(r.Index==2&&!Native.Admin?"当前权限下保留系统缓存，应用整理不受影响":r.Message)));
                if(EffectPoint.Valid(outcome.Before)&&EffectPoint.Valid(outcome.After)){
                    simpleDelta.Text="可用内存："+Native.Format(outcome.Before.Available)+" → "+Native.Format(outcome.After.Available)+"（含系统及其他应用变化）";
                    simpleResult.Text+="\r\n可用内存："+Native.Format(outcome.Before.Available)+" → "+Native.Format(outcome.After.Available)+"（含系统及其他应用变化）";

                }
                Log("简单模式："+simpleStatus.Text+" / "+simpleResult.Text);if(EffectPoint.Valid(outcome.Before)&&EffectPoint.Valid(outcome.After))StartEffectObservation(outcome.Before,outcome.After,outcome.Results,false);
            }catch(OperationCanceledException){simpleStatus.Text="已停止后续清理";}
            catch(Exception error){simpleStatus.Text="清理已停止，请查看原因。";simpleResult.Text=error.Message;Log("简单模式："+error.Message);}
            finally {FinishCleanupLog();simpleDuration.Text="本次耗时 "+elapsed.Elapsed.TotalSeconds.ToString("0.0")+" 秒";simpleStatus.ForeColor=simpleStatus.Text.Contains("失败")||simpleStatus.Text.Contains("未能")?Color.FromArgb(153,58,44):Color.FromArgb(30,48,71);busy=false;simpleRunning=false;lastAction=DateTime.UtcNow;batchCancellation.Dispose();batchCancellation=null;UpdateButtons();RefreshStats();RefreshAutomationStatus();}
        }
    }
}
