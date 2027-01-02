using System.Diagnostics;
using System.Runtime.InteropServices;
using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class SystemToolsForm : Form
{
    private readonly AppSettings _settings;
    private readonly Func<HardwareSnapshot> _snapshot;
    private readonly Action<string,string,bool> _notify;
    private readonly PowerScheduleState _plan=new();
    private readonly System.Windows.Forms.Timer _timer=new(){Interval=1000};
    private readonly NumericUpDown _minutes=new(){Minimum=1,Maximum=1440,Value=30,Width=85};
    private bool _powerRequestInProgress, _processActionInProgress;
    private readonly CheckBox _atTime=new(){AutoSize=true};
    private readonly NumericUpDown _hour=new(){Minimum=0,Maximum=23,Width=58,Enabled=false};
    private readonly NumericUpDown _minute=new(){Minimum=0,Maximum=59,Width=58,Enabled=false};
    private readonly ComboBox _action=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=160};
    private readonly Label _status=new(){AutoSize=false,Height=52,Dock=DockStyle.Top};
    private readonly Button _start=new(),_cancel=new();
    private readonly DataGridView _processGrid=new(){Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill};
    private readonly TextBox _advice=new(){Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,WordWrap=true};
    private readonly TabControl _tabs=new(){Dock=DockStyle.Fill};
    private bool Vi=>_settings.IsVietnamese;
    private bool _lastVi;
    private string _adviceProfile="general";
    private readonly Dictionary<string,(string Vi,string En)> _labels=new(StringComparer.Ordinal);
    private string T(string vi,string en){_labels[vi]=(vi,en);_labels[en]=(vi,en);return Vi?vi:en;}
    internal void RefreshLanguage()
    {
        if(_lastVi==Vi)return;
        _lastVi=Vi;
        SuspendLayout();
        void Visit(Control root){if(_labels.TryGetValue(root.Text,out var pair))root.Text=Vi?pair.Vi:pair.En;foreach(Control child in root.Controls)Visit(child);}
        Visit(this);
        int action=Math.Max(0,_action.SelectedIndex);
        _action.Items.Clear();_action.Items.AddRange(Vi?new[]{"Tắt máy","Khởi động lại"}:new[]{"Shut down","Restart"});_action.SelectedIndex=action;
        var headers=Vi?new[]{"Ứng dụng / PID","CPU","RAM","Loại"}:new[]{"App / PID","CPU","RAM","Type"};
        for(int i=0;i<_processGrid.Columns.Count;i++)_processGrid.Columns[i].HeaderText=headers[i];
        foreach(DataGridViewRow row in _processGrid.Rows)if(row.Tag is TopProcessInfo item)row.Cells[3].Value=item.HasWindow?(Vi?"Có cửa sổ":"Window"):(Vi?"Không có cửa sổ":"No window");
        RefreshAdvice(_adviceProfile);UpdatePlanText();ActionRowLayout.RefreshTree(this);_tabs.Invalidate();ResumeLayout(true);
    }

    internal SystemToolsForm(AppSettings settings,Func<HardwareSnapshot> snapshot,Action<string,string,bool> notify)
    {
        _settings=settings;_snapshot=snapshot;_notify=notify;_lastVi=Vi;
        Text=T("Nguồn điện và kiểm tra máy","Power and system tools");Icon=ThemePalette.LoadAppIcon();
        StartPosition=FormStartPosition.CenterScreen;Size=new Size(690,480);MinimumSize=new Size(560,410);
        BackColor=ThemePalette.BgWindow;ForeColor=ThemePalette.TextPrimary;Font=new Font("Segoe UI",9.5f);
        Tag="window";
        _tabs.DrawMode=TabDrawMode.OwnerDrawFixed;_tabs.ItemSize=new Size(170,32);_tabs.SizeMode=TabSizeMode.Fixed;
        _tabs.DrawItem+=(_,args)=>
        {
            bool selected=args.Index==_tabs.SelectedIndex;
            using var fill=new SolidBrush(selected?ThemePalette.BgCardHover:ThemePalette.BgSidebar);
            args.Graphics.FillRectangle(fill,args.Bounds);
            TextRenderer.DrawText(args.Graphics,_tabs.TabPages[args.Index].Text,Font,args.Bounds,
                selected?ThemePalette.AccentCyan:ThemePalette.TextPrimary,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if(selected){using var pen=new Pen(ThemePalette.AccentCyan,2);args.Graphics.DrawLine(pen,args.Bounds.Left+5,args.Bounds.Bottom-2,args.Bounds.Right-5,args.Bounds.Bottom-2);}
        };
        Controls.Add(_tabs);
        BuildPower();BuildProcesses();BuildAdvice();
        RoundedChrome.AttachTree(this);ApplyThemeColors();
        _timer.Tick+=(_,_)=>TickPlan();_timer.Start();
        FormClosing+=(_,e)=> { if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();} };
        Disposed+=(_,_)=>{_plan.Cancel();_timer.Stop();_timer.Dispose();};
        UpdatePlanText();
    }

    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    internal void ApplyThemeColors(){ThemePalette.RefreshControlTree(this,true);_tabs.Invalidate();if(IsHandleCreated)Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    internal void OpenTools(int tab,int minutes=0)
    {
        if(!_plan.Action.HasValue && minutes is >=1 and <=1440) _minutes.Value=minutes;
        _tabs.SelectedIndex=Math.Clamp(tab,0,_tabs.TabPages.Count-1);
        RefreshLanguage();
        if(tab==1) RefreshProcesses(); if(tab==2) RefreshAdvice(_adviceProfile);
        UpdatePlanText();Show(); if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        BringToFront();Activate();
    }

    private Button Btn(string title,Action onClick,bool primary=false)
    {
        var b=new Button{Text=title,AutoSize=true,Height=30,Margin=new Padding(0,3,8,3)};
        if(primary)ThemePalette.StylePrimaryButton(b);else ThemePalette.StyleNeutralButton(b);
        b.Click+=(_,_)=>onClick();return b;
    }
    private TabPage Page(string title)
    {
        var page=new TabPage(title){BackColor=ThemePalette.BgCard,ForeColor=ThemePalette.TextPrimary,Padding=new Padding(12),Tag="card"};
        _tabs.TabPages.Add(page);return page;
    }
    private FlowLayoutPanel Flow()=>new(){Dock=DockStyle.Top,AutoSize=true,WrapContents=true,BackColor=ThemePalette.BgCard,Tag="card",Padding=new Padding(0,4,0,4)};
    private void BuildPower()
    {
        var page=Page(T("Nguồn điện · Hẹn giờ","Power · Timer"));
        var intro=new Label{Text=T("Hẹn giờ chỉ chạy trong phiên SysPulse. Đóng hộp thoại chỉ ẩn; thoát SysPulse hoặc lỡ thời điểm khi máy ngủ sẽ hủy lịch. Không buộc đóng ứng dụng.","Timer runs in this SysPulse session. Closing this dialog hides it; app exit or a missed timer during sleep cancels it. No forced app closure."),Dock=DockStyle.Top,Height=67};
        _action.Items.AddRange(Vi?new[]{"Tắt máy","Khởi động lại"}:new[]{"Shut down","Restart"});_action.SelectedIndex=0;
        var timing=Flow();timing.Controls.Add(_action);timing.Controls.Add(new Label{Text=T("Sau","After"),AutoSize=true,Margin=new Padding(0,8,3,0)});timing.Controls.Add(_minutes);
        timing.Controls.Add(new Label{Text=T("phút","minutes"),AutoSize=true,Margin=new Padding(0,8,8,0)});
        _atTime.Text=T("Theo giờ","At time");_atTime.CheckedChanged+=(_,_)=>UpdatePlanText();
        var suggested=DateTime.Now.AddHours(1);_hour.Value=suggested.Hour;_minute.Value=suggested.Minute;
        timing.Controls.Add(_atTime);timing.Controls.Add(_hour);timing.Controls.Add(new Label{Text=":",AutoSize=true,Margin=new Padding(0,6,0,0)});timing.Controls.Add(_minute);
        var scheduleActions=Flow();
        _start.Text=T("Đặt hẹn giờ","Schedule");_start.AutoSize=true;_start.Height=30;ThemePalette.StylePrimaryButton(_start);_start.Click+=(_,_)=>Schedule();
        _cancel.Text=T("Hủy lịch","Cancel timer");_cancel.AutoSize=true;_cancel.Height=30;ThemePalette.StyleNeutralButton(_cancel);_cancel.Click+=(_,_)=>{_plan.Cancel();UpdatePlanText();};
        scheduleActions.Controls.AddRange(new Control[]{_start,_cancel});ActionRowLayout.Apply(scheduleActions,30);
        var immediate=Flow();
        immediate.Controls.Add(Btn(T("Tắt máy ngay","Shut down now"),()=>ConfirmImmediate(LocalPowerAction.Shutdown)));
        immediate.Controls.Add(Btn(T("Khởi động lại ngay","Restart now"),()=>ConfirmImmediate(LocalPowerAction.Restart)));
        immediate.Controls.Add(Btn(T("Ngủ","Sleep"),()=>ConfirmImmediate(LocalPowerAction.Sleep)));
        immediate.Controls.Add(Btn(T("Khóa màn hình","Lock"),()=>ConfirmImmediate(LocalPowerAction.Lock)));ActionRowLayout.Apply(immediate,30);
        ActionRowLayout.Apply(timing,30);page.Controls.Add(immediate);page.Controls.Add(_status);page.Controls.Add(scheduleActions);page.Controls.Add(timing);page.Controls.Add(intro);
        page.Controls.Add(new Label{Text=T("Không thể tự bật nguồn máy đã tắt hẳn; cần hỗ trợ đánh thức từ phần cứng/thiết bị khác.","A powered-off PC cannot start itself through this app; supported hardware/external wake is required."),Dock=DockStyle.Bottom,Height=46});
    }

    private string ActionLabel(LocalPowerAction action)=>action switch{
        LocalPowerAction.Shutdown=>Vi?"Tắt máy":"Shut down", LocalPowerAction.Restart=>Vi?"Khởi động lại":"Restart",
        LocalPowerAction.Sleep=>Vi?"Ngủ":"Sleep",_=>Vi?"Khóa màn hình":"Lock"};
    private bool Confirm(string text)=>MessageBox.Show(this,text,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    private void Schedule()
    {
        if(_plan.Action.HasValue)return;
        var a=_action.SelectedIndex==0?LocalPowerAction.Shutdown:LocalPowerAction.Restart;
        if(_powerRequestInProgress)return;
        int mins=(int)_minutes.Value;
        if(_atTime.Checked)
        {
            var local=DateTime.Today.AddHours((int)_hour.Value).AddMinutes((int)_minute.Value);
            if(local<=DateTime.Now.AddMinutes(1))local=local.AddDays(1);
            if(TimeZoneInfo.Local.IsInvalidTime(local)||TimeZoneInfo.Local.IsAmbiguousTime(local)){MessageBox.Show(this,Vi?"Giờ địa phương không xác định. Hãy hẹn theo số phút.":"Local time is ambiguous or invalid. Schedule by minutes instead.");return;}
            var due=new DateTimeOffset(local);
            if(!Confirm(Vi?$"{ActionLabel(a)} lúc {due:HH:mm dd/MM}? Hãy lưu công việc; không buộc đóng phần mềm.":$"{ActionLabel(a)} at {due:HH:mm yyyy-MM-dd}? Save work; no forced closure."))return;
            if(!_plan.TryScheduleAt(a,due,DateTimeOffset.Now))MessageBox.Show(this,Vi?"Thời điểm phải cách hiện tại 1 phút đến 24 giờ.":"Time must be 1 minute to 24 hours from now.");
        }
        else
        {
            if(!Confirm(Vi?$"{ActionLabel(a)} sau {mins} phút? Hãy lưu công việc. SysPulse sẽ gửi yêu cầu tắt/khởi động lại bình thường, không buộc đóng phần mềm.":$"{ActionLabel(a)} in {mins} minutes? Save work. A graceful Windows request will be sent; no forced closure."))return;
            _plan.TrySchedule(a,mins,DateTimeOffset.UtcNow);
        }
        UpdatePlanText();
    }
    private void UpdatePlanText()
    {
        bool active=_plan.Action.HasValue&&_plan.DueUtc.HasValue;
        _start.Enabled=!active&&!_powerRequestInProgress;_cancel.Enabled=active;_minutes.Enabled=!active&&!_atTime.Checked;_action.Enabled=!active;_atTime.Enabled=!active;_hour.Enabled=_minute.Enabled=!active&&_atTime.Checked;
        _status.Text=active?$"{ActionLabel(_plan.Action!.Value)} • {_plan.DueUtc!.Value.ToLocalTime().ToString(Vi?"HH:mm dd/MM":"HH:mm yyyy-MM-dd")} • {TimeSpan.FromSeconds(Math.Max(0,(_plan.DueUtc.Value-DateTimeOffset.UtcNow).TotalSeconds)):hh\\:mm\\:ss}"
            :Vi?"Không có lịch đang chạy.":"No active timer.";
    }
    private void TickPlan()
    {
        if(IsDisposed)return;
        var tick=_plan.Tick(DateTimeOffset.UtcNow);
        if(tick.Kind==PowerTickKind.Warning)
            _notify("SysPulse",Vi?$"{ActionLabel(tick.Action!.Value)} trong {(int)Math.Ceiling(tick.Remaining.TotalSeconds)} giây. Mở Nguồn điện để hủy.":$"{ActionLabel(tick.Action!.Value)} in {(int)Math.Ceiling(tick.Remaining.TotalSeconds)} seconds. Open Power to cancel.",true);
        if(tick.Kind==PowerTickKind.Interrupted)
            _notify("SysPulse",Vi?"Đã hủy hẹn giờ vì đồng hồ thay đổi, ứng dụng gián đoạn hoặc máy ngủ.":"Timer cancelled after a clock change, sleep or interrupted check.",true);
        if(tick.Kind==PowerTickKind.Due && tick.Action.HasValue) _=RequestPowerAsync(tick.Action.Value);
        if(Visible)UpdatePlanText();
    }
    private void ConfirmImmediate(LocalPowerAction a)
    {
        if(_plan.Action.HasValue){MessageBox.Show(this,Vi?"Hãy hủy lịch đang chạy trước.":"Cancel the active schedule first.");return;}
        if(Confirm(Vi?$"{ActionLabel(a)} ngay? Hãy lưu công việc. Không buộc đóng ứng dụng.":$"{ActionLabel(a)} now? Save work. No forced closure."))_=RequestPowerAsync(a);
    }
    [DllImport("user32.dll",SetLastError=true)] private static extern bool LockWorkStation();
    private async Task RequestPowerAsync(LocalPowerAction action)
    {
        if(_powerRequestInProgress)return;_powerRequestInProgress=true;
        bool ok=false;string error="";
        try{
            if(action==LocalPowerAction.Lock)ok=LockWorkStation();
            else if(action==LocalPowerAction.Sleep)ok=Application.SetSuspendState(PowerState.Suspend,false,false);
            else{
                var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"shutdown.exe")){UseShellExecute=false,CreateNoWindow=true};
                foreach(var arg in PowerScheduleState.GracefulShutdownArgs(action))psi.ArgumentList.Add(arg);
                using var proc=Process.Start(psi);
                if(proc!=null){using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(10));await proc.WaitForExitAsync(cts.Token);ok=proc.ExitCode==0;error=(Vi?"Mã thoát: ":"Exit code: ")+proc.ExitCode.ToString();}
            }
        }catch(Exception ex){error=FormattingHelper.OperationErrorLabel(ex,Vi);}
        _powerRequestInProgress=false;
        if(!IsDisposed)UpdatePlanText();
        if(!IsDisposed)_notify("SysPulse",ok?(Vi?"Đã gửi yêu cầu nguồn điện cho Windows; có thể bị ứng dụng chưa lưu chặn.":"Windows power request sent; unsaved apps may block it."):(Vi?"Windows chưa xác nhận yêu cầu. ":"Windows did not confirm request. ")+error,!ok);
    }

    private void BuildProcesses()
    {
        var page=Page(T("Ứng dụng & tác vụ","Apps & tasks"));
        var actions=Flow();actions.Controls.Add(Btn(T("Làm mới","Refresh"),RefreshProcesses,true));
        actions.Controls.Add(Btn(T("Trình quản lý tác vụ","Task Manager"),()=>OpenWindowsTool(Path.Combine(Environment.SystemDirectory,"Taskmgr.exe"))));
        actions.Controls.Add(Btn(T("Ứng dụng khởi động","Startup apps"),()=>OpenWindowsTool("ms-settings:startupapps")));
        var closeActions=Flow();closeActions.Controls.Add(Btn(T("Yêu cầu đóng ứng dụng","Request app close"),()=>CloseSelected(false)));
        closeActions.Controls.Add(Btn(T("Buộc dừng ứng dụng treo","Force close hung app"),()=>CloseSelected(true)));
        foreach(string col in (Vi?new[]{"Ứng dụng / PID","CPU","RAM","Loại"}:new[]{"App / PID","CPU","RAM","Type"})) _processGrid.Columns.Add(col,col);
        ThemePalette.StyleDataGridView(_processGrid);
        ActionRowLayout.Apply(actions,30);ActionRowLayout.Apply(closeActions,30);page.Controls.Add(_processGrid);page.Controls.Add(closeActions);page.Controls.Add(actions);
        page.Controls.Add(new Label{Text=T("Không tự dừng tiến trình hệ thống. Yêu cầu đóng chỉ dùng với cửa sổ ứng dụng đã xác minh. Tác vụ nền hoặc treo cứng: xem Trình quản lý tác vụ.","No automatic system-process termination. Close request only for a verified app window. Use Task Manager for background or unresponsive processes."),Height=57,Dock=DockStyle.Bottom});
    }
    private void RefreshProcesses()
    {
        var snap=_snapshot();var rows=snap.TopProcesses.Concat(snap.TopMemoryProcesses).GroupBy(p=>p.Pid).Select(g=>g.First()).ToList();
        _processGrid.Rows.Clear();
        foreach(var p in rows)
        {
            int i=_processGrid.Rows.Add($"{p.Name} ({p.Pid})",p.CpuSampleKnown?$"{p.CpuPercent:0.0}%":"—",$"{p.MemoryMb:0} MB",p.HasWindow?(Vi?"Có cửa sổ":"Window"):(Vi?"Không có cửa sổ":"No window"));
            _processGrid.Rows[i].Tag=p;
        }
    }
    private async void CloseSelected(bool force)
    {
        if(_processActionInProgress||_processGrid.SelectedRows.Count!=1||_processGrid.SelectedRows[0].Tag is not TopProcessInfo selected)return;
        if(!selected.HasWindow||selected.StartUtc==null||selected.Pid<=4||selected.Pid==Environment.ProcessId)
        {MessageBox.Show(this,Vi?"Chưa đủ dữ liệu xác minh cửa sổ. Dùng Trình quản lý tác vụ.":"Cannot verify app window. Use Task Manager.");return;}
        string prompt=force?(Vi?$"Buộc dừng ứng dụng treo {selected.Name} (PID {selected.Pid})? Có thể mất dữ liệu chưa lưu. Chỉ thực hiện nếu cửa sổ thực sự không phản hồi.":$"Force close hung {selected.Name} (PID {selected.Pid})? Unsaved data may be lost. Only if the window is truly unresponsive.")
            :(Vi?$"Gửi yêu cầu đóng {selected.Name} (PID {selected.Pid})? Hãy lưu công việc trước; ứng dụng có thể hỏi lưu.":$"Request close of {selected.Name} (PID {selected.Pid})? Save work first; app may prompt.");
        if(!Confirm(prompt))return;
        _processActionInProgress=true;
        bool ok=await Task.Run(()=>
        {
            try{
                using var process=Process.GetProcessById(selected.Pid);
                using var current=Process.GetCurrentProcess();
                // Identity and owner are revalidated after confirmation. Never terminate a tree or a system/background process.
                if(process.StartTime.ToUniversalTime()!=selected.StartUtc.Value || process.SessionId!=current.SessionId ||
                   !SystemProcessGuard.CanCloseUserWindow(process))return false;
                if(!force)return process.CloseMainWindow();
                if(process.Responding)return false;
                process.Kill(entireProcessTree:false);
                return process.WaitForExit(3000);
            }catch{return false;}
        });
        _processActionInProgress=false;
        if(!IsDisposed)MessageBox.Show(this,ok?(force?(Vi?"Ứng dụng đã thoát.":"Selected app exited."):(Vi?"Đã gửi yêu cầu đóng, chưa xác nhận ứng dụng đã thoát.":"Close requested; exit not confirmed.")):(Vi?"Không xác minh được điều kiện an toàn hoặc ứng dụng vẫn phản hồi. Dùng Trình quản lý tác vụ.":"Safe conditions unverified or app still responding. Use Task Manager."));
    }
    private void OpenWindowsTool(string target)
    {try{Process.Start(new ProcessStartInfo(target){UseShellExecute=true});}catch{MessageBox.Show(this,Vi?"Không mở được công cụ Windows.":"Unable to open Windows tool.");}}
    private void BuildAdvice()
    {
        var page=Page(T("Cấu hình & tư vấn","Configuration & advice"));
        var buttons=Flow();
        buttons.Controls.Add(Btn(T("Tổng quan","Overview"),()=>RefreshAdvice("general"),true));
        buttons.Controls.Add(Btn(T("Thói quen","Usage habits"),()=>RefreshAdvice("habits")));
        buttons.Controls.Add(Btn("CAD",()=>RefreshAdvice("cad")));
        buttons.Controls.Add(Btn("Excel",()=>RefreshAdvice("excel")));
        buttons.Controls.Add(Btn(T("AI ngoại tuyến","Offline AI"),()=>RefreshAdvice("ai")));
        buttons.Controls.Add(Btn("Windows 11",()=>OpenWindowsTool("https://learn.microsoft.com/en-us/windows/whats-new/windows-11-requirements")));
        buttons.Controls.Add(Btn(T("Yêu cầu AutoCAD","AutoCAD requirements"),()=>OpenWindowsTool("https://www.autodesk.com/support/technical/article/caas/sfdcarticles/sfdcarticles/Which-hardware-components-are-significant-for-the-use-of-AutoCAD.html")));
        _advice.BackColor=ThemePalette.BgCard;_advice.ForeColor=ThemePalette.TextPrimary;
        ActionRowLayout.Apply(buttons,30);page.Controls.Add(_advice);page.Controls.Add(buttons);
    }
    internal void ShowUsageHabits(){_tabs.SelectedIndex=2;RefreshAdvice("habits");}
    private void RefreshAdvice(string profile){_adviceProfile=profile;_advice.Text=profile=="habits"?UsageHabitTracker.Describe(_snapshot().UsageHabit,Vi):WorkloadAdviceService.Describe(_snapshot(),Vi,profile);}
}
