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
        Button ordinaryStart,simpleStart,simpleStop;
        bool simpleRunning;
        readonly Label simpleDuration=new Label(),simpleDelta=new Label();
        Panel simpleDetails;
        TableLayoutPanel simpleResultPanel;
        LinkLabel simpleDetailsLink;
        void BuildSimple(TabPage page){
            page.AutoScroll=true;
            var stack=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(0,6,0,8),Margin=Padding.Empty};
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));page.Controls.Add(stack);

            var metrics=new TableLayoutPanel {Dock=DockStyle.Fill,Height=150,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
            for(int i=0;i<3;i++)metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100F/3));
            metrics.RowStyles.Add(new RowStyle(SizeType.Percent,100));stack.RowStyles.Add(new RowStyle(SizeType.Absolute,150));stack.Controls.Add(metrics,0,0);
            var gauges=new[]{physicalGauge,virtualGauge,cacheGauge};
            for(int i=0;i<gauges.Length;i++){gauges[i].Dock=DockStyle.Fill;gauges[i].Margin=new Padding(i==0?0:5,0,i==2?0:5,0);metrics.Controls.Add(gauges[i],i,0);}

            health.Dock=DockStyle.Fill;health.TextAlign=ContentAlignment.MiddleLeft;health.ForeColor=WorkspaceColors.Muted;health.Margin=new Padding(0,0,0,5);
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute,40));stack.Controls.Add(health,0,1);

            var choices=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=2,BackColor=Color.White,Padding=new Padding(20,16,20,12),Margin=Padding.Empty};
            choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            choices.RowStyles.Add(new RowStyle(SizeType.AutoSize));choices.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            ordinaryStart=Button("普通清理",async delegate {await RunHomeCleanup(HomeCleanup.Ordinary);});
            simpleStart=Button("一键安全清理",async delegate {await RunHomeCleanup(HomeCleanup.Safe);});
            StylePrimary(ordinaryStart);
            AddHomeChoice(choices,0,ordinaryStart,"整理白名单外的后台工作集。管理员可再执行五项系统操作，可能写盘。");
            AddHomeChoice(choices,1,simpleStart,"每批最多整理 10 个后台进程，管理员可回收最低优先级待机页。");
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));stack.Controls.Add(choices,0,2);

            var autoRow=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,BackColor=WorkspaceColors.Tint,ColumnCount=2,Padding=new Padding(20,11,20,11),Margin=new Padding(0,10,0,0)};
            autoRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));autoRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            homeAutoState.Dock=DockStyle.Fill;homeAutoState.AutoSize=true;homeAutoState.TextAlign=ContentAlignment.MiddleLeft;homeAutoState.ForeColor=WorkspaceColors.Ink;homeAutoState.Margin=new Padding(0,4,10,4);
            autoRow.Controls.Add(homeAutoState,0,0);
            var ruleLink=new LinkLabel {Text="自动规则",AutoSize=true,Anchor=AnchorStyles.Right,LinkColor=WorkspaceColors.Accent,LinkBehavior=LinkBehavior.HoverUnderline,Margin=new Padding(8,4,0,4)};
            ruleLink.LinkClicked+=delegate {NavigateWorkspace(1);optionsTabs.SelectedIndex=1;};autoRow.Controls.Add(ruleLink,1,0);
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));stack.Controls.Add(autoRow,0,3);

            simpleResultPanel=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,Visible=false,BackColor=Color.White,ColumnCount=1,Padding=new Padding(20,12,20,16),Margin=new Padding(0,14,0,0)};
            simpleResultPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var resultHeader=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,Margin=Padding.Empty};
            resultHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));resultHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            simpleStatus.AutoSize=true;simpleStatus.Font=new Font(Font.FontFamily,12,FontStyle.Bold);simpleStatus.ForeColor=WorkspaceColors.Ink;simpleStatus.Margin=new Padding(0,8,8,8);resultHeader.Controls.Add(simpleStatus,0,0);
            simpleStop=Button("停止后续清理",delegate {if(batchCancellation!=null)batchCancellation.Cancel();simpleStatus.Text="正在停止，等待当前步骤完成…";UpdateButtons();});
            simpleStop.Visible=simpleStop.Enabled=false;resultHeader.Controls.Add(simpleStop,1,0);simpleResultPanel.Controls.Add(resultHeader,0,0);
            simpleProgress.Height=5;simpleProgress.Dock=DockStyle.Top;simpleProgress.Visible=false;simpleProgress.Margin=new Padding(0,2,0,8);simpleResultPanel.Controls.Add(simpleProgress,0,1);
            simpleDuration.AutoSize=true;simpleDuration.ForeColor=WorkspaceColors.Muted;simpleDuration.Margin=Padding.Empty;simpleResultPanel.Controls.Add(simpleDuration,0,2);
            simpleDelta.AutoSize=true;simpleDelta.Margin=new Padding(0,7,0,0);simpleDelta.ForeColor=WorkspaceColors.Ink;simpleResultPanel.Controls.Add(simpleDelta,0,3);
            simpleDetailsLink=new LinkLabel {Text="查看详情",AutoSize=true,LinkColor=WorkspaceColors.Accent,LinkBehavior=LinkBehavior.HoverUnderline,Margin=new Padding(0,8,0,0),AccessibleName="展开清理详情"};
            simpleDetails=new Panel {Dock=DockStyle.Top,AutoSize=true,Visible=false,Padding=new Padding(12),BackColor=WorkspaceColors.Canvas,Margin=new Padding(0,7,0,0)};
            simpleResult.AutoSize=true;simpleResult.Dock=DockStyle.Top;simpleResult.ForeColor=WorkspaceColors.Ink;simpleDetails.Controls.Add(simpleResult);
            simpleDetailsLink.LinkClicked+=delegate {simpleDetails.Visible=!simpleDetails.Visible;simpleDetailsLink.Text=simpleDetails.Visible?"收起详情":"查看详情";};
            simpleResultPanel.Controls.Add(simpleDetailsLink,0,4);simpleResultPanel.Controls.Add(simpleDetails,0,5);
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));stack.Controls.Add(simpleResultPanel,0,4);
            EventHandler fit=delegate {int width=Math.Max(190,page.ClientSize.Width-75);
                simpleResult.MaximumSize=new Size(width,0);simpleStatus.MaximumSize=new Size(Math.Max(120,width-150),0);homeAutoState.MaximumSize=new Size(Math.Max(120,width-95),0);};
            page.Resize+=fit;fit(null,EventArgs.Empty);
        }
        void AddHomeChoice(TableLayoutPanel group,int column,Button start,string text){
            start.Dock=DockStyle.Fill;start.AutoSize=false;start.Height=45;start.MinimumSize=new Size(118,45);start.Margin=new Padding(column==0?0:8,0,column==0?8:0,0);
            start.Font=new Font(start.Font.FontFamily,11,FontStyle.Bold);start.AccessibleName=start.Text;start.AccessibleDescription=text+" 工作集遵守程序保护名单。";
            group.Controls.Add(start,column,0);actionButtons.Add(start);
            var note=new Label {Text=text,Dock=DockStyle.Fill,AutoSize=true,ForeColor=WorkspaceColors.Muted,Margin=new Padding(column==0?0:8,10,column==0?8:0,3)};
            group.Controls.Add(note,column,1);
        }
        void UpdateSimpleButtons(){if(simpleStop!=null){simpleStop.Enabled=simpleRunning&&batchCancellation!=null&&!batchCancellation.IsCancellationRequested;simpleStop.Visible=simpleRunning;}simpleProgress.Visible=simpleRunning;if(simpleDetailsLink!=null)simpleDetailsLink.Visible=simpleResult.Text.Length>0;}
        async Task RunHomeCleanup(HomeCleanup profile) {
            if(busy||TestWindowOpen)return;
#if EXTREME_PREVIEW
            if(ExtremeWindowOpen||ExtremeRiskPending)return;
#endif
            simpleResultPanel.Visible=true;
            if(!CleanupReady(lastAction,DateTime.UtcNow)){
                simpleStatus.Text=CleanupIntervalNotice;
                simpleDuration.Text="";simpleDelta.Text="";simpleResult.Text="";
                simpleDetails.Visible=false;simpleDetailsLink.Visible=false;return;
            }
            bool ordinary=profile==HomeCleanup.Ordinary;
            string title=ordinary?"普通清理":"一键安全清理";
            var names=ordinary?SimpleCleaner.OrdinaryNames:SmartCoordinator.Names;
            var settings=preferences.Copy();
            string extra=protection.Text;
            string[] allowed=settings.Allowed.ToArray();
            SimpleExecution environment;
            try {
                if(preferencesReadError!=null)throw new InvalidOperationException("程序保护设置读取失败，请检查 preferences.xml 并重新打开，或在程序保护页重新保存。"+preferencesReadError);
                var whitelist=LoadWorkingSetWhitelist();
                environment=suppliedSimpleExecution??new SimpleExecution(MemorySnapshot.Read,(index,token)=>{
                    if(index==0)return RunWorkingSets(false,settings.SmartAllowList,extra,allowed,whitelist,ordinary,token);
                    int operation=ordinary?SimpleCleaner.OrdinarySystemOperation(index):1;
                    return RunSystemStage(index,operation,false,ordinary?"ALL_FIXED":settings.FlushVolume,token);
                });
                string reason=SimpleCleaner.BlockReason(environment.Read());
                if(reason!=null)throw new InvalidOperationException(reason);
            }catch(Exception error){
                simpleStatus.Text="暂不清理，请查看原因";simpleResult.Text=error.Message;simpleDetails.Visible=true;
                simpleDetailsLink.Text="收起详情";simpleDetailsLink.Visible=true;simpleProgress.Value=0;
                simpleDuration.Text="未执行清理";simpleDelta.Text="";return;
            }
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            StopEffectObservation("开始"+title+"，上一轮观察提前结束");BeginCleanupLog(title);
            busy=true;simpleRunning=true;batchCancellation=new CancellationTokenSource();lastAction=DateTime.UtcNow;
            InvalidatePlan();UpdateButtons();simpleProgress.Value=0;simpleResult.Text="";simpleDelta.Text="";
            simpleStatus.Text="正在执行"+title;simpleDuration.Text="";simpleDetails.Visible=false;simpleDetailsLink.Text="查看详情";
            try {
                var outcome=await SimpleCleaner.Run(environment,Native.Admin,result=>{
                    if(result.State==StageState.Running)simpleStatus.Text="正在整理"+names[result.Index]+"…";
                    else simpleProgress.Value=Math.Min(100,(result.Index+1)*100/6);
                },batchCancellation.Token,profile);
                var selected=outcome.Results.Where(r=>ordinary||r.Index==0||r.Index==2).ToArray();
                int completed=selected.Count(r=>r.State==StageState.Completed),failed=selected.Count(r=>r.State==StageState.Failed);
                if(selected.Any(r=>r.State==StageState.Cancelled))simpleStatus.Text="已停止后续清理";
                else if(ordinary)simpleStatus.Text="普通清理 · 完成 "+completed+" 项，跳过 "+selected.Count(r=>r.State==StageState.Skipped)+" 项，失败 "+failed+" 项";
                else simpleStatus.Text=failed>0?(completed>0?"部分完成，有项目未能处理":"本次未能完成清理"):completed>0?"安全清理完成":"未完成清理，请查看原因";
                simpleResult.Text=string.Join("\r\n",selected.Select(r=>names[r.Index]+" · "+StageLabel(r.State)+"　"+r.Message));
                if(EffectPoint.Valid(outcome.Before)&&EffectPoint.Valid(outcome.After)){
                    simpleDelta.Text="可用物理内存　"+Native.Format(outcome.Before.Available)+" → "+Native.Format(outcome.After.Available)
                        +"\r\n系统已提交量　"+Native.Format(outcome.Before.Commit)+" → "+Native.Format(outcome.After.Commit);
                    simpleResult.Text+="\r\n内存变化包含其他应用的活动。";
                }
                Log(title+"："+simpleStatus.Text+"\r\n"+simpleResult.Text+"\r\n"+simpleDelta.Text);
                if(EffectPoint.Valid(outcome.Before)&&EffectPoint.Valid(outcome.After))StartEffectObservation(outcome.Before,outcome.After,selected,false);
            }catch(OperationCanceledException){simpleStatus.Text="已停止后续清理";}
            catch(Exception error){simpleStatus.Text="清理已停止，请查看原因。";simpleResult.Text=error.Message;Log(title+"："+error.Message);}
            finally {
                FinishCleanupLog();simpleDuration.Text="本次耗时 "+elapsed.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
                simpleStatus.ForeColor=simpleStatus.Text.Contains("未能")?Color.FromArgb(153,58,44):Color.FromArgb(30,48,71);
                busy=false;simpleRunning=false;lastAction=DateTime.UtcNow;batchCancellation.Dispose();batchCancellation=null;
                UpdateButtons();RefreshStats();RefreshAutomationStatus();
            }
        }
        static string StageLabel(StageState state) {
            switch(state) {
                case StageState.Completed:return "已完成";
                case StageState.Skipped:return "跳过";
                case StageState.Cancelled:return "已停止";
                case StageState.Failed:return "失败";
                default:throw new ArgumentOutOfRangeException("state");
            }
        }
    }
}
