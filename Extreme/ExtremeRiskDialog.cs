using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace MemoryCare.Extreme {
    internal sealed class ExtremeRiskDialog : MemoryCare.WorkspaceWindow {
        internal const string ConfirmText="已了解风险，打开极限模式";
        internal const string Body="执行极限模式可能产生以下影响：\r\n\r\n• 关闭应用：只尝试关闭计划中的可见应用，手动重开的程序保留。本次若允许强制结束，未保存内容可能丢失。\r\n\r\n• 影响部分功能：按你的选择临时停止可选服务后，相关软件功能可能暂时不可用。\r\n\r\n• 暂时隐藏桌面：若选择关闭资源管理器，桌面、任务栏和文件窗口可能暂时消失。\r\n\r\n• 恢复存在限制：退出时会尝试恢复系统设置、服务和桌面，但可能延迟或失败；已关闭的普通应用不会自动重开。\r\n\r\n系统保护和独立恢复机制不能保证任何情况下都无风险，极限模式也不保证提速或提高游戏帧率。\r\n\r\n本次确认只打开极限模式窗口，不会立即执行任何优化。";
        internal bool Approved {get;private set;}
        internal ExtremeRiskDialog(Func<Task> recover=null){
            SuspendLayout();Text="极限模式风险提示";AccessibleName=Text;Font=new Font("Microsoft YaHei UI",10F);BackColor=Color.White;ClientSize=new Size(650,535);MinimumSize=new Size(580,500);FormBorderStyle=FormBorderStyle.FixedDialog;MinimizeBox=MaximizeBox=false;ShowInTaskbar=false;StartPosition=FormStartPosition.CenterParent;AutoScaleMode=AutoScaleMode.None;
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(24),ColumnCount=1,RowCount=3};root.RowStyles.Add(new RowStyle(SizeType.Absolute,42));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,52));Controls.Add(root);
            root.Controls.Add(new Label {Text=Text,Font=new Font(Font.FontFamily,17,FontStyle.Bold),AutoSize=true,ForeColor=Color.FromArgb(30,48,71)},0,0);
            var body=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,BackColor=Color.White,TabStop=false,AccessibleName="极限模式风险说明",AccessibleDescription=Body};root.Controls.Add(body,0,1);
            foreach(string paragraph in Body.Split(new[]{"\r\n\r\n"},StringSplitOptions.None))body.Controls.Add(new Label {Text=paragraph,AutoSize=true,MaximumSize=new Size(570,0),Margin=new Padding(0,0,8,13),ForeColor=Color.FromArgb(51,65,85),Font=paragraph.StartsWith("本次确认",StringComparison.Ordinal)?new Font(Font,FontStyle.Bold):Font});
            body.Resize+=delegate {int width=Math.Max(260,body.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-12);foreach(Control line in body.Controls)if(line.MaximumSize.Width!=width)line.MaximumSize=new Size(width,0);};
            var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Padding=new Padding(0,10,0,0)};root.Controls.Add(actions,0,2);
            var confirm=new Button {Text=ConfirmText,AutoSize=true,Height=36,FlatStyle=FlatStyle.Flat,BackColor=Color.White,ForeColor=Color.FromArgb(37,99,235),TabIndex=1,AccessibleName=ConfirmText,Padding=new Padding(8,0,8,0)};
            var cancel=new Button {Text="取消",AutoSize=false,Width=90,Height=36,FlatStyle=FlatStyle.Flat,BackColor=Color.White,ForeColor=Color.FromArgb(51,65,85),TabIndex=0,DialogResult=DialogResult.Cancel};cancel.FlatAppearance.BorderColor=confirm.FlatAppearance.BorderColor=Color.FromArgb(203,213,225);confirm.Click+=delegate {Approved=true;Close();};cancel.Click+=delegate {Approved=false;Close();};actions.Controls.Add(confirm);actions.Controls.Add(cancel);
            if(recover!=null){var exit=new Button {Text="退出 / 重试恢复",AutoSize=true,Height=36,FlatStyle=FlatStyle.Flat,TabIndex=2};exit.Click+=async delegate {exit.Enabled=false;try{await recover();}finally{if(!exit.IsDisposed)exit.Enabled=true;}};actions.Controls.Add(exit);}
            AcceptButton=cancel;CancelButton=cancel;Shown+=delegate {cancel.Select();cancel.Focus();};FormClosing+=delegate {if(!Approved)DialogResult=DialogResult.Cancel;};MemoryCare.LayoutScale.Apply(this);ResumeLayout(true);
        }
    }
}
