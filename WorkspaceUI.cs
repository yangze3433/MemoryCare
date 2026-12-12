using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MemoryCare {
    internal static class WorkspaceColors {
        internal static readonly Color Canvas=Color.FromArgb(245,247,246),Ink=Color.FromArgb(26,46,44),Muted=Color.FromArgb(78,99,96);
        internal static readonly Color Accent=Color.FromArgb(0,103,91),Tint=Color.FromArgb(229,243,239),Rule=Color.FromArgb(211,222,217);
        internal static readonly Color Rail=Color.FromArgb(24,47,48),Selected=Color.FromArgb(43,73,73),RailText=Color.FromArgb(205,222,217);
    }
    internal class WorkspaceWindow : Form {
        internal const string ProductNameText = "MemoryCare";
        internal const string TestTitle = "测试模式 · MemoryCare";
        internal const string ExtremeTitle = "极限模式 · MemoryCare";

        const int CaptionColor = 35, TextColor = 36;
        const int DefaultColor = -1;
        const int SettingChanged = 0x001A, ThemeChanged = 0x031A;
        static readonly bool HasCaptionColors = Environment.OSVersion.Version >= new Version(10,0,22000);
        static readonly Icon ProductIcon = ReadIcon();

        [DllImport("dwmapi.dll", ExactSpelling=true)]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int color, int size);

        static Icon ReadIcon() {
            using (var input=typeof(WorkspaceWindow).Assembly.GetManifestResourceStream("MemoryCare.ico"))
                return new Icon(input, SystemInformation.IconSize);
        }

        internal WorkspaceWindow() {
            Icon=ProductIcon;
        }

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            ApplyCaptionColors();
        }

        protected override void WndProc(ref Message message) {
            base.WndProc(ref message);
            if (message.Msg==SettingChanged || message.Msg==ThemeChanged) ApplyCaptionColors();
        }

        void ApplyCaptionColors() {
            if (!HasCaptionColors) return;
            bool useSystem=SystemInformation.HighContrast;
            int background=useSystem ? DefaultColor : ColorTranslator.ToWin32(WorkspaceColors.Rail);
            int foreground=useSystem ? DefaultColor : ColorTranslator.ToWin32(Color.White);
            int result=DwmSetWindowAttribute(Handle, CaptionColor, ref background, sizeof(int));
            if (result==0) result=DwmSetWindowAttribute(Handle, TextColor, ref foreground, sizeof(int));
            if (result!=0) System.Diagnostics.Trace.WriteLine("MemoryCare caption HRESULT "+result.ToString("X8"));
        }
    }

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
            var g=e.Graphics;float scale=Height/48F;
            bool hover=ClientRectangle.Contains(PointToClient(MousePosition));
            g.Clear(Selected||hover?WorkspaceColors.Selected:WorkspaceColors.Rail);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(Selected)using(var marker=new SolidBrush(Color.FromArgb(115,215,186)))g.FillRectangle(marker,0,9*scale,3*scale,30*scale);
            using(var iconBrush=new SolidBrush(Selected?Color.FromArgb(155,233,208):WorkspaceColors.RailText))
            using(var pen=new Pen(iconBrush,1.7F*scale)){
                float x=17*scale,y=15*scale,s=17*scale;
                if(Index==0){g.DrawLines(pen,new[]{new PointF(x,y+8*scale),new PointF(x+s/2,y),new PointF(x+s,y+8*scale)});g.DrawRectangle(pen,x+3*scale,y+8*scale,11*scale,10*scale);}
                else if(Index==1){for(int i=0;i<3;i++){float yy=y+i*7*scale;g.DrawLine(pen,x,yy,x+s,yy);g.FillEllipse(iconBrush,x+(i%2==0?4:11)*scale,yy-2*scale,4*scale,4*scale);}}
                else if(Index==2)g.DrawPolygon(pen,new[]{new PointF(x,y+2*scale),new PointF(x+s/2,y),new PointF(x+s,y+2*scale),new PointF(x+s-2*scale,y+12*scale),new PointF(x+s/2,y+19*scale),new PointF(x+2*scale,y+12*scale)});
                else if(Index==3){g.DrawEllipse(pen,x,y,18*scale,18*scale);g.DrawLines(pen,new[]{new PointF(x+9*scale,y+4*scale),new PointF(x+9*scale,y+10*scale),new PointF(x+14*scale,y+10*scale)});}
                else {g.DrawRectangle(pen,x,y,17*scale,17*scale);g.DrawLine(pen,x,y+6*scale,x+s,y+6*scale);g.DrawLine(pen,x+6*scale,y+6*scale,x+6*scale,y+17*scale);}
            }
            TextRenderer.DrawText(g,Text,Font,new Rectangle((int)(45*scale),0,Math.Max(1,Width-(int)(48*scale)),Height),Selected?Color.White:WorkspaceColors.RailText,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if(Focused)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-4,-4),Color.White,WorkspaceColors.Rail);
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
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,182));root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Controls.Add(root);
            var side=new Panel {Dock=DockStyle.Fill,BackColor=WorkspaceColors.Rail,Margin=Padding.Empty,Padding=new Padding(12,0,12,12)};
            root.Controls.Add(side,0,0);
            var brand=new Label {Text=ProductNameText,Dock=DockStyle.Top,Height=82,Font=new Font("Segoe UI",14,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft,
                Padding=new Padding(6,0,0,0),AutoEllipsis=true,ForeColor=Color.White};
            var nav=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Padding=new Padding(0,4,0,0)};
            nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<workspaceNames.Length;i++){
                int index=i;var item=new WorkspaceNav(workspaceNames[i],i){Margin=new Padding(0,2,0,2)};
                item.Click+=delegate {NavigateWorkspace(index);};
                item.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Down||e.KeyCode==Keys.Up){int next=(index+(e.KeyCode==Keys.Down?1:workspaceNames.Length-1))%workspaceNames.Length;NavigateWorkspace(next);workspaceNav[next].Focus();e.Handled=true;}};
                workspaceNav[i]=item;nav.Controls.Add(item,0,i);
            }
            var badge=new Label {Text=Native.Admin?"管理员权限":"普通权限",Dock=DockStyle.Bottom,Height=36,Padding=new Padding(10,0,0,0),
                TextAlign=ContentAlignment.MiddleLeft,ForeColor=WorkspaceColors.RailText};
            side.Controls.Add(nav);side.Controls.Add(brand);side.Controls.Add(badge);
            var content=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(24,12,24,16),Margin=Padding.Empty,ColumnCount=1,RowCount=2};
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));content.RowStyles.Add(new RowStyle(SizeType.Absolute,62));content.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.Controls.Add(content,1,0);
            var header=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.LeftToRight,WrapContents=false,AutoSize=true,Margin=Padding.Empty};
            var heading=new TableLayoutPanel {Dock=DockStyle.Fill,Margin=Padding.Empty,ColumnCount=2,RowCount=1};
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));heading.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            workspaceTitle.Text="首页";workspaceTitle.Dock=DockStyle.Fill;workspaceTitle.Margin=Padding.Empty;workspaceTitle.TextAlign=ContentAlignment.MiddleLeft;
            workspaceTitle.Font=new Font(Font.FontFamily,19,FontStyle.Bold);workspaceTitle.ForeColor=WorkspaceColors.Ink;
            heading.Controls.Add(workspaceTitle,0,0);heading.Controls.Add(header,1,0);content.Controls.Add(heading,0,0);
            workspacePages.Dock=DockStyle.Fill;workspacePages.Margin=Padding.Empty;content.Controls.Add(workspacePages,0,1);foreach(string name in workspaceNames)workspacePages.TabPages.Add(new TabPage(name){BackColor=BackColor,Padding=Padding.Empty});
            TabPage manual=new TabPage("手动项目"),automatic=new TabPage("自动规则");optionsTabs.Dock=DockStyle.Fill;optionsTabs.Padding=new Point(14,7);optionsTabs.TabPages.AddRange(new[]{manual,automatic});workspacePages.TabPages[1].Controls.Add(optionsTabs);BuildSmart(manual);BuildAutomatic(automatic);
            TabPage running=new TabPage("程序列表"),allowed=new TabPage("允许与保护"),planned=new TabPage("保守计划");protectionTabs.Dock=DockStyle.Fill;protectionTabs.Padding=new Point(14,7);protectionTabs.TabPages.AddRange(new[]{running,allowed,planned});workspacePages.TabPages[2].Controls.Add(protectionTabs);BuildConservative(planned);BuildWorking(running);BuildAllowList(allowed);
            BuildSimple(workspacePages.TabPages[0]);BuildWorkspaceRecords(workspacePages.TabPages[3]);BuildAdvanced(workspacePages.TabPages[4]);
            workspacePages.SelectedIndexChanged+=delegate {for(int i=0;i<5;i++){workspaceNav[i].Selected=workspacePages.SelectedIndex==i;workspaceNav[i].AccessibleDescription=workspaceNav[i].Selected?"当前页面":"打开"+workspaceNames[i];workspaceNav[i].Invalidate();}workspaceTitle.Text=workspaceNames[Math.Max(0,workspacePages.SelectedIndex)];};NavigateWorkspace(0);workspaceNav[0].Selected=true;
            InitializeTestEntry(header);
