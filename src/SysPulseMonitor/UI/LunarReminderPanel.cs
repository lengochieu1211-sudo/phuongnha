using System.Drawing.Drawing2D;
using SysPulseMonitor.Models;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

internal sealed class LunarReminderPanel : Panel
{
    private readonly AppSettings _settings;
    private readonly ReminderService _reminderService;
    private readonly Action<TriggeredReminder> _onTestToast;

    private DateTime _viewMonth;
    private DateTime _selectedDate;
    private string? _editingReminderId;
    private bool _relocalizingSchedule;

    // Calendar UI
    private Label _lblMonthYear = null!;
    private Button _btnToday = null!;
    private CalendarGridControl _calendarGrid = null!;
    private Label _lblDaySolar = null!;
    private Label _lblDayLunar = null!;
    private Label _lblDayCanChi = null!;
    private Label _lblDayAuspicious = null!;
    private Label _lblDayHoliday = null!;
    private Label _lblUpcoming = null!;

    // Reminder Editor UI
    private Label _lblFormHeader = null!;
    private Label _lblTitleCap = null!;
    private Label _lblTypeCap = null!;
    private Label _lblDateCap = null!;
    private Label _lblTimeCap = null!;
    private Label _lblEarlyCap = null!;
    private FlowLayoutPanel _earlyFlow = null!;
    private Label _lblNoteCap = null!;
    private TextBox _txtTitle = null!;
    private ComboBox _cmbType = null!;
    private NumericUpDown _numDay = null!;
    private NumericUpDown _numMonth = null!;
    private NumericUpDown _numYear = null!;
    private NumericUpDown _numHour = null!;
    private NumericUpDown _numMinute = null!;
    private NumericUpDown _numInterval = null!;
    private NumericUpDown _numDaysBefore = null!;
    private Label _lblIntervalSuffix = null!;
    private Label _lblEarlySuffix = null!;
    private TextBox _txtNote = null!;
    private Button _btnAdd = null!;
    private Button _btnPresetLunar = null!;
    private Button _btnPresetEye = null!;
    private Button _btnTestToast = null!;
    private Button _btnToggleEnable = null!;
    private Button _btnDelete = null!;
    private DataGridView _dgvReminders = null!;

    public LunarReminderPanel(AppSettings settings, ReminderService reminderService, Action<TriggeredReminder> onTestToast)
    {
        _settings = settings;
        _reminderService = reminderService;
        _onTestToast = onTestToast;

        _selectedDate = DateTime.Today;
        _viewMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);

        Dock = DockStyle.Fill;
        BackColor = ThemePalette.BgWindow;
        Tag = "window";
        Padding = new Padding(16);
        ThemePalette.ApplyBackdropPaint(this);

