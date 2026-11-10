using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using MemoryCare.Extreme;

namespace MemoryCare {
    internal sealed class ApplicationChoice {
        internal string Path,Name;
        internal static bool LocalExecutable(string path) {return !string.IsNullOrWhiteSpace(path)&&System.IO.Path.IsPathRooted(path)&&!path.StartsWith(@"\\")&&path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase);}
        internal static ApplicationChoice FromPath(string path) {
            path=System.IO.Path.GetFullPath(path);string name=System.IO.Path.GetFileNameWithoutExtension(path);
            try {string description=FileVersionInfo.GetVersionInfo(path).FileDescription;if(!string.IsNullOrWhiteSpace(description))name=description.Trim();}catch(Exception e){if(!(e is IOException||e is UnauthorizedAccessException||e is System.ComponentModel.Win32Exception||e is ArgumentException||e is System.Security.SecurityException))throw;}
            return new ApplicationChoice {Path=path,Name=name};
        }
        internal static ApplicationChoice[] FromProcesses(IEnumerable<ProcessRecord> processes,int session,string sid) {
            string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\')+"\\";
            return processes.Where(p=>p.Verified&&p.Pid!=Process.GetCurrentProcess().Id&&!p.ServiceHost&&p.Session==session&&string.Equals(p.Sid,sid,StringComparison.OrdinalIgnoreCase)&&LocalExecutable(p.Image)&&!p.Image.StartsWith(windows,StringComparison.OrdinalIgnoreCase)&&!ExtremePolicy.IsDefaultProtectedProcess(p.Name,p.Image))
                .GroupBy(p=>p.Image,StringComparer.OrdinalIgnoreCase).Select(g=>FromPath(g.Key)).OrderBy(p=>p.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
    }
    internal sealed class ApplicationIcons : IDisposable {
        internal readonly ImageList Images=new ImageList {ImageSize=new Size(48,48),ColorDepth=ColorDepth.Depth32Bit};
        readonly List<Bitmap> owned=new List<Bitmap>();bool disposed;
        void Add(string key,Bitmap bitmap){owned.Add(bitmap);Images.Images.Add(key,bitmap);}
        internal ApplicationIcons(){Add("application",SystemIcons.Application.ToBitmap());Add("service",SystemIcons.Information.ToBitmap());Add("protected",SystemIcons.Shield.ToBitmap());}
        internal string Key(string path) {
            string key=(path??"").ToUpperInvariant();if(Images.Images.ContainsKey(key))return key;
            if(!ApplicationChoice.LocalExecutable(path)||Images.Images.Count>=259)return "application";
            try {using(var icon=Icon.ExtractAssociatedIcon(path)){if(icon!=null){using(var bitmap=icon.ToBitmap())Add(key,new Bitmap(bitmap,new Size(48,48)));return key;}}}
            catch(Exception e){if(!(e is IOException||e is UnauthorizedAccessException||e is ArgumentException||e is System.ComponentModel.Win32Exception||e is System.Security.SecurityException))throw;}
            return "application";
        }
        public void Dispose(){if(disposed)return;disposed=true;Images.Dispose();foreach(var bitmap in owned)bitmap.Dispose();owned.Clear();}
    }
    internal sealed class ApplicationPicker : Form {
        readonly ListView applications=new ListView();
        readonly TextBox search=new TextBox();
        readonly Label summary=new Label();
        readonly Button add=new Button();
        readonly ApplicationIcons icons=new ApplicationIcons();
        readonly ApplicationChoice[] choices;
        readonly HashSet<string> checkedPaths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool rebuilding;
        string[] acceptedPaths;
        internal string[] SelectedPaths {get {return acceptedPaths??checkedPaths.Concat(applications.SelectedItems.Cast<ListViewItem>().Select(i=>((ApplicationChoice)i.Tag).Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();}}
        internal ApplicationPicker(IEnumerable<ApplicationChoice> source,IEnumerable<string> existing) {
            Text="选择保留的应用";Font=new Font("Microsoft YaHei UI",9F);Size=new Size(920,650);MinimumSize=new Size(740,500);StartPosition=FormStartPosition.CenterParent;BackColor=Color.White;ShowInTaskbar=false;
            var known=new HashSet<string>(existing,StringComparer.OrdinalIgnoreCase);
            choices=source.Where(c=>ApplicationChoice.LocalExecutable(c.Path)&&!known.Contains(c.Path)).GroupBy(c=>c.Path,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).OrderBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
            var root=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=1,RowCount=5};root.RowStyles.Add(new RowStyle(SizeType.Absolute,50));root.RowStyles.Add(new RowStyle(SizeType.Absolute,42));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,34));root.RowStyles.Add(new RowStyle(SizeType.Absolute,46));Controls.Add(root);
            root.Controls.Add(new Label {Text="勾选多个应用，再一次添加\r\n也支持 Ctrl / Shift 多选；默认保护的基础组件无需重复添加。",Dock=DockStyle.Fill,ForeColor=Color.FromArgb(50,62,80)},0,0);
            var bar=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3};bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,70));bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,150));root.Controls.Add(bar,0,1);
            bar.Controls.Add(new Label {Text="搜索应用",AutoSize=true,Padding=new Padding(0,7,0,0)},0,0);search.Dock=DockStyle.Fill;search.Margin=new Padding(0,2,12,2);search.AccessibleName="搜索可选应用";bar.Controls.Add(search,1,0);
            var selectAll=new Button {Text="全选当前结果",Dock=DockStyle.Fill};selectAll.Click+=delegate {rebuilding=true;foreach(ListViewItem item in applications.Items){item.Checked=true;checkedPaths.Add(((ApplicationChoice)item.Tag).Path);}rebuilding=false;UpdateCount();};bar.Controls.Add(selectAll,2,0);
            applications.Dock=DockStyle.Fill;applications.View=View.LargeIcon;applications.LargeImageList=icons.Images;applications.CheckBoxes=true;applications.MultiSelect=true;applications.HideSelection=false;applications.ShowItemToolTips=true;applications.LabelWrap=true;applications.BorderStyle=BorderStyle.FixedSingle;applications.AccessibleName="中等图标应用选择";root.Controls.Add(applications,0,2);
            applications.ItemChecked+=delegate(object sender,ItemCheckedEventArgs e){if(rebuilding)return;string path=((ApplicationChoice)e.Item.Tag).Path;if(e.Item.Checked)checkedPaths.Add(path);else checkedPaths.Remove(path);UpdateCount();};applications.SelectedIndexChanged+=delegate {if(!rebuilding)UpdateCount();};search.TextChanged+=delegate {Render();};
            summary.Dock=DockStyle.Fill;summary.Padding=new Padding(0,7,0,0);summary.ForeColor=Color.DimGray;root.Controls.Add(summary,0,3);
            var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};add.AutoSize=true;add.MinimumSize=new Size(160,34);add.BackColor=Color.FromArgb(0,103,192);add.ForeColor=Color.White;add.FlatStyle=FlatStyle.Flat;add.Click+=delegate {if(SelectedPaths.Length==0)return;acceptedPaths=SelectedPaths.ToArray();DialogResult=DialogResult.OK;Close();};actions.Controls.Add(add);
            var cancel=new Button {Text="取消",AutoSize=true,MinimumSize=new Size(90,34),DialogResult=DialogResult.Cancel};actions.Controls.Add(cancel);
            var clear=new Button {Text="清空选择",AutoSize=true,MinimumSize=new Size(110,34)};clear.Click+=delegate {checkedPaths.Clear();foreach(ListViewItem item in applications.Items){item.Selected=false;item.Checked=false;}UpdateCount();};actions.Controls.Add(clear);root.Controls.Add(actions,0,4);CancelButton=cancel;
            FormClosed+=delegate {icons.Dispose();};Render();
        }
        void Render() {
            rebuilding=true;applications.BeginUpdate();try{applications.Items.Clear();string query=search.Text.Trim();foreach(var choice in choices.Where(c=>query.Length==0||c.Name.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0||c.Path.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)){var item=new ListViewItem(choice.Name,icons.Key(choice.Path)){Tag=choice,ToolTipText=choice.Path,Checked=checkedPaths.Contains(choice.Path)};applications.Items.Add(item);}}finally{applications.EndUpdate();rebuilding=false;}UpdateCount();
        }
        void UpdateCount(){int count=SelectedPaths.Length;add.Text="添加选中的 "+count+" 项";add.Enabled=count>0;add.BackColor=count>0?Color.FromArgb(0,103,192):Color.FromArgb(225,230,236);add.ForeColor=count>0?Color.White:Color.DimGray;summary.Text=applications.Items.Count==0?"没有匹配的运行应用。可返回后用“浏览程序”批量选择本地 EXE。":"已选择 "+count+" 项 · 当前显示 "+applications.Items.Count+" / "+choices.Length+" 个应用 · 搜索不会清空已勾选项";}
        internal void RenderPreview(string path){Show();PerformLayout();Application.DoEvents();using(var bitmap=new Bitmap(Width,Height)){DrawToBitmap(bitmap,new Rectangle(0,0,Width,Height));bitmap.Save(path);}Close();}
    }
}
