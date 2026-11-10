using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MemoryCare {
    internal static class LayoutScale {
        internal static void Apply(Form form){
            float factor;using(var graphics=form.CreateGraphics())factor=graphics.DpiX/96F;
            ApplyFactor(form,factor);
        }
        internal static void ApplyFactor(Form form,float factor){
            if(Math.Abs(factor-1F)<0.01F)return;
            var rows=new System.Collections.Generic.List<Tuple<TableLayoutPanel,int,float>>();
            var columns=new System.Collections.Generic.List<Tuple<TableLayoutPanel,int,float>>();
            var selectors=new System.Collections.Generic.List<Tuple<ComboBox,int>>();
            Action<Control> remember=null;remember=parent=>{var combo=parent as ComboBox;if(combo!=null&&combo.Width>0&&combo.Dock!=DockStyle.Fill)selectors.Add(Tuple.Create(combo,combo.Width));var table=parent as TableLayoutPanel;if(table!=null){for(int i=0;i<table.RowStyles.Count;i++)if(table.RowStyles[i].SizeType==SizeType.Absolute)rows.Add(Tuple.Create(table,i,table.RowStyles[i].Height));for(int i=0;i<table.ColumnStyles.Count;i++)if(table.ColumnStyles[i].SizeType==SizeType.Absolute)columns.Add(Tuple.Create(table,i,table.ColumnStyles[i].Width));}foreach(Control child in parent.Controls)remember(child);};remember(form);
            form.Scale(new SizeF(factor,factor));
            foreach(var row in rows)row.Item1.RowStyles[row.Item2].Height=row.Item3*factor;
            foreach(var column in columns)column.Item1.ColumnStyles[column.Item2].Width=column.Item3*factor;
            foreach(var selector in selectors){int width=(int)Math.Ceiling(selector.Item2*factor);selector.Item1.MinimumSize=new Size(Math.Max(selector.Item1.MinimumSize.Width,width),selector.Item1.MinimumSize.Height);selector.Item1.Width=width;}
        }
    }
    internal sealed class WorkspaceDeck : TabControl {
        internal WorkspaceDeck(){Appearance=TabAppearance.FlatButtons;ItemSize=new Size(1,1);SizeMode=TabSizeMode.Fixed;Multiline=true;Padding=Point.Empty;TabStop=false;}
        protected override void WndProc(ref Message m){if(m.Msg==0x1328&&!DesignMode){m.Result=new IntPtr(1);return;}base.WndProc(ref m);}
    }
    internal sealed class WorkspaceNav : Button {
        internal bool Selected;
        internal readonly int Index;
        internal WorkspaceNav(string name,int index){Text=name;Index=index;AccessibleName=name;AccessibleRole=AccessibleRole.PageTab;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;AutoSize=false;Height=48;Dock=DockStyle.Top;Cursor=Cursors.Hand;UseVisualStyleBackColor=false;TabIndex=index;SetStyle(ControlStyles.ResizeRedraw,true);}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.Clear(Selected?Color.FromArgb(232,240,252):Color.White);g.SmoothingMode=SmoothingMode.AntiAlias;float scale=Height/48F;
            using(var pen=new Pen(Selected?Color.FromArgb(37,99,235):Color.FromArgb(100,116,139),1.7F*scale)){
                float x=17*scale,y=15*scale,s=17*scale;
                if(Index==0){g.DrawLines(pen,new[]{new PointF(x,y+8*scale),new PointF(x+s/2,y),new PointF(x+s,y+8*scale)});g.DrawRectangle(pen,x+3*scale,y+8*scale,11*scale,10*scale);}
                else if(Index==1){for(int i=0;i<3;i++){float yy=y+i*7*scale;g.DrawLine(pen,x,yy,x+s,yy);g.FillEllipse(Selected?Brushes.RoyalBlue:Brushes.SlateGray,x+(i%2==0?4:11)*scale,yy-2*scale,4*scale,4*scale);}}
                else if(Index==2)g.DrawPolygon(pen,new[]{new PointF(x,y+2*scale),new PointF(x+s/2,y),new PointF(x+s,y+2*scale),new PointF(x+s-2*scale,y+12*scale),new PointF(x+s/2,y+19*scale),new PointF(x+2*scale,y+12*scale)});
                else if(Index==3){g.DrawEllipse(pen,x,y,18*scale,18*scale);g.DrawLines(pen,new[]{new PointF(x+9*scale,y+4*scale),new PointF(x+9*scale,y+10*scale),new PointF(x+14*scale,y+10*scale)});}
                else {g.DrawRectangle(pen,x,y,17*scale,17*scale);g.DrawLine(pen,x,y+6*scale,x+s,y+6*scale);g.DrawLine(pen,x+6*scale,y+6*scale,x+6*scale,y+17*scale);}
            }
            TextRenderer.DrawText(g,Text,Font,new Rectangle((int)(45*scale),0,Math.Max(1,Width-(int)(48*scale)),Height),Selected?Color.FromArgb(29,78,216):Color.FromArgb(51,65,85),TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if(Focused)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4));
        }
    }
    internal sealed partial class MainForm {
        readonly TabControl workspacePages=new WorkspaceDeck();
        readonly TabControl optionsTabs=new TabControl(),protectionTabs=new TabControl();
        readonly WorkspaceNav[] workspaceNav=new WorkspaceNav[5];
        readonly Label workspaceTitle=new Label(),homeAutoState=new Label();
        readonly TextBox effectExecution=new TextBox();
        readonly string[] workspaceNames={"首页","清理选项","程序保护","清理记录","高级功能"};
        void NavigateWorkspace(int index){if(index<0||index>=workspacePages.TabPages.Count)return;workspacePages.SelectedIndex=index;}
        void InitializeWorkspace(){
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(16),ColumnCount=3,RowCount=1};root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,166));root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,16));root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Controls.Add(root);
            var side=new Panel {Dock=DockStyle.Fill,BackColor=Color.White,Padding=new Padding(8)};root.Controls.Add(side,0,0);
            var brand=new Panel {Dock=DockStyle.Top,Height=82,Padding=new Padding(8,12,0,0)};brand.Controls.Add(new Label {Text="MemoryCare 2.0",Dock=DockStyle.Bottom,Height=26,Font=new Font(Font.FontFamily,8.5F),ForeColor=Color.FromArgb(100,116,139)});brand.Controls.Add(new Label {Text="内存清理",Dock=DockStyle.Top,Height=34,Font=new Font(Font.FontFamily,14,FontStyle.Bold),ForeColor=Color.FromArgb(30,48,71)});
            var nav=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Padding=new Padding(0,8,0,0)};
            for(int i=0;i<5;i++){int index=i;workspaceNav[i]=new WorkspaceNav(workspaceNames[i],i){Margin=new Padding(0,3,0,3)};workspaceNav[i].Click+=delegate {NavigateWorkspace(index);};workspaceNav[i].KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Down||e.KeyCode==Keys.Up){int next=(index+(e.KeyCode==Keys.Down?1:4))%5;NavigateWorkspace(next);workspaceNav[next].Focus();e.Handled=true;}};nav.Controls.Add(workspaceNav[i],0,i);}
            var badge=new Label {Text=Native.Admin?"● 管理员权限":"● 普通权限",Dock=DockStyle.Bottom,Height=38,Padding=new Padding(8,10,0,0),ForeColor=Color.FromArgb(71,85,105)};side.Controls.Add(nav);side.Controls.Add(brand);side.Controls.Add(badge);
            var content=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=4};content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));content.RowStyles.Add(new RowStyle(SizeType.Absolute,58));content.RowStyles.Add(new RowStyle(SizeType.Absolute,148));content.RowStyles.Add(new RowStyle(SizeType.Percent,100));content.RowStyles.Add(new RowStyle(SizeType.Absolute,28));root.Controls.Add(content,2,0);
            var header=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2};header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120));workspaceTitle.Text="首页";workspaceTitle.Dock=DockStyle.Fill;workspaceTitle.Font=new Font(Font.FontFamily,18,FontStyle.Bold);workspaceTitle.ForeColor=Color.FromArgb(25,48,78);header.Controls.Add(workspaceTitle,0,0);
            var admin=Button("提升权限",delegate {try{if(!SavePreferences())return;System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath,"--wait-for-exit "+Native.OwnPid){UseShellExecute=true,Verb="runas"});Close();}catch(Exception error){Log("未重新打开："+error.Message);}});admin.Tag="admin";admin.Visible=!Native.Admin;actionButtons.Add(admin);header.Controls.Add(admin,1,0);content.Controls.Add(header,0,0);
            var stats=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=3,Margin=Padding.Empty};for(int i=0;i<3;i++)stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,33.33F));stats.RowStyles.Add(new RowStyle(SizeType.Percent,100));stats.RowStyles.Add(new RowStyle(SizeType.Absolute,20));stats.RowStyles.Add(new RowStyle(SizeType.Absolute,20));physicalGauge.Dock=virtualGauge.Dock=cacheGauge.Dock=DockStyle.Fill;stats.Controls.Add(physicalGauge,0,0);stats.Controls.Add(virtualGauge,1,0);stats.Controls.Add(cacheGauge,2,0);details.Dock=health.Dock=DockStyle.Fill;details.Padding=health.Padding=new Padding(4,1,0,0);details.ForeColor=health.ForeColor=Color.FromArgb(100,116,139);stats.Controls.Add(details,0,1);stats.SetColumnSpan(details,3);stats.Controls.Add(health,0,2);stats.SetColumnSpan(health,3);content.Controls.Add(stats,0,1);
            workspacePages.Dock=DockStyle.Fill;workspacePages.Margin=Padding.Empty;content.Controls.Add(workspacePages,0,2);foreach(string name in workspaceNames)workspacePages.TabPages.Add(new TabPage(name){BackColor=BackColor,Padding=Padding.Empty});
            TabPage manual=new TabPage("手动项目"),automatic=new TabPage("自动规则");optionsTabs.Dock=DockStyle.Fill;optionsTabs.Padding=new Point(14,7);optionsTabs.TabPages.AddRange(new[]{manual,automatic});workspacePages.TabPages[1].Controls.Add(optionsTabs);BuildSmart(manual);BuildAutomatic(automatic);
            TabPage running=new TabPage("程序列表"),allowed=new TabPage("允许与保护"),planned=new TabPage("保守计划");protectionTabs.Dock=DockStyle.Fill;protectionTabs.Padding=new Point(14,7);protectionTabs.TabPages.AddRange(new[]{running,allowed,planned});workspacePages.TabPages[2].Controls.Add(protectionTabs);BuildConservative(planned);BuildWorking(running);BuildAllowList(allowed);
            BuildSimple(workspacePages.TabPages[0],workspacePages,workspacePages.TabPages[1]);BuildWorkspaceRecords(workspacePages.TabPages[3]);BuildAdvanced(workspacePages.TabPages[4]);
            workspacePages.SelectedIndexChanged+=delegate {for(int i=0;i<5;i++){workspaceNav[i].Selected=workspacePages.SelectedIndex==i;workspaceNav[i].AccessibleDescription=workspaceNav[i].Selected?"当前页面":"打开"+workspaceNames[i];workspaceNav[i].Invalidate();}workspaceTitle.Text=workspaceNames[Math.Max(0,workspacePages.SelectedIndex)];};NavigateWorkspace(0);workspaceNav[0].Selected=true;