        BuildUi();
        RefreshLanguage();
        RefreshCalendarAndList();
    }

    private void BuildUi()
    {
        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51f));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49f));

        // LEFT: Lunar Calendar Card + Selected Day Info Card (with Tiết khí, Giờ Hoàng Đạo & Countdown)
        var leftCol = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 0, 12, 0),
            BackColor = Color.Transparent
        };
        leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 64f));
        leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 36f));

        var calCard = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = ThemePalette.BgCard,
            Tag = "card",
            Padding = new Padding(14, 12, 14, 12),
            Margin = new Padding(0, 0, 0, 10)
        };

        var navBar = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Color.Transparent };
        var btnPrev = MakeSmallBtn("◀", 34);
        btnPrev.Dock = DockStyle.Left;
        btnPrev.Click += (_, _) => { _viewMonth = _viewMonth.AddMonths(-1); RefreshCalendarAndList(); };

        var btnNext = MakeSmallBtn("▶", 34);
        btnNext.Dock = DockStyle.Right;
        btnNext.Click += (_, _) => { _viewMonth = _viewMonth.AddMonths(1); RefreshCalendarAndList(); };

        _btnToday = MakeSmallBtn("Hôm nay", 86);
        _btnToday.Dock = DockStyle.Right;
        _btnToday.Click += (_, _) =>
        {
            _selectedDate = DateTime.Today;
            _viewMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);
            SyncEditorToSelectedDate();
            RefreshCalendarAndList();
        };

        _lblMonthYear = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            ForeColor = ThemePalette.TextPrimary,
            Tag = "primary"
        };

        navBar.Controls.Add(_lblMonthYear);
        navBar.Controls.Add(btnPrev);
        navBar.Controls.Add(_btnToday);
        navBar.Controls.Add(btnNext);

        _calendarGrid = new CalendarGridControl(_reminderService)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 8, 0, 0)
        };
        _calendarGrid.DateSelected += d =>
        {
            _selectedDate = d;
            if (d.Month != _viewMonth.Month || d.Year != _viewMonth.Year)
                _viewMonth = new DateTime(d.Year, d.Month, 1);
            SyncEditorToSelectedDate();
            RefreshCalendarAndList();
        };

        calCard.Controls.Add(_calendarGrid);
        calCard.Controls.Add(navBar);

        // Selected Day Detail Card (Solar, Lunar, Can Chi + Tiết khí, Giờ Hoàng Đạo, Holiday & Countdown)
        var detailCard = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = ThemePalette.BgCard,
            Tag = "card",
            Padding = new Padding(14, 10, 14, 10),
            AutoScroll = true
        };
        _lblDaySolar = new Label { Dock = DockStyle.Top, Height = 24, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), ForeColor = ThemePalette.AccentCyan, Tag = "accent" };
        _lblDayLunar = new Label { Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI", 9.6f, FontStyle.Bold), ForeColor = ThemePalette.AccentAmber, Tag = "amber" };
        _lblDayCanChi = new Label { Dock = DockStyle.Top, Height = 21, Font = new Font("Segoe UI", 8.6f), ForeColor = ThemePalette.TextSecondary, Tag = "secondary" };
        _lblDayAuspicious = new Label { Dock = DockStyle.Top, Height = 34, Font = new Font("Segoe UI", 8.4f), ForeColor = ThemePalette.TextPrimary, Tag = "primary" };
        _lblDayHoliday = new Label { Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI", 8.8f, FontStyle.Bold), ForeColor = ThemePalette.AccentEmerald, Tag = "emerald" };
        _lblUpcoming = new Label { Dock = DockStyle.Top, Height = 34, Font = new Font("Segoe UI", 8.3f), ForeColor = ThemePalette.TextSecondary, Tag = "secondary" };

        detailCard.Controls.Add(_lblUpcoming);
        detailCard.Controls.Add(_lblDayHoliday);
        detailCard.Controls.Add(_lblDayAuspicious);
        detailCard.Controls.Add(_lblDayCanChi);
        detailCard.Controls.Add(_lblDayLunar);
        detailCard.Controls.Add(_lblDaySolar);

        leftCol.Controls.Add(calCard, 0, 0);
        leftCol.Controls.Add(detailCard, 0, 1);

        // RIGHT: Add Reminder Form + Active Reminders List
        var rightCol = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Color.Transparent
        };
        rightCol.RowStyles.Add(new RowStyle(SizeType.Absolute, 326));
        rightCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var editorCard = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = ThemePalette.BgCard,
            Tag = "card",
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 0, 0, 10)
        };

        _lblFormHeader = new Label
        {
            Dock = DockStyle.Top,
            Height = 24,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = ThemePalette.AccentCyan,
            Tag = "accent"
        };

        var formTbl = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 0)
        };
        formTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
        formTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        _lblTitleCap = MakeCap();
        _txtTitle = MakeTextBox();
        AddFormRow(formTbl, _lblTitleCap, _txtTitle);

        _lblTypeCap = MakeCap();
        _cmbType = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = ThemePalette.BgInput,
            ForeColor = ThemePalette.TextPrimary,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f)
        };
        ThemePalette.StyleComboBox(_cmbType);
        _cmbType.SelectedIndexChanged += (_, _) =>
        {
            UpdateInputVisibility();
            if (!_relocalizingSchedule && _editingReminderId == null)
                SyncEditorToSelectedDate();
        };
        AddFormRow(formTbl, _lblTypeCap, _cmbType);

        _lblDateCap = MakeCap();
        var dateFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, Height = 28, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
        _numDay = MakeNum(1, 31, _selectedDate.Day, 52);
        _numMonth = MakeNum(1, 12, _selectedDate.Month, 52);
        _numYear = MakeNum(2020, 2100, _selectedDate.Year, 68);
        _numInterval = MakeNum(1, 1440, 45, 64);
        _lblIntervalSuffix = new Label { AutoSize = true, ForeColor = ThemePalette.TextSecondary, Tag = "secondary", Padding = new Padding(4, 5, 0, 0), Font = new Font("Segoe UI", 8.8f) };
        dateFlow.Controls.AddRange(new Control[] { _numDay, _numMonth, _numYear, _numInterval, _lblIntervalSuffix });
        AddFormRow(formTbl, _lblDateCap, dateFlow);

        _lblTimeCap = MakeCap();
        var timeFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, Height = 28, WrapContents = false, BackColor = Color.Transparent, Margin = Padding.Empty };
        _numHour = MakeNum(0, 23, 8, 50);
        _numMinute = MakeNum(0, 59, 0, 50);
        _lblEarlyCap = MakeCap();
        _numDaysBefore = MakeNum(0, 7, 1, 46);
        _lblEarlySuffix = new Label { AutoSize = true, ForeColor = ThemePalette.TextSecondary, Tag = "secondary", Padding = new Padding(4, 5, 0, 0), Font = new Font("Segoe UI", 8.5f) };
        timeFlow.Controls.Add(_numHour);
        timeFlow.Controls.Add(new Label { Text = ":", AutoSize = true, ForeColor = ThemePalette.TextSecondary, Tag = "secondary", Padding = new Padding(2, 4, 2, 0), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) });
        timeFlow.Controls.Add(_numMinute);
        AddFormRow(formTbl, _lblTimeCap, timeFlow);
        _earlyFlow=new FlowLayoutPanel{Name="ReminderEarlyRow",Dock=DockStyle.Fill,Height=28,WrapContents=false,
            BackColor=Color.Transparent,Margin=Padding.Empty};
        _earlyFlow.Controls.Add(_numDaysBefore);
        _earlyFlow.Controls.Add(_lblEarlySuffix);
        AddFormRow(formTbl,_lblEarlyCap,_earlyFlow);

        _lblNoteCap = MakeCap();
        _txtNote = MakeTextBox();
        AddFormRow(formTbl, _lblNoteCap, _txtNote);

        var actionRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 0)
        };
        _btnAdd = MakeAccentBtn("Thêm nhắc nhở", 112, danger: false);
        _btnAdd.Click += (_, _) => AddNewReminder();
        _btnPresetLunar = MakeSmallBtn("+ Mùng 1 / Rằm", 108);
        _btnPresetLunar.Click += (_, _) => AddPresetMung1Ram();
        _btnPresetEye = MakeSmallBtn("+ Nghỉ mắt 45p", 102);
        _btnPresetEye.Click += (_, _) => AddPresetEyeRest();
        _btnTestToast = MakeSmallBtn("Thử thông báo", 98);
        _btnTestToast.Click += (_, _) =>
        {
            bool vi = _settings.IsVietnamese;
            var lunar = VietnameseLunarCalendar.FromSolar(DateTime.Now);
            _onTestToast(new TriggeredReminder(
                "test-toast",
                vi ? "Thông báo thử nghiệm SysPulse" : "SysPulse Test Notification",
                vi ? $"Hôm nay: {DateTime.Now:dd/MM/yyyy} • {lunar.FullLabel(true)}" : $"Today: {DateTime.Now:yyyy-MM-dd} • {lunar.FullLabel(false)}"));
        };
        actionRow.Controls.AddRange(new Control[] { _btnAdd, _btnPresetLunar, _btnPresetEye, _btnTestToast });
        ActionRowLayout.Apply(actionRow,28);

        editorCard.Controls.Add(formTbl);
        editorCard.Controls.Add(_lblFormHeader);
        editorCard.Controls.Add(actionRow);

        var listCard = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = ThemePalette.BgCard,
            Tag = "card",
            Padding = new Padding(12, 10, 12, 10)
        };

        var listToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 0)
        };
        _btnDelete = MakeAccentBtn("Xóa", 84, danger: true);
        _btnDelete.Click += (_, _) => DeleteSelectedReminder();
        _btnToggleEnable = MakeSmallBtn("Bật / Tắt", 94);
        _btnToggleEnable.Click += (_, _) => ToggleSelectedReminder();
        listToolbar.Controls.Add(_btnDelete);
        listToolbar.Controls.Add(_btnToggleEnable);
        ActionRowLayout.Apply(listToolbar,28);

        _dgvReminders = new DataGridView { Dock = DockStyle.Fill };
        ThemePalette.StyleDataGridView(_dgvReminders);
        _dgvReminders.Columns.Add("Status", "");
        _dgvReminders.Columns.Add("Title", "");
        _dgvReminders.Columns.Add("Schedule", "");
        _dgvReminders.Columns[0].FillWeight = 23;
        _dgvReminders.Columns[0].MinimumWidth=86;
        _dgvReminders.Columns[1].FillWeight = 34;
        _dgvReminders.Columns[2].FillWeight = 43;
        _dgvReminders.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _dgvReminders.Rows[e.RowIndex].Tag is string id)
                LoadReminderForEdit(id);
        };

        listCard.Controls.Add(_dgvReminders);
        listCard.Controls.Add(listToolbar);

        rightCol.Controls.Add(editorCard, 0, 0);
        rightCol.Controls.Add(listCard, 0, 1);

        split.Controls.Add(leftCol, 0, 0);
        split.Controls.Add(rightCol, 1, 0);
        Controls.Add(split);
    }

    public void RefreshLanguage()
    {
        bool vi = _settings.IsVietnamese;
        _calendarGrid.IsVietnamese = vi;
        _btnToday.Text = vi ? "Hôm nay" : "Today";
        _lblFormHeader.Text = _editingReminderId==null?(vi?"Tạo nhắc nhở":"Create reminder"):(vi?"Sửa nhắc nhở":"Edit reminder");
        _lblTitleCap.Text = vi ? "Tiêu đề:" : "Title:";
        _lblTypeCap.Text = vi ? "Loại lịch:" : "Schedule:";
        _lblDateCap.Text = vi ? "Ngày / Chu kỳ:" : "Date / Cycle:";
        _lblTimeCap.Text = vi ? "Giờ nhắc:" : "Time:";
        _lblEarlyCap.Text = vi ? "Báo trước:" : "Early:";
        _lblEarlySuffix.Text = vi ? "ngày" : "days";
        _lblNoteCap.Text = vi ? "Ghi chú:" : "Note:";
        _lblIntervalSuffix.Text = vi ? "phút / lần" : "min interval";

        int prevSel = _cmbType.SelectedIndex;
        _relocalizingSchedule=true;
        try
        {
        _cmbType.BeginUpdate();
        _cmbType.Items.Clear();
        _cmbType.Items.AddRange(vi
            ? new object[]
            {
                "Dương lịch (1 lần)",
                "Hàng ngày",
                "Hàng tháng (Dương lịch)",
                "Hàng năm (Dương lịch)",
                "Âm lịch (1 lần)",
                "Hàng tháng Âm lịch (Mùng 1 / Rằm...)",
                "Hàng năm Âm lịch (Ngày giỗ / Lễ Tết)",
                "Lặp lại mỗi N phút (Nghỉ mắt / Uống nước)"
            }
            : new object[]
            {
                "Solar Date (Once)",
                "Daily",
                "Monthly (Solar Day)",
                "Yearly (Solar Date)",
                "Lunar Date (Once)",
                "Monthly Lunar (1st / 15th Full Moon)",
                "Yearly Lunar (Anniversary / Holiday)",
                "Repeat Every N Minutes (Eye Break / Drink)"
            });
        _cmbType.SelectedIndex = Math.Clamp(prevSel, 0, _cmbType.Items.Count - 1);
        }
        finally{_cmbType.EndUpdate();_relocalizingSchedule=false;}
        if(prevSel<0 && _editingReminderId==null)SyncEditorToSelectedDate();

        _btnAdd.Text = _editingReminderId==null?(vi?"Thêm nhắc nhở":"Add Reminder"):(vi?"Lưu thay đổi":"Save Changes");
        _btnPresetLunar.Text = vi ? "+ Mùng 1 / Rằm" : "+ Lunar 1st/15th";
        _btnPresetEye.Text = vi ? "+ Nghỉ mắt 45p" : "+ Eye Break 45m";
        _btnTestToast.Text = vi ? "Thử thông báo" : "Test Alert";
        _btnToggleEnable.Text = vi ? "Bật / Tắt" : "Enable / Pause";
        _btnDelete.Text = vi ? "Xóa" : "Delete";

        _dgvReminders.Columns[0].HeaderText = vi ? "Trạng thái" : "Status";
        _dgvReminders.Columns[1].HeaderText = vi ? "Nhắc nhở" : "Reminder";
        _dgvReminders.Columns[2].HeaderText = vi ? "Lịch nhắc" : "Schedule";

        UpdateInputVisibility();
        RefreshCalendarAndList();
    }

    private void SyncEditorToSelectedDate()
    {
        var type = (ReminderScheduleType)Math.Max(0, _cmbType.SelectedIndex);
        bool isLunar = type is ReminderScheduleType.LunarOnce or ReminderScheduleType.LunarMonthly or ReminderScheduleType.LunarYearly;
        if (isLunar)
        {
            var l = VietnameseLunarCalendar.FromSolar(_selectedDate);
            _numDay.Value = Math.Clamp(l.Day, 1, 30);
            _numMonth.Value = Math.Clamp(l.Month, 1, 12);
            _numYear.Value = Math.Clamp(l.Year, 2020, 2100);
        }
        else
        {
            _numDay.Value = Math.Clamp(_selectedDate.Day, 1, 31);
            _numMonth.Value = Math.Clamp(_selectedDate.Month, 1, 12);
            _numYear.Value = Math.Clamp(_selectedDate.Year, 2020, 2100);
        }
    }

    private void UpdateInputVisibility()
    {
        var type = (ReminderScheduleType)Math.Max(0, _cmbType.SelectedIndex);
        bool isInterval = type == ReminderScheduleType.IntervalMinutes;
        bool isDaily = type == ReminderScheduleType.SolarDaily;
        bool showDay = !isInterval && !isDaily;
        bool showMonth = type is ReminderScheduleType.SolarOnce or ReminderScheduleType.SolarYearly or ReminderScheduleType.LunarOnce or ReminderScheduleType.LunarYearly;
        bool showYear = type is ReminderScheduleType.SolarOnce or ReminderScheduleType.LunarOnce;

        _numDay.Visible = showDay;
        _numMonth.Visible = showMonth;
        _numYear.Visible = showYear;
        _numInterval.Visible = isInterval;
        _lblIntervalSuffix.Visible = isInterval;
        _numHour.Enabled = !isInterval;
        _numMinute.Enabled = !isInterval;
        _numDaysBefore.Enabled = !isInterval && !isDaily;
        _lblEarlyCap.Visible = !isInterval && !isDaily;
        _earlyFlow.Visible = !isInterval && !isDaily;
    }

    private void LoadReminderForEdit(string id)
    {
        var item = _reminderService.Items.FirstOrDefault(r => r.Id == id);
        if (item == null) return;
        _editingReminderId = item.Id;
        _txtTitle.Text = item.Title;
        _txtNote.Text = item.Note;
        _cmbType.SelectedIndex = Math.Clamp((int)item.ScheduleType, 0, _cmbType.Items.Count - 1);
        _numDay.Value = Math.Clamp(item.Day, 1, 31);
        _numMonth.Value = Math.Clamp(item.Month, 1, 12);
        _numYear.Value = Math.Clamp(item.Year, 2020, 2100);
        _numHour.Value = Math.Clamp(item.Hour, 0, 23);
        _numMinute.Value = Math.Clamp(item.Minute, 0, 59);
        _numInterval.Value = Math.Clamp(item.IntervalMinutes, 1, 1440);
        _numDaysBefore.Value = Math.Clamp(item.RemindDaysBefore, 0, 7);
        _btnAdd.Text = _settings.IsVietnamese ? "Lưu thay đổi" : "Save Changes";
        _lblFormHeader.Text=_settings.IsVietnamese?"Sửa nhắc nhở":"Edit reminder";
        UpdateInputVisibility();
    }

    private void AddNewReminder()
    {
        bool vi = _settings.IsVietnamese;
        string title = (_txtTitle.Text ?? "").Trim();
        if (string.IsNullOrEmpty(title))
        {
            MessageBox.Show(this, vi ? "Vui lòng nhập tiêu đề nhắc nhở." : "Please enter a reminder title.", "SysPulse Monitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var scheduleType = (ReminderScheduleType)Math.Max(0, _cmbType.SelectedIndex);
        int year = (int)_numYear.Value;
        int month = (int)_numMonth.Value;
        int day = (int)_numDay.Value;

        if (scheduleType == ReminderScheduleType.SolarOnce)
            day = Math.Clamp(day, 1, DateTime.DaysInMonth(year, month));
        else if (scheduleType == ReminderScheduleType.SolarYearly)
            day = Math.Clamp(day, 1, DateTime.DaysInMonth(2024, month)); // Allows Feb 29 on leap years, prevents Feb 30/31 or Apr 31
        else if (scheduleType is ReminderScheduleType.LunarOnce or ReminderScheduleType.LunarMonthly or ReminderScheduleType.LunarYearly)
            day = Math.Clamp(day, 1, 30);

        var existing = _editingReminderId != null
            ? _reminderService.Items.FirstOrDefault(r => r.Id == _editingReminderId)
            : null;

        var item = new ReminderItem
        {
            Id = _editingReminderId ?? Guid.NewGuid().ToString("N"),
            Title = title,
            Note = (_txtNote.Text ?? "").Trim(),
            ScheduleType = scheduleType,
            Day = day,
            Month = month,
            Year = year,
            Hour = (int)_numHour.Value,
            Minute = (int)_numMinute.Value,
            IntervalMinutes = (int)_numInterval.Value,
            RemindDaysBefore = _numDaysBefore.Enabled ? (int)_numDaysBefore.Value : 0,
            Enabled = existing?.Enabled ?? true
        };
        if(!TryReminderChange(()=>_reminderService.AddOrUpdate(item,requireExisting:_editingReminderId!=null)))return;
        _editingReminderId = null;
        _btnAdd.Text = vi ? "Thêm nhắc nhở" : "Add Reminder";
        _lblFormHeader.Text=vi?"Tạo nhắc nhở":"Create reminder";
        _txtTitle.Clear();
        _txtNote.Clear();
        RefreshCalendarAndList();
    }

    private bool TryReminderChange(Action action)
    {
        try{action();return true;}
        catch(Exception ex)
        {
            MessageBox.Show(this,(_settings.IsVietnamese?"Không lưu được nhắc nhở: ":"Reminder not saved: ")+FormattingHelper.OperationErrorLabel(ex,_settings.IsVietnamese),
                "SysPulse",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return false;
        }
    }

    private void AddPresetMung1Ram()
    {
        bool vi = _settings.IsVietnamese;
        var existing = _reminderService.Items.ToList();
        if (!existing.Any(r => r.ScheduleType == ReminderScheduleType.LunarMonthly && r.Day == 1))
        {
            existing.Add(new ReminderItem
            {
                Title = vi ? "Ngày Mùng 1 Âm lịch" : "Lunar 1st Day (Mùng 1)",
                Note = vi ? "Hôm nay là Mùng 1 Âm lịch." : "Today is the 1st day of the lunar month.",
                ScheduleType = ReminderScheduleType.LunarMonthly,
                Day = 1,
                Hour = 8,
                Minute = 0,
                RemindDaysBefore = 1,
                Enabled = true
            });
        }
        if (!existing.Any(r => r.ScheduleType == ReminderScheduleType.LunarMonthly && r.Day == 15))
        {
            existing.Add(new ReminderItem
            {
                Title = vi ? "Ngày Rằm (15 Âm lịch)" : "Lunar Full Moon (15th)",
                Note = vi ? "Hôm nay là Ngày Rằm (15 Âm lịch)." : "Today is the 15th (Full Moon) of the lunar month.",
                ScheduleType = ReminderScheduleType.LunarMonthly,
                Day = 15,
                Hour = 8,
                Minute = 0,
                RemindDaysBefore = 1,
                Enabled = true
            });
        }
        if(TryReminderChange(()=>_reminderService.ReplaceAll(existing)))RefreshCalendarAndList();
    }

    private void AddPresetEyeRest()
    {
        bool vi = _settings.IsVietnamese;
        if (!_reminderService.Items.Any(r => r.ScheduleType == ReminderScheduleType.IntervalMinutes && r.IntervalMinutes == 45))
        {
            if(!TryReminderChange(()=>_reminderService.AddOrUpdate(new ReminderItem
            {
                Title = vi ? "Nghỉ mắt & uống nước" : "Eye Break & Hydrate",
                Note = vi ? "Hãy nhìn xa 20 giây và uống một ngụm nước!" : "Look away for 20 seconds and drink some water!",
                ScheduleType = ReminderScheduleType.IntervalMinutes,
                IntervalMinutes = 45,
                Enabled = true
            })))return;
        }
        RefreshCalendarAndList();
    }

    private void ToggleSelectedReminder()
    {
        if (_dgvReminders.SelectedRows.Count == 0) return;
        if (_dgvReminders.SelectedRows[0].Tag is not string id) return;
        var item = _reminderService.Items.FirstOrDefault(r => r.Id == id);
        if (item == null) return;
        item.Enabled = !item.Enabled;
        if(TryReminderChange(()=>_reminderService.AddOrUpdate(item,requireExisting:true)))RefreshCalendarAndList();
    }

    private void DeleteSelectedReminder()
    {
        if (_dgvReminders.SelectedRows.Count == 0) return;
        if (_dgvReminders.SelectedRows[0].Tag is not string id) return;
        if(!TryReminderChange(()=>_reminderService.Delete(id)))return;
        if (string.Equals(_editingReminderId, id, StringComparison.Ordinal))
        {
            _editingReminderId = null;
            _btnAdd.Text = _settings.IsVietnamese ? "Thêm nhắc nhở" : "Add Reminder";
            _lblFormHeader.Text=_settings.IsVietnamese?"Tạo nhắc nhở":"Create reminder";
            _txtTitle.Clear();
            _txtNote.Clear();
        }
        RefreshCalendarAndList();
    }

    private DateTime _lastRefreshDay;
    private string _lastReminderKey = "";
    private string ReminderKey() => string.Join("|", _reminderService.Items.Select(r =>
        $"{r.Id}:{r.Enabled}:{r.Title}:{r.FormatSchedule(_settings.IsVietnamese)}"));

    public void RefreshOnTabActivated()
    {
        if (_lastRefreshDay != DateTime.Today || _lastReminderKey != ReminderKey())
            RefreshCalendarAndList();
    }

    public void ApplyThemeInPlace()
    {
        foreach (DataGridViewRow row in _dgvReminders.Rows)
        {
            if (row.Tag is string id)
            {
                var reminder = _reminderService.Items.FirstOrDefault(x => x.Id == id);
                if (reminder != null)
                    row.Cells[0].Style.ForeColor = reminder.Enabled ? ThemePalette.AccentEmerald : ThemePalette.TextMuted;
            }
        }
        _calendarGrid.Invalidate();
    }

    public void RefreshCalendarAndList()
    {
        _lastRefreshDay = DateTime.Today;
        _lastReminderKey = ReminderKey();
        bool vi = _settings.IsVietnamese;
        _lblMonthYear.Text = vi
            ? $"Tháng {_viewMonth.Month} / {_viewMonth.Year}"
            : FormattingHelper.MonthTitle(_viewMonth, false);

        _calendarGrid.ViewMonth = _viewMonth;
        _calendarGrid.SelectedDate = _selectedDate;
        _calendarGrid.Invalidate();

        UpdateSelectedDayInfo();

        _dgvReminders.Rows.Clear();
        foreach (var r in _reminderService.Items)
        {
            int idx = _dgvReminders.Rows.Add(
                r.Enabled ? (vi ? "● Bật" : "● On") : (vi ? "○ Tắt" : "○ Off"),
                r.Title,
                r.FormatSchedule(vi));
            _dgvReminders.Rows[idx].Tag = r.Id;
            _dgvReminders.Rows[idx].Cells[0].Style.ForeColor = r.Enabled ? ThemePalette.AccentEmerald : ThemePalette.TextMuted;
        }
    }

    private void UpdateSelectedDayInfo()
    {
        bool vi = _settings.IsVietnamese;
        var lunar = VietnameseLunarCalendar.FromSolar(_selectedDate);
        string dow = vi ? GetVietnameseDayOfWeek(_selectedDate.DayOfWeek) : _selectedDate.DayOfWeek.ToString();

        _lblDaySolar.Text = vi
            ? $"{dow}, ngày {_selectedDate:dd/MM/yyyy} (Dương lịch)"
            : $"{dow}, {_selectedDate:MMMM dd, yyyy} (Solar)";

        _lblDayLunar.Text = lunar.FullLabel(vi);
        string term = vi ? lunar.SolarTermVi : lunar.SolarTermEn;
        _lblDayCanChi.Text = vi
            ? $"Ngày {lunar.DayCanChi} • Tháng {lunar.MonthCanChi} • Năm {lunar.YearCanChi} • Tiết khí: {term}"
            : $"Day {lunar.DayCanChi} • Month {lunar.MonthCanChi} • Year {lunar.YearCanChi} • Term: {term}";

        _lblDayAuspicious.Text = vi
            ? $"Giờ Hoàng Đạo: {lunar.AuspiciousHoursVi}"
            : $"Auspicious Hours: {lunar.AuspiciousHoursEn}";

        string hol = vi ? lunar.HolidayVi : lunar.HolidayEn;
        var dayReminders = _reminderService.GetRemindersForDate(_selectedDate);
        string remSummary = dayReminders.Count > 0
            ? (vi ? $"Nhắc nhở ({dayReminders.Count}): " : $"Reminders ({dayReminders.Count}): ") + string.Join(", ", dayReminders.Select(x => x.Title))
            : "";

        _lblDayHoliday.Text = !string.IsNullOrEmpty(hol) && !string.IsNullOrEmpty(remSummary)
            ? $"★ {hol}  |  {remSummary}"
            : !string.IsNullOrEmpty(hol) ? $"★ {hol}" : remSummary;

        var upcoming = VietnameseLunarCalendar.GetUpcomingEvents(DateTime.Today, 60, vi).Take(2).ToList();
        if (upcoming.Count > 0)
        {
            var parts = upcoming.Select(u => u.DaysRemaining == 0
                ? (vi ? $"Hôm nay: {u.Name}" : $"Today: {u.Name}")
                : (vi ? $"Còn {u.DaysRemaining} ngày: {u.Name} ({u.SolarDate:dd/MM})" : $"In {u.DaysRemaining}d: {u.Name} ({u.SolarDate:MM/dd})"));
            _lblUpcoming.Text = (vi ? "⏳ Sắp tới: " : "⏳ Upcoming: ") + string.Join("  •  ", parts);
        }
        else
        {
            _lblUpcoming.Text = "";
        }
    }

    private static string GetVietnameseDayOfWeek(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Monday => "Thứ Hai",
        DayOfWeek.Tuesday => "Thứ Ba",
        DayOfWeek.Wednesday => "Thứ Tư",
        DayOfWeek.Thursday => "Thứ Năm",
        DayOfWeek.Friday => "Thứ Sáu",
        DayOfWeek.Saturday => "Thứ Bảy",
        _ => "Chủ Nhật"
    };

    private static void AddFormRow(TableLayoutPanel tbl, Label cap, Control ctrl)
    {
        int r = tbl.RowCount++;
        tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        cap.Margin = new Padding(0, 6, 6, 4);
        ctrl.Margin = new Padding(0, 3, 0, 4);
        tbl.Controls.Add(cap, 0, r);
        tbl.Controls.Add(ctrl, 1, r);
    }

    private static Label MakeCap() => new() { AutoSize = true, ForeColor = ThemePalette.TextSecondary, Tag = "secondary", Font = new Font("Segoe UI", 8.8f) };
    private static TextBox MakeTextBox() => new() { Dock = DockStyle.Fill, BackColor = ThemePalette.BgInput, ForeColor = ThemePalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9f) };
    private static NumericUpDown MakeNum(decimal min, decimal max, decimal val, int w) => new() { Minimum = min, Maximum = max, Value = Math.Clamp(val, min, max), Width = w, BackColor = ThemePalette.BgInput, ForeColor = ThemePalette.TextPrimary, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 8.8f) };
    private static Button MakeSmallBtn(string text, int w)
    {
        var b = new Button { Text = text, Width = w, Height = 26, Font = new Font("Segoe UI", 8.2f, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 3, 8, 3) };
        ThemePalette.StyleNeutralButton(b);
        return b;
    }
    private static Button MakeAccentBtn(string text, int w, bool danger = false)
    {
        var b = new Button { Text = text, Width = w, Height = 26, Font = new Font("Segoe UI", 8.2f, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 0, 6, 4) };
        if (danger) ThemePalette.StyleDangerButton(b);
        else ThemePalette.StylePrimaryButton(b);
        return b;
    }
}

