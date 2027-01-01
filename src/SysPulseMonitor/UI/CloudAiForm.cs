using SysPulseMonitor.Models;
using SysPulseMonitor.Native;
using SysPulseMonitor.Services;

namespace SysPulseMonitor.UI;

/// <summary>Explicit, separate cloud conversation; model output is plain text and never routed to device actions.</summary>
internal sealed class CloudAiForm : Form
{
    private readonly bool _vi;
    private readonly CloudAiClient _client=new();
    private readonly ComboBox _provider=new(){DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill};
    private readonly TextBox _key=new(){UseSystemPasswordChar=true,MaxLength=4096,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill};
    private readonly ComboBox _model=new(){DropDownStyle=ComboBoxStyle.DropDown,FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill,MaxLength=256};
    private readonly CheckBox _showKey=new(){AutoSize=true};
    private readonly Label _status=new(){AutoEllipsis=true,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
    private readonly TextBox _history=new(){Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,WordWrap=true};
    private readonly TextBox _question=new(){Multiline=true,BorderStyle=BorderStyle.FixedSingle,Dock=DockStyle.Fill,MaxLength=8000,ScrollBars=ScrollBars.Vertical,AcceptsReturn=true};
    private readonly Button _load=new(),_save=new(),_forget=new(),_send=new(),_stop=new(),_newChat=new();
    private readonly List<CloudAiTurn> _turns=new();
    private CancellationTokenSource? _pending;
    private bool _closing,_loadingProvider;
    private string _conversationModel="";
    private CloudAiProvider Provider=>(CloudAiProvider)_provider.SelectedIndex;

    internal CloudAiForm(bool vi)
    {
        _vi=vi;Text=L("Pulse · AI nâng cao","Pulse · Advanced AI");
        Icon=ThemePalette.LoadAppIcon();Font=new Font("Segoe UI",9.5f);StartPosition=FormStartPosition.CenterParent;
        Size=new Size(690,650);MinimumSize=new Size(580,550);Tag="window";
        var grid=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=9,Padding=new Padding(14),Tag="window"};
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,116));grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(int h in new[]{32,36,36,36,36})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,25));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,84));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute,38));
        Controls.Add(grid);
        var intro=new Label{Dock=DockStyle.Fill,Text=L("Chat AI đám mây · Chỉ gửi nội dung bạn nhập, không tự gửi dữ liệu máy.","Cloud AI · Sends only your typed conversation, never automatic device data."),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        Span(grid,intro,0);
        StyleCombo(_provider);StyleCombo(_model);
        _provider.Items.AddRange(new object[]{"OpenAI","Google Gemini","Anthropic Claude","Groq"});
        grid.Controls.Add(Caption(L("Nhà cung cấp","Provider")),0,1);grid.Controls.Add(_provider,1,1);
        grid.Controls.Add(Caption("API key"),0,2);grid.Controls.Add(_key,1,2);
        grid.Controls.Add(Caption("Model"),0,3);grid.Controls.Add(_model,1,3);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Tag="window"};
        ButtonStyle(_load,L("Tải model","Load models"));ButtonStyle(_save,L("Lưu API","Save API"));ButtonStyle(_forget,L("Xóa API","Forget API"));
        _showKey.Text=L("Hiện khóa","Show key");_showKey.Margin=new Padding(10,8,0,0);
        actions.Controls.AddRange(new Control[]{_load,_save,_forget,_showKey});
        Span(grid,actions,4);Span(grid,_history,5);
        Span(grid,new Label{Text=L("Tin nhắn","Message"),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Tag="secondary"},6);
        Span(grid,_question,7);
        var footer=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=Padding.Empty,Tag="window"};
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(int w in new[]{100,82,82})footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,w));
        ButtonStyle(_newChat,L("Chat mới","New chat"));ButtonStyle(_stop,L("Dừng","Stop"));ButtonStyle(_send,L("Gửi AI","Send AI"),true);
        footer.Controls.Add(_status,0,0);footer.Controls.Add(_newChat,1,0);footer.Controls.Add(_stop,2,0);footer.Controls.Add(_send,3,0);
        Span(grid,footer,8);
        _question.PlaceholderText=L("Nhập câu hỏi hoặc mô tả triệu chứng máy…","Type a question or describe a PC symptom…");
        _history.Text=L("Pulse AI nâng cao — trả lời tư vấn, không thực thi lệnh.\r\n","Pulse Advanced AI — advisory only; no command execution.\r\n");
        _provider.SelectedIndexChanged+=(_,_)=>LoadProvider();
        _showKey.CheckedChanged+=(_,_)=>_key.UseSystemPasswordChar=!_showKey.Checked;
        _key.TextChanged+=(_,_)=>{if(!_loadingProvider){_model.Items.Clear();ResetChat(false);}};
        _load.Click+=async (_,_)=>await LoadModels();
        _send.Click+=async (_,_)=>await SendQuestion();
        _stop.Click+=(_,_)=>_pending?.Cancel();
        _save.Click+=(_,_)=>SaveCredential();
        _forget.Click+=(_,_)=>ForgetCredential();
        _newChat.Click+=(_,_)=>ResetChat(true);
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
    // Match SettingsPanel's flat native dropdown; draw menu/selected item with shared theme palette.
    private static void StyleCombo(ComboBox combo)
    {
        combo.DrawMode=DrawMode.OwnerDrawFixed;
        combo.FlatStyle=FlatStyle.Flat;
        combo.DrawItem+=(_,e)=>
        {
            bool selected=(e.State&DrawItemState.Selected)!=0 && (e.State&DrawItemState.ComboBoxEdit)==0;
            using var bg=new SolidBrush(selected?ThemePalette.BgCardHover:ThemePalette.BgInput);
            e.Graphics.FillRectangle(bg,e.Bounds);
            string value=e.Index>=0&&e.Index<combo.Items.Count?combo.GetItemText(combo.Items[e.Index]):combo.Text;
            TextRenderer.DrawText(e.Graphics,value,combo.Font,e.Bounds,ThemePalette.TextPrimary,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
            if(selected)e.DrawFocusRectangle();
        };
    }
    private void ResetChat(bool clearDraft)
    {
        _turns.Clear();_conversationModel="";_history.Text=L("Cuộc trò chuyện mới; chỉ dùng dữ liệu bạn nhập.\r\n","New conversation; only your typed text is used.\r\n");
        if(clearDraft)_question.Clear();
    }
    private void LoadProvider()
    {
        _loadingProvider=true;
        try
        {
            _key.Clear();_model.Items.Clear();_model.Text="";_showKey.Checked=false;ResetChat(false);
            var saved=CloudAiCredentialStore.Load(Provider);
            if(saved!=null){_key.Text=saved.Key;_model.Text=saved.Model;_status.Text=L("Đã nạp khóa đã lưu","Saved key loaded");}
            else _status.Text=L("Chưa lưu API","No saved API");
        }
        catch{_status.Text=L("Không đọc được khóa đã lưu. Nhập lại.","Saved key unavailable. Re-enter it.");}
        finally{_loadingProvider=false;}
    }
    private void SaveCredential()
    {
        try{CloudAiCredentialStore.Save(Provider,new(_key.Text.Trim(),_model.Text.Trim()));_status.Text=L("Đã lưu riêng cho Windows user","Saved for current Windows user");}
        catch{_status.Text=L("Không lưu được khóa API","Unable to save API key");}
    }
    private void ForgetCredential()
    {
        if(MessageBox.Show(this,L("Xóa khóa đã lưu của nhà cung cấp này?","Remove this provider's saved key?"),Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        try{CloudAiCredentialStore.Delete(Provider);LoadProvider();}catch{_status.Text=L("Không xóa được khóa","Unable to remove key");}
    }
    private void SetBusy(bool busy)
    {
        _provider.Enabled=_model.Enabled=_key.Enabled=_load.Enabled=_send.Enabled=_save.Enabled=_forget.Enabled=_newChat.Enabled=!busy;
        _showKey.Enabled=!busy;_question.ReadOnly=busy;_stop.Enabled=busy;
    }
    private async Task RunAsync(Func<CancellationToken,Task> operation)
    {
        if(_pending!=null)return;
        using var cts=new CancellationTokenSource();_pending=cts;SetBusy(true);
        try{await operation(cts.Token);}
        catch(OperationCanceledException){if(!_closing)_status.Text=cts.IsCancellationRequested?L("Đã dừng","Stopped"):L("Hết thời gian chờ","Timed out");}
        catch(CloudAiException e){if(!_closing)_status.Text=e.Message;}
        catch{if(!_closing)_status.Text=L("Lỗi kết nối hoặc phản hồi không hợp lệ","Connection or invalid response");}
        finally{_pending=null;if(!_closing&&!IsDisposed)SetBusy(false);}
    }
    private async Task LoadModels()
    {
        var provider=Provider;string key=_key.Text.Trim(),prior=_model.Text.Trim();
        await RunAsync(async token=>{
            _status.Text=L("Đang tải danh sách model…","Loading models…");
            var ids=await _client.ListModelsAsync(provider,key,token);token.ThrowIfCancellationRequested();
            if(_closing)return;
            _model.Items.Clear();_model.Items.AddRange(ids.Cast<object>().ToArray());_model.Text=prior;
            _status.Text=L($"{ids.Count} model từ API · chọn model phù hợp",$"{ids.Count} API models · choose a compatible model");
        });
    }
    private async Task SendQuestion()
    {
        if(_pending!=null)return;
        string text=_question.Text.Trim(),key=_key.Text.Trim(),model=_model.Text.Trim();
        if(text.Length==0||key.Length==0||model.Length==0){_status.Text=L("Nhập khóa, chọn model và câu hỏi","Enter key, model and question");return;}
        if(_conversationModel.Length>0&&_conversationModel!=model)ResetChat(false);
        var provider=Provider;
        var turns=_turns.Append(new CloudAiTurn("user",text)).ToList();
        while(turns.Count>21||turns.Sum(x=>(long)x.Text.Length)>32000){if(turns.Count<=1)break;turns.RemoveRange(0,Math.Min(2,turns.Count-1));}
        if(MessageBox.Show(this,L($"Gửi câu hỏi và {turns.Count-1} lượt chat gần đây đến {Provider} ({model})? API có thể tính phí. Không gửi dữ liệu máy tự động.",$"Send this question and {turns.Count-1} prior chat turns to {Provider} ({model})? API charges may apply. No automatic device data."),Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        await RunAsync(async token=>{
            _status.Text=L("AI đang trả lời…","AI is replying…");
            string reply=await _client.AskAsync(provider,key,model,turns,token);token.ThrowIfCancellationRequested();
            if(_closing)return;
            _conversationModel=model;_turns.Clear();_turns.AddRange(turns);_turns.Add(new("assistant",reply));
            // Bound both history control and retained request context. No execution of reply.
            if(_history.TextLength>64000)_history.Clear();
            _history.AppendText("\r\n"+L("Bạn","You")+": "+text+"\r\n"+provider+" · "+model+":\r\n"+reply+"\r\n");
            _history.SelectionStart=_history.TextLength;_history.ScrollToCaret();_question.Clear();
            _status.Text=L("Đã trả lời","Answered");
        });
    }
}