#if EXTREME_PREVIEW
            InitializeExtremeEntry(header);
#endif
            var admin=Button("提升权限",delegate {
                try {
                    string installed=Installation.InstalledPath;
                    Installation.RequireProtected(installed);
                    if(preferencesReadError!=null||!SavePreferences())return;
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(installed,"--wait-for-exit "+Native.OwnPid){
                        WorkingDirectory=System.IO.Path.GetDirectoryName(installed),UseShellExecute=true,Verb="runas"});
                    Close();
                }catch(Exception error){Log("未重新打开："+error.Message);MessageBox.Show(this,error.Message,"无法提升权限");}
            });
            admin.Tag="admin";admin.Visible=!Native.Admin;actionButtons.Add(admin);header.Controls.Add(admin);
            foreach(var item in header.Controls.OfType<Button>()){
                item.Dock=DockStyle.None;item.AutoSize=false;item.MinimumSize=Size.Empty;item.Size=new Size(95,34);item.Margin=new Padding(6,14,0,0);
            }
#if EXTREME_PREVIEW
            extremeLaunch.BackColor=WorkspaceColors.Tint;extremeLaunch.ForeColor=WorkspaceColors.Accent;extremeLaunch.FlatAppearance.BorderColor=WorkspaceColors.Tint;
#endif
            ApplyWorkspaceStyle(workspacePages);Shown+=delegate {NavigateWorkspace(0);var area=Screen.FromControl(this).WorkingArea;if(Width>area.Width||Height>area.Height){Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));Location=new Point(Math.Max(area.Left,Left),Math.Max(area.Top,area.Top+(area.Height-Height)/2));}};
        }
        void ApplyWorkspaceStyle(Control parent){foreach(Control c in parent.Controls){if(c is TabPage)c.BackColor=c.Parent==workspacePages?WorkspaceColors.Canvas:Color.White;if(c is TextBox||c is ListView||c is ListBox)c.BackColor=Color.White;if(c is TabControl)((TabControl)c).Padding=new Point(12,7);ApplyWorkspaceStyle(c);}}
        void SaveWorkspaceLog(string path,bool all){System.IO.File.WriteAllText(path,all?journal.Text:effectExecution.Text,System.Text.Encoding.UTF8);}
        void BuildWorkspaceRecords(TabPage page){
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,44));page.Controls.Add(root);var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,60));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,40));root.Controls.Add(layout,0,0);var observe=new Panel {Dock=DockStyle.Fill,BackColor=Color.White,AutoScroll=true};layout.Controls.Add(observe,0,0);BuildEffects(observe);
            var logs=new TabControl {Dock=DockStyle.Fill};TabPage one=new TabPage("本次执行"),all=new TabPage("全部记录");logs.TabPages.AddRange(new[]{one,all});layout.Controls.Add(logs,1,0);effectExecution.Multiline=true;effectExecution.ReadOnly=true;effectExecution.ScrollBars=ScrollBars.Both;effectExecution.Dock=DockStyle.Fill;one.Controls.Add(effectExecution);
            journal.Multiline=true;journal.ReadOnly=true;journal.ScrollBars=ScrollBars.Both;journal.Dock=DockStyle.Fill;journal.BackColor=Color.White;all.Controls.Add(journal);
            var export=Button("导出记录",delegate {using(var dialog=new SaveFileDialog {Filter="文本文件|*.txt",FileName="MemoryCare-log.txt"})if(dialog.ShowDialog(this)==DialogResult.OK)try{SaveWorkspaceLog(dialog.FileName,logs.SelectedTab!=one);}catch(Exception error){MessageBox.Show(this,error.Message);}});export.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;root.Controls.Add(export,0,1);
            EventHandler updateExport=delegate {export.Enabled=logs.SelectedTab==all?journal.TextLength>0:effectExecution.TextLength>0;};
            logs.SelectedIndexChanged+=updateExport;effectExecution.TextChanged+=updateExport;journal.TextChanged+=updateExport;updateExport(null,EventArgs.Empty);
        }
    }
}