internal sealed class CalendarGridControl : Control
{
    private const int HeaderHeight = 24;
    private DateTime _cachedMonthStart;
    private readonly Dictionary<DateTime, LunarDate> _lunarCache = new();
    private readonly ReminderService _reminders;
    public DateTime ViewMonth { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    public DateTime SelectedDate { get; set; } = DateTime.Today;
    public bool IsVietnamese { get; set; } = true;
    public event Action<DateTime>? DateSelected;

    public CalendarGridControl(ReminderService reminders)
    {
        _reminders = reminders;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = ThemePalette.BgCard;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (Width < 16 || Height <= HeaderHeight || e.Y < HeaderHeight) return;

        float colW = Width / 7f;
        float rowH = Math.Max(26f, (Height - HeaderHeight) / 6f);
        int col = Math.Clamp((int)(e.X / colW), 0, 6);
        int row = Math.Clamp((int)((e.Y - HeaderHeight) / rowH), 0, 5);

        DateTime first = new(ViewMonth.Year, ViewMonth.Month, 1);
        int offset = ((int)first.DayOfWeek + 6) % 7;
        DateTime clicked = first.AddDays(row * 7 + col - offset);
        DateSelected?.Invoke(clicked);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 16 || Height < 40) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(ThemePalette.BgCard);

        float colW = Width / 7f;
        float rowH = Math.Max(26f, (Height - HeaderHeight) / 6f);
        bool light = ThemePalette.IsLightMode;

        string[] headers = IsVietnamese
            ? new[] { "T2", "T3", "T4", "T5", "T6", "T7", "CN" }
            : new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };

