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
        void UpdateDescription(){AccessibleDescription=Title+"："+(HasValue?(Fraction*100).ToString("0.0")+"%，":"未知，")+primary+"；"+secondary;}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var g=e.Graphics;float scale=Math.Max(0.5F,Height/100F);g.ScaleTransform(scale,scale);float width=Width/scale;
            g.SmoothingMode=SmoothingMode.AntiAlias;bool compact=width<280;float ringX=compact?8:12,ringY=compact?17:12,ringSize=compact?66:76,textX=compact?88:104;string mainText=primary,noteText=secondary;if(compact&&Title=="物理内存"){var parts=primary.Split(new[]{" / "},StringSplitOptions.None);if(parts.Length==2){mainText="已用 "+parts[0];noteText="总量 "+parts[1];}}
            using(var track=new Pen(Color.FromArgb(232,237,244),7))using(var progress=new Pen(accent,7))using(var border=new Pen(Color.FromArgb(228,233,240))){
                g.DrawRectangle(border,0.5F,0.5F,Math.Max(1,width-1),99);
                track.StartCap=track.EndCap=progress.StartCap=progress.EndCap=LineCap.Round;
                g.DrawArc(track,ringX,ringY,ringSize,ringSize,135,270);if(HasValue&&Fraction>0)g.DrawArc(progress,ringX,ringY,ringSize,ringSize,135,(float)(270*Fraction));
            }
            using(var valueFont=new Font(Font.FontFamily,compact?19:22,FontStyle.Bold,GraphicsUnit.Pixel))using(var titleFont=new Font(Font.FontFamily,compact?13:14,FontStyle.Bold,GraphicsUnit.Pixel))using(var small=new Font(Font.FontFamily,compact?11:12,FontStyle.Regular,GraphicsUnit.Pixel))using(var valueBrush=new SolidBrush(accent))using(var textBrush=new SolidBrush(Color.FromArgb(30,48,71)))using(var muted=new SolidBrush(Color.FromArgb(103,116,134)))using(var center=new StringFormat {Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})using(var trim=new StringFormat {Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap}){
                string value=HasValue?(Fraction*100).ToString(Fraction>0&&Fraction<0.1?"0.0":"0")+"%":"—";
                g.DrawString(value,valueFont,valueBrush,new RectangleF(ringX,31,ringSize,31),center);g.DrawString(Indicator,small,muted,new RectangleF(ringX-2,59,ringSize+4,18),center);
                float available=Math.Max(1,width-textX-6);g.DrawString(Title,titleFont,textBrush,new RectangleF(textX,12,available,23),trim);g.DrawString(mainText,small,textBrush,new RectangleF(textX,40,available,22),trim);g.DrawString(noteText,small,muted,new RectangleF(textX,65,available,22),trim);
            }
        }
    }
    internal sealed partial class MainForm {
        readonly MemoryGauge physicalGauge=new MemoryGauge("物理内存","已用",Color.FromArgb(37,99,235));
        readonly MemoryGauge virtualGauge=new MemoryGauge("虚拟内存","已提交",Color.FromArgb(13,148,136));
        readonly MemoryGauge cacheGauge=new MemoryGauge("系统文件缓存","物理占比",Color.FromArgb(100,116,139));
    }
}
