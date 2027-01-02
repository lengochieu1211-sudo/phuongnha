using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

/// <summary>Explicit, separate cloud conversation; model output is plain text and never routed to device actions.</summary>
internal sealed class CloudAiForm : Form
{
    private readonly bool _vi;
    private readonly Func<HardwareSnapshot>? _snapshot;
    internal LocalAiActionPlan? ConfirmedPlan { get; private set; }
    private readonly CloudAiClient _client=new();
    private readonly ComboBox _provider=new(){DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill};
    private readonly TextBox _key=new(){UseSystemPasswordChar=true,MaxLength=4096,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill};
    private readonly ComboBox _model=new(){DropDownStyle=ComboBoxStyle.DropDown,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill,MaxLength=256};
    private readonly CheckBox _showKey=new(){AutoSize=true};
    private readonly Label _status=new(){AutoEllipsis=false,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private readonly TextBox _history=new(){Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,WordWrap=true};
    private readonly TextBox _question=new(){Multiline=true,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill,MaxLength=8000,ScrollBars=ScrollBars.Vertical,AcceptsReturn=true};
    private readonly Button _load=new(),_save=new(),_forget=new(),_send=new(),_stop=new(),_newChat=new(),_context=new(),_localAction=new();
    private readonly List<CloudAiTurn> _turns=new();
    private CancellationTokenSource? _pending;
    private bool _closing,_loadingProvider;
    private string _conversationModel="";
    private CloudAiProvider Provider=>(CloudAiProvider)_provider.SelectedIndex;

    internal CloudAiForm(bool vi,Func<HardwareSnapshot>? snapshot=null)
    {
        _vi=vi;_snapshot=snapshot;Text=L("Pulse · AI nâng cao","Pulse · Advanced AI");
        Icon=ThemePalette.LoadAppIcon();Font=new Font("Segoe UI",9.5f);StartPosition=FormStartPosition.CenterParent;
        Size=new Size(690,660);MinimumSize=new Size(580,590);Tag="window";
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=11,Padding=new Padding(14),Tag="window"};
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,116));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(int h in new[]{32,36,36,36,36})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,25));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,84));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
        Controls.Add(grid);
        var intro=new Label{Dock=DockStyle.Fill,Text=L("Trò chuyện AI đám mây · Chỉ gửi nội dung bạn nhập, không tự gửi dữ liệu máy.","Cloud AI · Sends only your typed conversation, never automatic device data."),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        Span(grid,intro,0);
        ThemePalette.StyleComboBox(_provider);ThemePalette.StyleComboBox(_model);
        _provider.Items.AddRange(new object[]{"OpenAI","Google Gemini","Anthropic Claude","Groq"});
        grid.Controls.Add(Caption(L("Nhà cung cấp","Provider")),0,1);grid.Controls.Add(_provider,1,1);
        grid.Controls.Add(Caption("API key"),0,2);grid.Controls.Add(_key,1,2);
        grid.Controls.Add(Caption("Model"),0,3);grid.Controls.Add(_model,1,3);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Tag="window"};
        ButtonStyle(_load,L("Tải mô hình","Load models"));ButtonStyle(_save,L("Lưu khóa API","Save API"));ButtonStyle(_forget,L("Xóa khóa API","Forget API"));
        _showKey.Text=L("Hiện khóa","Show key");_showKey.Margin=new Padding(10,8,0,0);
        actions.Controls.AddRange(new Control[]{_load,_save,_forget,_showKey});
        Span(grid,actions,4);Span(grid,_history,5);
        var localTools=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Tag="window"};
        ButtonStyle(_context,L("Thêm thông số máy","Add PC readings"));ButtonStyle(_localAction,L("Thao tác cục bộ","Local action"));
        VectorIcons.Set(_context,"data");VectorIcons.Set(_localAction,"box");
        localTools.Controls.AddRange(new Control[]{_context,_localAction});Span(grid,localTools,6);
        Span(grid,new Label{Text=L("Tin nhắn","Message"),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Tag="secondary"},7);
        Span(grid,_question,8);
        var footer=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=Padding.Empty,Tag="window"};
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(int w in new[]{120,90,90})footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,w));
        ButtonStyle(_newChat,L("Chat mới","New chat"));ButtonStyle(_stop,L("Dừng","Stop"));ButtonStyle(_send,L("Gửi","Send AI"),true);
        VectorIcons.Set(_newChat,"new");VectorIcons.Set(_stop,"stop");VectorIcons.Set(_send,"send");
        Span(grid,ConnectDialogLayout.Footer(_status),9);
        footer.Controls.Add(_newChat,1,0);footer.Controls.Add(_stop,2,0);footer.Controls.Add(_send,3,0);
        Span(grid,footer,10);
        _question.PlaceholderText=L("Nhập câu hỏi hoặc mô tả triệu chứng máy…","Type a question or describe a PC symptom…");
        _history.Text=L("Pulse AI nâng cao — trả lời tư vấn, không thực thi lệnh.\r\n","Pulse Advanced AI — advisory only; no command execution.\r\n");
        _provider.SelectedIndexChanged+=(_,_)=>LoadProvider();
        _showKey.CheckedChanged+=(_,_)=>_key.UseSystemPasswordChar=!_showKey.Checked;
        _key.TextChanged+=(_,_)=>{if(!_loadingProvider){_model.Items.Clear();ResetContext();}};
        _load.Click+=async (_,_)=>await LoadModels();
        _send.Click+=async (_,_)=>await SendQuestion();
        _stop.Click+=(_,_)=>_pending?.Cancel();
        _save.Click+=(_,_)=>SaveCredential();
        _forget.Click+=(_,_)=>ForgetCredential();
        _newChat.Click+=(_,_)=>ResetChat(true);
        _context.Click+=(_,_)=>InsertSnapshot();
        _localAction.Click+=(_,_)=>ReviewLocalAction();
        _provider.SelectedIndex=0;
        ThemePalette.RefreshControlTree(this,true);RoundedChrome.AttachTree(this);
        ThemePalette.StylePrimaryButton(_send);SetBusy(false);
        FormClosing+=(_,_)=>{_closing=true;_pending?.Cancel();};
        Disposed+=(_,_)=>{_client.Dispose();};
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);Win32Api.ApplyTitleBarTheme(Handle,!ThemePalette.IsLightMode,true);}
    private string L(string vi,string en)=>_vi?vi:en;
    private Label Caption(string s)=>new(){Text=s,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private static void Span(TableLayoutPanel g,Control c,int row){g.Controls.Add(c,0,row);g.SetColumnSpan(c,2);}
    private void ButtonStyle(Button b,string title,bool primary=false)
    {
        b.Text=title;b.AutoSize=true;b.Height=30;b.Margin=new Padding(0,3,6,3);
        if(primary)ThemePalette.StylePrimaryButton(b);else ThemePalette.StyleNeutralButton(b);
    }
    private void ResetChat(bool clearDraft)
    {
        _turns.Clear();_conversationModel="";_history.Text=L("Cuộc trò chuyện mới; chỉ dùng dữ liệu bạn nhập.\r\n","New conversation; only your typed text is used.\r\n");
        if(clearDraft)_question.Clear();
    }
    // Provider/key changes invalidate request context, not the visible transcript.
    // The old conversation is never transmitted to the new provider or key.
    private void ResetContext()
    {
        if(_turns.Count>0)
            _history.AppendText(L("\r\n[Đã đổi khóa/nhà cung cấp. Ngữ cảnh mới; lịch sử cũ chỉ để xem.]\r\n",
                "\r\n[Key/provider changed. New context; old history is view-only.]\r\n"));
        _turns.Clear();_conversationModel="";
    }

    private void LoadProvider()
    {
        _loadingProvider=true;
        try
        {
            _key.Clear();_model.Items.Clear();_model.Text="";_showKey.Checked=false;ResetContext();
            var saved=CloudAiCredentialStore.Load(Provider);
            if(saved!=null){_key.Text=saved.Key;_model.Text=saved.Model;_status.Text=L("Đã nạp khóa API","Saved key loaded");}
            else _status.Text=L("Chưa lưu khóa API","No saved API key");
        }
        catch{_status.Text=L("Không đọc được khóa đã lưu. Nhập lại.","Saved key unavailable. Re-enter it.");}
        finally{_loadingProvider=false;}
    }
    private void SaveCredential()
    {
        try{CloudAiCredentialStore.Save(Provider,new(_key.Text.Trim(),_model.Text.Trim()));_status.Text=L("Đã lưu cho tài khoản Windows hiện tại","Saved for current Windows user");}
        catch{_status.Text=L("Không lưu được khóa API","Unable to save API key");}
    }
    private void ForgetCredential()
    {
        if(MessageBox.Show(this,L("Xóa khóa đã lưu của nhà cung cấp này?","Remove this provider's saved key?"),Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        try{CloudAiCredentialStore.Delete(Provider);LoadProvider();}catch{_status.Text=L("Không xóa được khóa","Unable to remove key");}
    }
    private void InsertSnapshot()
    {
        if(_pending!=null||_snapshot==null)return;
        string? preview;
        try{preview=LocalAiSnapshotPreview.Build(_snapshot(),DateTime.Now,_vi);}catch{preview=null;}
        if(preview==null){_status.Text=L("Chưa có mẫu đo mới hợp lệ","No fresh valid readings");return;}
        string combined=(_question.TextLength==0?"":_question.Text+"\r\n\r\n")+preview;
        if(combined.Length>_question.MaxLength){_status.Text=L("Bản nháp vượt giới hạn","Draft exceeds limit");return;}
        // This only inserts editable text. A separate explicit cloud send confirmation remains required.
        if(MessageBox.Show(this,L("Chèn các số liệu dưới đây vào bản nháp? Chưa gửi lên mạng.\r\n\r\n","Insert these readings into the draft? Nothing is sent yet.\r\n\r\n")+preview,
            Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        _question.Text=combined;_question.SelectionStart=_question.TextLength;_question.Focus();
        _status.Text=L("Đã chèn vào bản nháp, chưa gửi","Added to draft, not sent");
    }
    private void ReviewLocalAction()
    {
        if(_pending!=null)return;
        var plan=LocalAiActionPlan.FromUserInput(_question.Text);
        if(plan==null)
        {
            using var picker=new Form{Text=L("Chọn thao tác cục bộ","Choose local action"),Size=new Size(450,365),StartPosition=FormStartPosition.CenterParent,Font=Font,MinimizeBox=false,MaximizeBox=false,Tag="window"};
            var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12),Tag="window"};
            foreach(var option in LocalAiActionPlan.Available)
            {
                var button=new Button{Width=360};ButtonStyle(button,_vi?option.TitleVi:option.TitleEn);button.AutoSize=false;
                button.Click+=(_,_)=>{plan=option;picker.DialogResult=DialogResult.OK;};
                panel.Controls.Add(button);
            }
            picker.Controls.Add(panel);ThemePalette.RefreshControlTree(picker,true);RoundedChrome.AttachTree(picker);
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
        }
        if(!LocalAiActionPlan.IsAllowed(plan))return;
        string title=_vi?plan!.TitleVi:plan!.TitleEn;
        if(MessageBox.Show(this,L($"Thực hiện: {title}?\r\nChỉ mở công cụ, không thay đổi hệ thống. Cuộc trò chuyện AI hiện tại sẽ đóng và không được lưu.",
            $"Perform: {title}?\r\nOpens the tool only. No system changes. Current AI chat will close and is not saved."),
            Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        ConfirmedPlan=plan;DialogResult=DialogResult.OK;Close();
    }
    private void SetBusy(bool busy)
    {
        _provider.Enabled=_model.Enabled=_key.Enabled=_load.Enabled=_send.Enabled=_save.Enabled=_forget.Enabled=_newChat.Enabled=!busy;
        _showKey.Enabled=!busy;_question.ReadOnly=busy;_stop.Enabled=busy;_context.Enabled=!busy&&_snapshot!=null;_localAction.Enabled=!busy;
    }
    private async Task RunAsync(Func<CancellationToken,Task> operation)
    {
        if(_pending!=null)return;
        using var cts=new CancellationTokenSource();_pending=cts;SetBusy(true);
        try{await operation(cts.Token);}
        catch(OperationCanceledException){if(!_closing)_status.Text=cts.IsCancellationRequested?L("Đã dừng","Stopped"):L("Hết thời gian chờ","Timed out");}
        catch(CloudAiException e){if(!_closing)_status.Text=e.LocalizedMessage(_vi);}
        catch{if(!_closing)_status.Text=L("Lỗi kết nối hoặc phản hồi không hợp lệ","Connection error or invalid response");}
        finally{_pending=null;if(!_closing&&!IsDisposed)SetBusy(false);}
    }
    private async Task LoadModels()
    {
        var provider=Provider;string key=_key.Text.Trim(),prior=_model.Text.Trim();
        await RunAsync(async token=>{
            _status.Text=L("Đang tải danh sách mô hình…","Loading models…");
            var ids=await _client.ListModelsAsync(provider,key,token);token.ThrowIfCancellationRequested();
            if(_closing)return;
            _model.Items.Clear();_model.Items.AddRange(ids.Cast<object>().ToArray());_model.Text=prior;
            _status.Text=L($"{ids.Count} mô hình từ API · chọn mô hình phù hợp",$"{ids.Count} API models · choose a compatible model");
        });
    }
    private async Task SendQuestion()
    {
        if(_pending!=null)return;
        string text=_question.Text.Trim(),key=_key.Text.Trim(),model=_model.Text.Trim();
        if(text.Length==0||key.Length==0||model.Length==0){_status.Text=L("Nhập khóa, chọn mô hình và câu hỏi","Enter key, model and question");return;}
        bool modelChanged=_conversationModel.Length>0&&!string.Equals(_conversationModel,model,StringComparison.Ordinal);
        var provider=Provider;
        var turns=CloudAiClient.PrepareTurns(_turns,_conversationModel,model,text);
        // Decline, failure or cancellation leaves the previous committed transcript intact.
        string boundary=modelChanged?L("\r\nĐổi mô hình: bắt đầu ngữ cảnh mới, không gửi lịch sử cũ.","\r\nModel changed: new context; old history will not be sent."):"";
        if(MessageBox.Show(this,L($"Gửi câu hỏi và {turns.Count-1} lượt trò chuyện gần đây đến {Provider} ({model})? API có thể tính phí. Không gửi dữ liệu máy tự động.",$"Send this question and {turns.Count-1} prior chat turns to {Provider} ({model})? API charges may apply. No automatic device data.")+boundary,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        await RunAsync(async token=>{
            _status.Text=L("AI đang trả lời…","AI is replying…");
            string reply=await _client.AskAsync(provider,key,model,turns,token);token.ThrowIfCancellationRequested();
            if(_closing)return;
            _conversationModel=model;_turns.Clear();_turns.AddRange(turns);_turns.Add(new("assistant",reply));
            if(modelChanged)_history.AppendText(L("\r\n[Ngữ cảnh mới: "+model+"]\r\n","\r\n[New context: "+model+"]\r\n"));
            // Bound both history control and retained request context. No execution of reply.
            if(_history.TextLength>64000)_history.Clear();
            _history.AppendText("\r\n"+L("Bạn","You")+": "+text+"\r\n"+provider+" · "+model+":\r\n"+reply+"\r\n");
            _history.SelectionStart=_history.TextLength;_history.ScrollToCaret();_question.Clear();
            _status.Text=L("Đã trả lời","Answered");
        });
    }
}