        using var hdrFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        using var solarFont = new Font("Segoe UI", 9.8f, FontStyle.Bold);
        using var lunarFont = new Font("Segoe UI", 7.6f, FontStyle.Regular);
        using var centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        for (int c = 0; c < 7; c++)
        {
            Color col = c == 6 ? ThemePalette.AccentRose : (c == 5 ? ThemePalette.AccentCyan : ThemePalette.TextSecondary);
            using var b = new SolidBrush(col);
            g.DrawString(headers[c], hdrFont, b, new RectangleF(c * colW, 0, colW, HeaderHeight), centerSf);
        }

        DateTime first = new(ViewMonth.Year, ViewMonth.Month, 1);
        int offset = ((int)first.DayOfWeek + 6) % 7;
        DateTime start = first.AddDays(-offset);
        if (_cachedMonthStart != start)
        {
            _cachedMonthStart = start;
            _lunarCache.Clear();
            for (int i = 0; i < 42; i++)
            {
                var date = start.AddDays(i);
                _lunarCache[date] = VietnameseLunarCalendar.FromSolar(date);
            }
        }

        for (int i = 0; i < 42; i++)
        {
            int r = i / 7;
            int c = i % 7;
            DateTime d = start.AddDays(i);
            bool inMonth = d.Month == ViewMonth.Month;
            bool isToday = d.Date == DateTime.Today;
            bool isSelected = d.Date == SelectedDate.Date;

            var cellRect = new Rectangle(
                (int)(c * colW) + 2,
                HeaderHeight + (int)(r * rowH) + 2,
                Math.Max(10, (int)colW - 4),
                Math.Max(10, (int)rowH - 4));

            using (var cellPath = ThemePalette.CreateRoundedRect(cellRect, 7))
            {
                Color bg = light
                    ? (isSelected ? Color.FromArgb(224, 242, 254) : isToday ? Color.FromArgb(209, 250, 229) : (inMonth ? Color.FromArgb(248, 250, 252) : Color.FromArgb(241, 245, 249)))
                    : (isSelected ? Color.FromArgb(30, 58, 95) : isToday ? Color.FromArgb(20, 42, 68) : (inMonth ? Color.FromArgb(14, 22, 39) : Color.FromArgb(11, 17, 30)));
                using var bgBrush = new SolidBrush(bg);
                g.FillPath(bgBrush, cellPath);

                if (isSelected || isToday)
                {
                    using var border = new Pen(isSelected ? ThemePalette.AccentCyan : ThemePalette.AccentEmerald, isSelected ? 1.5f : 1.1f);
                    g.DrawPath(border, cellPath);
                }
            }

            var lunar = _lunarCache[d];
            Color solarCol = !inMonth
                ? ThemePalette.TextMuted
                : (c == 6 ? ThemePalette.AccentRose : ThemePalette.TextPrimary);

            using (var sb = new SolidBrush(solarCol))
            {
                g.DrawString(d.Day.ToString(), solarFont, sb, new RectangleF(cellRect.X, cellRect.Y + 2, cellRect.Width, cellRect.Height * 0.52f), centerSf);
            }

            string leapTag = lunar.IsLeapMonth ? (IsVietnamese ? "N" : "L") : "";
            string lunarText = lunar.Day == 1
                ? $"{lunar.Day}/{lunar.Month}{leapTag}"
                : lunar.Day.ToString();
            Color lunarCol = !inMonth
                ? ThemePalette.TextMuted
                : (lunar.IsMung1OrRam ? ThemePalette.AccentAmber : ThemePalette.TextSecondary);

            using (var lb = new SolidBrush(lunarCol))
            {
                g.DrawString(lunarText, lunarFont, lb, new RectangleF(cellRect.X, cellRect.Y + cellRect.Height * 0.52f, cellRect.Width, cellRect.Height * 0.42f), centerSf);
            }

            if (_reminders.GetRemindersForDate(d).Count > 0)
            {
                using var dot = new SolidBrush(ThemePalette.AccentCyan);
                g.FillEllipse(dot, cellRect.Right - 9, cellRect.Top + 4, 5, 5);
            }
        }
    }
}
