using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MemoryCare {
    internal sealed class EffectPlot : Control {
        internal CleanupEffect Record;
        internal EffectPlot(){DoubleBuffered=true;BackColor=Color.White;}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            if(Record==null){g.DrawString("完成一次清理后，将在这里显示 60 秒的可用内存曲线。",Font,Brushes.DimGray,20,25);return;}
            var points=Record.Samples.ToArray();int textHeight=(int)Math.Ceiling(g.MeasureString("0",Font).Height),left=(int)Math.Ceiling(g.MeasureString("00000 MB",Font).Width)+8,top=textHeight+10,bottom=textHeight*2+12;var box=new Rectangle(left,top,Math.Max(1,Width-left-28),Math.Max(1,Height-top-bottom));
            double min=Math.Min(Record.Before.Available,points.Min(p=>(double)p.Available))/1048576.0,max=Math.Max(Record.Before.Available,points.Max(p=>(double)p.Available))/1048576.0;
            double pad=Math.Max(32,(max-min)*0.12);min=Math.Max(0,min-pad);max+=pad;
            using(var grid=new Pen(Color.FromArgb(226,231,237)))using(var line=new Pen(Color.FromArgb(0,103,192),2))using(var baseline=new Pen(Color.Gray,1)){
                baseline.DashStyle=DashStyle.Dash;
                for(int i=0;i<=4;i++){float y=box.Top+box.Height*i/4F;g.DrawLine(grid,box.Left,y,box.Right,y);g.DrawString((max-(max-min)*i/4).ToString("0")+" MB",Font,Brushes.DimGray,2,y-textHeight/2F);}
                float beforeY=(float)(box.Bottom-(Record.Before.Available/1048576.0-min)/(max-min)*box.Height);g.DrawLine(baseline,box.Left,beforeY,box.Right,beforeY);
                double span=Math.Max(60,points.Last().Seconds);var locations=points.Select(p=>new PointF((float)(box.Left+p.Seconds/span*box.Width),(float)(box.Bottom-(p.Available/1048576.0-min)/(max-min)*box.Height))).ToArray();
                if(locations.Length>1)g.DrawLines(line,locations);foreach(var point in locations)g.FillEllipse(Brushes.SteelBlue,point.X-2,point.Y-2,4,4);
            }
            g.DrawString("清理前：灰虚线 · 清理后：蓝线",Font,Brushes.DimGray,box.Left,5);g.DrawString("0 秒",Font,Brushes.DimGray,box.Left,box.Bottom+10);g.DrawString(Math.Max(60,points.Last().Seconds).ToString("0")+" 秒",Font,Brushes.DimGray,box.Right-45,box.Bottom+10);
        }
    }
    internal sealed partial class MainForm {
        readonly ComboBox effectHistory=new ComboBox();
        readonly Label effectValues=new Label(),effectExplanation=new Label();
        readonly EffectPlot effectPlot=new EffectPlot();
        readonly List<CleanupRun> effects=new List<CleanupRun>();
        MemorySnapshot latestUiSnapshot,cleanupBefore;DateTime latestUiSnapshotUtc;
        readonly List<StageResult> cleanupStages=new List<StageResult>();
        void MarkCleanupStage(int index,StageState state,string message){cleanupStages.Add(StageResult.Make(index,state,message));}
        int cleanupLogStart=-1;string cleanupSource="手动清理";DateTime cleanupStarted;
        void BeginCleanupLog(string source){cleanupBefore=DateTime.UtcNow-latestUiSnapshotUtc<=TimeSpan.FromSeconds(10)?latestUiSnapshot:null;cleanupStages.Clear();cleanupLogStart=journal.TextLength;cleanupSource=source;cleanupStarted=DateTime.UtcNow;Log(source+"开始");}
        void FinishCleanupLog(CleanupEffect effect=null){if(cleanupLogStart<0&&effect==null)return;if(effect==null&&cleanupStages.Any(r=>r.State==StageState.Completed)&&EffectPoint.Valid(cleanupBefore)&&EffectPoint.Valid(latestUiSnapshot)){effect=new CleanupEffect(cleanupBefore,latestUiSnapshot,cleanupStages,false,DateTime.UtcNow);currentEffect=effect;effectWatch.Restart();}int start=cleanupLogStart<0?journal.TextLength:Math.Max(cleanupLogStart,journal.TextLength-65536);var run=new CleanupRun(cleanupSource,cleanupLogStart<0?DateTime.UtcNow:cleanupStarted,journal.Text.Substring(start),effect);effects.Insert(0,run);if(effects.Count>5)effects.RemoveAt(effects.Count-1);cleanupLogStart=-1;effectHistory.Items.Clear();effectHistory.Items.AddRange(effects.Cast<object>().ToArray());effectHistory.SelectedIndex=0;RefreshEffectView();}
        readonly Stopwatch effectWatch=new Stopwatch();
        CleanupEffect currentEffect;
        void BuildEffects(Control page){
            var layout=new TableLayoutPanel {Dock=DockStyle.Top,Height=510,Padding=new Padding(14),ColumnCount=1,RowCount=5};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));page.Controls.Add(layout);EventHandler fit=delegate {if(page.IsDisposed||layout.IsDisposed)return;float dpi;using(var graphics=page.CreateGraphics())dpi=graphics.DpiY;int height=Math.Max((int)Math.Ceiling(510*dpi/96.0),page.ClientSize.Height);if(layout.Height!=height)layout.Height=height;};page.Resize+=fit;fit(null,EventArgs.Empty);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,54));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,80));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,80));
            layout.Controls.Add(new Label {Text="清理后的 60 秒内存观察\r\n只读采样；不代表净释放量、响应速度或游戏帧率提升。",Dock=DockStyle.Fill},0,0);
            var actions=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,150));effectHistory.DropDownStyle=ComboBoxStyle.DropDownList;effectHistory.Dock=DockStyle.Fill;effectHistory.Margin=new Padding(0,8,6,0);effectHistory.SelectedIndexChanged+=delegate {RefreshEffectView();};actions.Controls.Add(effectHistory);
            var export=Button("导出观察报告",delegate {var run=effectHistory.SelectedItem as CleanupRun;var selected=run==null?null:run.Effect;if(selected==null){MessageBox.Show(this,"请先完成一次智能清理。");return;}using(var dialog=new SaveFileDialog {Filter="内存观察报告|*.xml",FileName="MemoryCare-observation-"+selected.CreatedUtc.ToLocalTime().ToString("yyyyMMdd-HHmmss")+".xml"})if(dialog.ShowDialog(this)==DialogResult.OK)try{selected.Export().Save(dialog.FileName);}catch(Exception error){MessageBox.Show(this,"报告未保存："+error.Message);}});actions.Controls.Add(export);layout.Controls.Add(actions,0,1);
            effectValues.Dock=DockStyle.Fill;effectValues.ForeColor=Color.FromArgb(30,67,110);effectValues.Font=new Font(Font.FontFamily,10);layout.Controls.Add(effectValues,0,2);effectPlot.Dock=DockStyle.Fill;layout.Controls.Add(effectPlot,0,3);effectExplanation.Dock=DockStyle.Fill;effectExplanation.Padding=new Padding(0,8,0,0);effectExplanation.ForeColor=Color.DimGray;layout.Controls.Add(effectExplanation,0,4);RefreshEffectView();
        }
        void StopEffectObservation(string reason){if(currentEffect!=null){currentEffect.Interrupt(reason);effectWatch.Stop();RefreshEffectView();}}
        void StartEffectObservation(MemorySnapshot before,MemorySnapshot after,IEnumerable<StageResult> results,bool automatic){
            currentEffect=new CleanupEffect(before,after,results,automatic,DateTime.UtcNow);FinishCleanupLog(currentEffect);effectWatch.Restart();RefreshEffectView();
        }
        void ObserveCleanupEffect(){
            if(currentEffect==null||currentEffect.State!=EffectState.Observing)return;
            try{currentEffect.Add(MemorySnapshot.Read(),effectWatch.Elapsed.TotalSeconds);}catch(Exception){currentEffect.Interrupt("无法读取内存状态，观察提前结束");}
            if(currentEffect.State!=EffectState.Observing)effectWatch.Stop();RefreshEffectView();
        }
        void RefreshEffectView(){
            var selectedRun=effectHistory.SelectedItem as CleanupRun;var record=selectedRun==null?null:selectedRun.Effect;effectExecution.Text=selectedRun==null?"选择一条清理记录查看对应执行过程。":selectedRun.ExecutionLog;effectPlot.Record=record;effectPlot.Invalidate();
            if(record==null){effectValues.Text=selectedRun==null?"还没有清理记录。保留最近 5 次执行结果。":"本次执行未产生可比较的观察数据。请查看右侧实际过程。";effectExplanation.Text="采样只在清理后进行；不会为了观察再次清理内存。缺页、磁盘延迟和帧时间尚未纳入。";return;}
            var latest=record.Samples.Last();effectValues.Text="可用内存：清理前 "+Native.Format(record.Before.Available)+" → 即时 "+Native.Format(record.After.Available)+" → 最近 "+Native.Format(latest.Available)+"（"+latest.Seconds.ToString("0")+" 秒）\r\n已提交内存："+Native.Format(record.Before.Commit)+" → "+Native.Format(latest.Commit);effectExplanation.Text=record.Summary();
        }
    }
}