#if EXTREME_PREVIEW
            InitializeExtremeEntry(header,admin);
#endif
            InitializeTestEntry(header,admin);header.ColumnStyles.Clear();header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,112));
#if EXTREME_PREVIEW
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,112));extremeLaunch.BackColor=Color.White;extremeLaunch.ForeColor=Color.FromArgb(51,65,85);
#endif
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,Native.Admin?0:120));admin.Visible=!Native.Admin;
            content.Controls.Add(new Label {Text="保护前台与忙碌任务 · 内存变化包含系统和其他应用活动",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Color.FromArgb(100,116,139)},0,3);
            ApplyWorkspaceStyle(workspacePages);Shown+=delegate {NavigateWorkspace(0);var area=Screen.FromControl(this).WorkingArea;if(Width>area.Width||Height>area.Height){Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));Location=new Point(Math.Max(area.Left,Left),Math.Max(area.Top,area.Top+(area.Height-Height)/2));}};
        }
        void ApplyWorkspaceStyle(Control parent){foreach(Control c in parent.Controls){if(c is TabPage)c.BackColor=Color.FromArgb(246,248,251);if(c is TextBox||c is ListView||c is ListBox)c.BackColor=Color.White;if(c is TabControl)((TabControl)c).Padding=new Point(12,7);ApplyWorkspaceStyle(c);}}
        void SaveWorkspaceLog(string path,bool all){System.IO.File.WriteAllText(path,all?journal.Text:effectExecution.Text,System.Text.Encoding.UTF8);}
        void BuildWorkspaceRecords(TabPage page){
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,44));page.Controls.Add(root);var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,60));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,40));root.Controls.Add(layout,0,0);var observe=new Panel {Dock=DockStyle.Fill,BackColor=Color.White,AutoScroll=true};layout.Controls.Add(observe,0,0);BuildEffects(observe);
            var logs=new TabControl {Dock=DockStyle.Fill};TabPage one=new TabPage("本次执行"),all=new TabPage("全部记录");logs.TabPages.AddRange(new[]{one,all});layout.Controls.Add(logs,1,0);effectExecution.Multiline=true;effectExecution.ReadOnly=true;effectExecution.ScrollBars=ScrollBars.Both;effectExecution.Dock=DockStyle.Fill;effectExecution.Text="选择左侧清理记录，可查看对应的执行过程。";one.Controls.Add(effectExecution);
            journal.Multiline=true;journal.ReadOnly=true;journal.ScrollBars=ScrollBars.Both;journal.Dock=DockStyle.Fill;journal.BackColor=Color.White;all.Controls.Add(journal);
            var export=Button("导出记录",delegate {using(var dialog=new SaveFileDialog {Filter="文本文件|*.txt",FileName="MemoryCare-log.txt"})if(dialog.ShowDialog(this)==DialogResult.OK)try{SaveWorkspaceLog(dialog.FileName,logs.SelectedTab!=one);}catch(Exception error){MessageBox.Show(this,error.Message);}});export.Dock=DockStyle.Bottom;export.Height=36;root.Controls.Add(export,0,1);
        }
    }
}
