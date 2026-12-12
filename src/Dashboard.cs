using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MemoryCare {
    internal sealed class MemoryGauge : Control {
        internal readonly string Title,Indicator;
        readonly Color accent;
        internal bool HasValue {get;private set;}
        internal double Fraction {get;private set;}
        string primary="正在读取…",secondary="";
        internal MemoryGauge(string title,string indicator,Color color){Title=title;Indicator=indicator;accent=color;DoubleBuffered=true;BackColor=Color.White;Margin=new Padding(4,0,4,0);AccessibleRole=AccessibleRole.Graphic;AccessibleName=title+"仪表盘";}
        internal void SetValues(ulong used,ulong total,string main,string note){HasValue=total>0&&used<=total;Fraction=HasValue?(double)used/total:0;primary=main;secondary=note;UpdateDescription();Invalidate();}
        internal void Unavailable(string note){HasValue=false;Fraction=0;primary="统计不可用";secondary=note;UpdateDescription();Invalidate();}
        void UpdateDescription(){AccessibleDescription=Title+"，"+Indicator+"："+(HasValue?(Fraction*100).ToString("0.0")+"%，":"未知，")+primary+"；"+secondary;}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var g=e.Graphics;
            float scale=Math.Max(0.5F,Math.Min(Height/100F,Width/185F));
            g.ScaleTransform(scale,scale);
            float width=Width/scale,height=Height/scale;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            bool compact=width<200;
            float ringSize=compact?52:58,ringX=width-ringSize-12,ringY=7;
            using(var track=new Pen(WorkspaceColors.Rule,5))using(var progress=new Pen(accent,5))using(var border=new Pen(WorkspaceColors.Rule)){
                g.DrawRectangle(border,0.5F,0.5F,Math.Max(1,width-1),Math.Max(1,height-1));
                g.TranslateTransform(0,(height-100)/2);
                track.StartCap=track.EndCap=progress.StartCap=progress.EndCap=LineCap.Round;
                g.DrawArc(track,ringX,ringY,ringSize,ringSize,135,270);
                if(HasValue&&Fraction>0) {
                    float radius=ringSize/2;
                    float sweep=(float)(270*Fraction);
                    // A subpixel arc can fail in GDI+. At this size only its round cap is visible.
                    double lengthInPixels=sweep*(Math.PI/180)*radius*scale;
                    if(lengthInPixels<1) {
                        double startAngle=135*Math.PI/180;
                        float startX=ringX+radius+radius*(float)Math.Cos(startAngle);
                        float startY=ringY+radius+radius*(float)Math.Sin(startAngle);
                        using(var dot=new SolidBrush(accent))
                            g.FillEllipse(dot,startX-progress.Width/2,startY-progress.Width/2,progress.Width,progress.Width);
                    }else g.DrawArc(progress,ringX,ringY,ringSize,ringSize,135,sweep);
                }
            }
            using(var valueFont=new Font(Font.FontFamily,compact?16:18,FontStyle.Bold,GraphicsUnit.Pixel))using(var titleFont=new Font(Font.FontFamily,compact?12:14,FontStyle.Bold,GraphicsUnit.Pixel))using(var small=new Font(Font.FontFamily,compact?11:12,FontStyle.Regular,GraphicsUnit.Pixel))using(var valueBrush=new SolidBrush(accent))using(var textBrush=new SolidBrush(WorkspaceColors.Ink))using(var muted=new SolidBrush(WorkspaceColors.Muted))using(var center=new StringFormat {Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})using(var trim=new StringFormat {Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap}){
                double percent=Fraction*100;
                string value=!HasValue?"—":percent>0&&percent<0.1?"<0.1%":percent.ToString(percent>0&&percent<10?"0.0":"0")+"%";
                g.DrawString(value,valueFont,valueBrush,new RectangleF(ringX-2,ringY,ringSize+4,ringSize),center);
                float titleWidth=Math.Max(1,ringX-17),lineWidth=Math.Max(1,width-24);
                g.DrawString(Title,titleFont,textBrush,new RectangleF(12,9,titleWidth,20),trim);
                g.DrawString(Indicator,small,muted,new RectangleF(12,31,titleWidth,18),trim);
                g.DrawString(primary,small,textBrush,new RectangleF(12,61,lineWidth,18),trim);
                g.DrawString(secondary,small,muted,new RectangleF(12,79,lineWidth,18),trim);
            }
        }
    }
    internal sealed partial class MainForm {
        readonly MemoryGauge physicalGauge=new MemoryGauge("物理内存","使用率",WorkspaceColors.Accent);
        readonly MemoryGauge virtualGauge=new MemoryGauge("虚拟内存","提交率",Color.FromArgb(57,97,152));
        readonly MemoryGauge cacheGauge=new MemoryGauge("系统文件缓存","物理占比",Color.FromArgb(141,95,39));
    }
}
