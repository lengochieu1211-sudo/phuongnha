(() => {
  'use strict';

  const state = {
    settings: null,
    providers: [],
    templates: [],
    outputDevices: [],
    inputDevices: [],
    whisperModels: [],
    meetings: [],
    currentMeeting: null,
    editingProvider: 'OfflineBuiltIn',
    quickSelectedProvider: null,
    quickSelectedModel: null,
    recMode: 'Both',
    isRecording: false,
    isPaused: false,
    activeJobId: null,
    pollingJobs: new Set(),
    pendingChats: new Set(),
    playbackRate: 1,
    pollTimer: null,
    whisperPollTimer: null,
    gainTimer: null,
    waveformHistory: Array.from({ length: 64 }, () => ({ sys: 0, mic: 0 }))
  };

  const $ = (id) => document.getElementById(id);

  const assistantRules = window.MeetingAssistantRules;
  const assistantState = {history:[], last:new Map(), current:null, expanded:false, timer:null, silentFrom:null, sourceObservation:{}, starting:false, saving:false};

  function assistantEnabled() { return state.settings?.assistantEnabled !== false && !!state.settings; }
  function stopAssistantSpeech() { try { window.speechSynthesis?.cancel(); } catch {} }
  function localAssistantVoice() {
    try { return assistantRules.localVietnameseVoice(window.speechSynthesis?.getVoices()); } catch { return null; }
  }
  function speakAssistant(tip) {
    if (!assistantEnabled() || !state.settings.assistantVoiceEnabled || state.isRecording || assistantState.starting ||
        document.visibilityState !== 'visible') return;
    try {
      const voice = localAssistantVoice();
      if (!voice || typeof SpeechSynthesisUtterance === 'undefined') return;
      stopAssistantSpeech();
      const speech = new SpeechSynthesisUtterance(tip.title + '. ' + tip.body);
      speech.voice = voice;
      speech.lang = voice.lang;
      speech.rate = 1;
      window.speechSynthesis.speak(speech);
    } catch { /* text remains available */ }
  }
  function assistantContextText() {
    if (state.isRecording) return state.isPaused ? 'Anh đang tạm dừng ghi âm.' : 'Anh đang ghi âm cuộc họp. Em sẽ theo dõi tín hiệu và lỗi thiết bị.';
    if (state.activeJobId) return 'Đang xử lý cuộc họp. Em sẽ báo nếu có lỗi.';
    const view = activeViewId();
    if (view === 'viewSettings') return 'Anh đang cấu hình phần mềm. Kiểm tra đúng nhà cung cấp và model.';
    if (view === 'viewMeeting') return 'Anh đang xem cuộc họp. Kiểm tra lời thoại, số liệu và biên bản trước khi xuất.';
    return 'Sẵn sàng đồng hành cùng anh. Em sẽ nhắc khi phát hiện vấn đề.';
  }
  function renderAssistant() {
    const widget = $('assistantWidget');
    if (!widget) return;
    const enabled = assistantEnabled();
    widget.classList.toggle('hidden', !enabled);
    if (!enabled) {
      assistantState.expanded = false;
      assistantState.current = null;
      assistantState.silentFrom = null;
      assistantState.sourceObservation = {};
      stopAssistantSpeech();
    }
    const showAlerts = enabled && state.settings.assistantAlertsEnabled !== false;
    $('assistantPanel').classList.toggle('hidden', !enabled || !assistantState.expanded);
    $('assistantBubble').classList.toggle('hidden', !showAlerts || !assistantState.current || assistantState.expanded);
    $('assistantLauncher').setAttribute('aria-expanded', String(assistantState.expanded));
    $('assistantBadge').classList.toggle('hidden', !showAlerts || assistantState.history.length === 0);
    $('assistantContext').textContent = assistantContextText();
    if (assistantState.current) {
      $('assistantBubbleTitle').textContent = assistantState.current.title;
      $('assistantBubbleBody').textContent = assistantState.current.body;
      $('assistantBubbleAction').textContent = assistantState.current.label;
    }
    const history = $('assistantHistory');
    // History updates only when notices change; avoid replacing focused buttons on polls.
    const keys = assistantState.history.map(x=>x.key).join('|');
    if (history.dataset.keys !== keys) {
      history.dataset.keys = keys;
      history.replaceChildren();
      if (!assistantState.history.length) {
        const row = document.createElement('p'); row.className='muted'; row.textContent='Hiện chưa có lưu ý.'; history.appendChild(row);
      }
      for (const tip of assistantState.history) {
        const row=document.createElement('div');row.className='assistant-history-item';
        const title=document.createElement('strong');title.textContent=tip.title;
        const body=document.createElement('p');body.textContent=tip.body;
        const btn=document.createElement('button');btn.className='btn btn-secondary btn-sm';btn.textContent=tip.label;
        btn.addEventListener('click',()=>assistantGo(tip.action));
        row.append(title,body,btn);history.appendChild(row);
      }
    }
  }
  function assistantNotify(tip) {
    if (!assistantEnabled() || !assistantRules || $('quickTipsDialog')?.open) return;
    const now=Date.now();
    if (!assistantRules.shouldNotify(tip,true,state.settings.assistantAlertsEnabled !== false,now,assistantState.last)) return;
    assistantState.last.set(tip.key,now);
    assistantState.history=[tip,...assistantState.history.filter(x=>x.key!==tip.key)].slice(0,8);
    assistantState.current=tip;
    clearTimeout(assistantState.timer);
    assistantState.timer=setTimeout(()=>{assistantState.current=null;renderAssistant();},14000);
    renderAssistant();
    speakAssistant(tip);
  }
  function assistantGo(action) {
    assistantState.current=null;assistantState.expanded=false;renderAssistant();
    if (action==='studio') $('navStudioBtn').click();
    else if (action==='provider' || action==='stt' || action==='settings') {
      $('navSettingsBtn').click();
      document.querySelector(`[data-stab="${action==='stt'?'stt':action==='settings'?'prompt':'llm'}"]`)?.click();
      if(action==='settings') $('assistantEnabled').scrollIntoView({block:'nearest'});
    } else if (action==='meeting' && state.currentMeeting) showView('viewMeeting');
  }
  function observeAssistantContext() {
    if (!assistantEnabled()) return;
    renderAssistant();
    if (activeViewId()==='viewStudio' && !state.isRecording && state.settings.quickGuideCompleted &&
        state.settings.activeSttProvider==='LocalWhisper' && !state.settings.localWhisperModelPath &&
        !state.whisperModels.some(m=>m.isDownloaded)) assistantNotify(assistantRules.tips.model);
  }
  function observeAssistantRecorder(st) {
    if (!assistantEnabled()) return;
    if (st.isRecording) stopAssistantSpeech();
    const observed=assistantRules.observeRecording(st,assistantState.silentFrom);
    assistantState.silentFrom=observed.silentFrom;
    assistantState.sourceObservation=assistantRules.observeSources(st,assistantState.sourceObservation);
    if (observed.tip) assistantNotify(observed.tip);
    else if (assistantState.sourceObservation.tip) assistantNotify(assistantState.sourceObservation.tip);
    if (assistantState.expanded) renderAssistant();
  }
  function renderAssistantSettings() {
    if (!state.settings || !$('assistantEnabled')) return;
    const enabled=state.settings.assistantEnabled!==false;
    $('assistantEnabled').checked=enabled;
    $('assistantAlerts').checked=state.settings.assistantAlertsEnabled!==false;
    $('assistantVoice').checked=!!state.settings.assistantVoiceEnabled;
    $('assistantAlerts').disabled=!enabled||assistantState.saving;
    $('assistantVoice').disabled=!enabled||assistantState.saving;
    $('assistantEnabled').disabled=assistantState.saving;
    $('assistantVoiceStatus').textContent=localAssistantVoice() ? 'Dùng giọng tiếng Việt có sẵn trên Windows; không đọc khi ghi âm.' : 'Chưa thấy giọng tiếng Việt offline trên máy. Trợ lý vẫn hiện chữ.';
    renderAssistant();
  }
  async function saveAssistantPreferences() {
    if(assistantState.saving) return;
    $('saveAllSettingsBtn').disabled=true;
    const requested={enabled:$('assistantEnabled').checked,alerts:$('assistantAlerts').checked,voice:$('assistantVoice').checked};
    assistantState.saving=true;
    $('assistantEnabled').disabled=$('assistantAlerts').disabled=$('assistantVoice').disabled=true;
    try {
      const r=await api('/api/settings/assistant',{method:'POST',body:JSON.stringify(requested)});
      state.settings.assistantEnabled=r.enabled;
      state.settings.assistantAlertsEnabled=r.alerts;
      state.settings.assistantVoiceEnabled=r.voice;
      if(!r.enabled||!r.voice) stopAssistantSpeech();
      if(!r.enabled||!r.alerts) assistantState.current=null;
    } catch(err) {toast('Không lưu được cài đặt trợ lý: '+err.message,'error');}
    finally {assistantState.saving=false;$('saveAllSettingsBtn').disabled=false;renderAssistantSettings();}
  }

  // ---------- API HELPERS ----------
  const launchSession = new URLSearchParams(location.hash.slice(1)).get('session');
  if (launchSession && /^[A-F0-9]{64}$/.test(launchSession)) {
    sessionStorage.setItem('meetingai.session', launchSession);
    history.replaceState(null, '', location.pathname + location.search);
  }
  const sessionToken = sessionStorage.getItem('meetingai.session') || '';
  async function api(url, options = {}) {
    const res = await fetch(url, {
      ...options,
      headers: { 'Content-Type': 'application/json', ...(options.headers || {}), 'X-MeetingAI-Session': sessionToken }
    });
    const text = await res.text();
    let data = {};
    try { data = text ? JSON.parse(text) : {}; } catch { data = { raw: text }; }
    if (!res.ok || (data.ok === false && data.error)) {
      throw new Error(data.error || `HTTP ${res.status}`);
    }
    return data;
  }

  function toast(message, type = 'info') {
    const container = $('toastContainer');
    const el = document.createElement('div');
    el.className = `toast toast-${type}`;
    el.textContent = message;
    container.appendChild(el);
    setTimeout(() => el.remove(), 4500);
    if (type==='error' && assistantRules) assistantNotify(assistantRules.fromError(message));
  }

  function formatTime(totalSec) {
    const sec = Math.max(0, Math.floor(totalSec || 0));
    const h = Math.floor(sec / 3600);
    const m = Math.floor((sec % 3600) / 60);
    const s = sec % 60;
    return [h, m, s].map((v) => String(v).padStart(2, '0')).join(':');
  }

  function formatShortTime(totalSec) {
    const sec = Math.max(0, Math.floor(totalSec || 0));
    const h = Math.floor(sec / 3600);
    const m = Math.floor((sec % 3600) / 60);
    const s = sec % 60;
    return h > 0
      ? `${String(h).padStart(2, '0')}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`
      : `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
  }

  function formatDate(iso) {
    if (!iso) return '';
    const d = new Date(iso);
    return d.toLocaleString('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  }

  function escapeHtml(str) {
    return String(str || '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function renderMarkdown(md) {
    if (!md || !md.trim()) {
      return `
        <div class="empty-summary-box">
          <div class="empty-summary-title">Chưa có bản tóm tắt cho cuộc họp này</div>
          <p class="muted" style="margin:0;">
            Bạn có thể tạo biên bản tức thì <strong>100% nội bộ trên máy (không cần API Key)</strong>, hoặc dùng <strong>ChatGPT / Gemini / Claude</strong> nếu đã cấu hình API.
          </p>
          <div class="btn-row" style="margin-top:6px;">
            <button type="button" class="btn btn-offline btn-sm" data-empty-offline="1">⚡ Tóm tắt Nội bộ ngay (Không API)</button>
            <button type="button" class="btn btn-primary btn-sm" data-empty-ai="1">Chạy Tóm tắt AI</button>
          </div>
        </div>
      `;
    }
    const lines = md.replace(/\r\n/g, '\n').split('\n');
    let html = '';
    let openList = null;
    let inTable = false;

    const closeList = () => {
      if (openList) {
        html += `</${openList}>`;
        openList = null;
      }
    };

    const inline = (t) => escapeHtml(t)
      .replace(/\*\*(.+?)\*\*/g, '<strong>$1</strong>')
      .replace(/\*(.+?)\*/g, '<em>$1</em>')
      .replace(/`([^`]+)`/g, '<code>$1</code>');

    for (const raw of lines) {
      const t = raw.trim();
      if (t.startsWith('|') && t.endsWith('|')) {
        closeList();
        if (/^\|[\s\-:|]+\|$/.test(t)) continue;
        const cells = t.slice(1, -1).split('|').map((c) => inline(c.trim()));
        if (!inTable) {
          html += '<table><thead><tr>' + cells.map((c) => `<th>${c}</th>`).join('') + '</tr></thead><tbody>';
          inTable = true;
        } else {
          html += '<tr>' + cells.map((c) => `<td>${c}</td>`).join('') + '</tr>';
        }
        continue;
      }
      if (inTable) { html += '</tbody></table>'; inTable = false; }

      if (t === '---' || t === '***' || t === '___') {
        closeList();
        html += '<hr/>';
      } else if (t.startsWith('> ')) {
        closeList();
        html += `<blockquote>${inline(t.slice(2))}</blockquote>`;
      } else if (t.startsWith('### ')) {
        closeList();
        html += `<h3>${inline(t.slice(4))}</h3>`;
      } else if (t.startsWith('## ')) {
        closeList();
        html += `<h2>${inline(t.slice(3))}</h2>`;
      } else if (t.startsWith('# ')) {
        closeList();
        html += `<h1>${inline(t.slice(2))}</h1>`;
      } else if (t.startsWith('- ') || t.startsWith('* ')) {
        if (openList !== 'ul') { closeList(); html += '<ul>'; openList = 'ul'; }
        html += `<li>${inline(t.slice(2))}</li>`;
      } else if (/^\d+\.\s+/.test(t)) {
        if (openList !== 'ol') { closeList(); html += '<ol>'; openList = 'ol'; }
        html += `<li>${inline(t.replace(/^\d+\.\s+/, ''))}</li>`;
      } else if (!t) {
        closeList();
      } else {
        closeList();
        html += `<p>${inline(t)}</p>`;
      }
    }
    closeList();
    if (inTable) html += '</tbody></table>';
    return html;
  }

  // ---------- LIVE WAVEFORM CANVAS ----------
  function drawWaveform(sysLevel = 0, micLevel = 0, active = false) {
    const canvas = $('waveformCanvas');
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    const w = canvas.width;
    const h = canvas.height;

    if (active) {
      state.waveformHistory.push({ sys: sysLevel, mic: micLevel });
      if (state.waveformHistory.length > 64) state.waveformHistory.shift();
    } else {
      state.waveformHistory.push({ sys: 0, mic: 0 });
      if (state.waveformHistory.length > 64) state.waveformHistory.shift();
    }

    ctx.clearRect(0, 0, w, h);

    // Center baseline
    const mid = h / 2;
    ctx.strokeStyle = 'rgba(148, 163, 184, 0.18)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.moveTo(0, mid);
    ctx.lineTo(w, mid);
    ctx.stroke();

    const barCount = state.waveformHistory.length;
    const step = w / barCount;
    const barW = Math.max(3, step - 3);

    for (let i = 0; i < barCount; i++) {
      const sample = state.waveformHistory[i];
      const x = i * step + 1.5;

      // System audio (upper cyan-blue bar)
      const sysH = Math.max(2, sample.sys * (mid - 6));
      ctx.fillStyle = active ? 'rgba(56, 189, 248, 0.85)' : 'rgba(148, 163, 184, 0.2)';
      ctx.fillRect(x, mid - sysH, barW, sysH);

      // Microphone audio (lower emerald bar)
      const micH = Math.max(2, sample.mic * (mid - 6));
      ctx.fillStyle = active ? 'rgba(16, 185, 129, 0.85)' : 'rgba(148, 163, 184, 0.14)';
      ctx.fillRect(x, mid + 1, barW, micH);
    }
  }

  // ---------- NAVIGATION ----------
  let meetingOpenSerial = 0;
  function showView(viewId) {
    if (viewId !== 'viewMeeting') meetingOpenSerial++;
    ['viewStudio', 'viewMeeting', 'viewSettings', 'viewHelp'].forEach((id) => {
      $(id).classList.toggle('hidden', id !== viewId);
    });
    if (viewId !== 'viewMeeting') {
      document.querySelectorAll('.meeting-item.active').forEach((el) => el.classList.remove('active'));
    }
    queueMicrotask(observeAssistantContext);
  }

  function activeViewId() {
    if (!$('viewHelp').classList.contains('hidden')) return 'viewHelp';
    if (!$('viewSettings').classList.contains('hidden')) return 'viewSettings';
    if (!$('viewMeeting').classList.contains('hidden')) return 'viewMeeting';
    return 'viewStudio';
  }

  // ---------- BOOTSTRAP ----------
  async function loadBuildInfo() {
    try {
      const response = await fetch('/build-info.json', {cache: 'no-store'});
      if (!response.ok) throw Error('Version not available');
      const info = await response.json();
      $('buildVersionBadge').textContent = info.version ? 'v' + info.version : 'TEST';
      $('helpVersion').textContent = info.version || 'Chưa xác định';
      $('helpChannel').textContent = info.channel || 'TEST';
      $('helpSourceCommit').textContent = info.sourceCommit || 'Build cục bộ chưa gắn commit';
      const stamp = new Date(info.buildTimestampUtc || '');
      $('helpBuildTime').textContent = Number.isNaN(stamp.getTime()) ? 'Chưa có thời gian build xác minh' : new Intl.DateTimeFormat('vi-VN',{dateStyle:'short',timeStyle:'medium'}).format(stamp) + ' (Giờ máy)';
    } catch {
      $('helpVersion').textContent = 'Chưa xác định';
      $('helpBuildTime').textContent = 'Chưa xác định';
      $('helpSourceCommit').textContent = 'Chưa xác định';
    }
  }

  const quickTips = [
    { title: 'Tải Whisper Offline một lần', image: '02-whisper.png', text: 'Vào Cài đặt AI & API Key → Chuyển tiếng sang Text → Whisper Offline. Chọn Tải model ở Whisper Small (hoặc Base nếu máy yếu). Không cần nhập Model STT whisper-1 để dùng offline.' },
    { title: 'Ghi âm hoặc nhập file', image: '01-studio.png', text: 'Ghi âm cuộc họp mới, chọn Loa + Micro và kiểm tra mức âm. Hoặc Nhập Audio khi đã ghi âm trên điện thoại. Chỉ ghi âm khi có quyền.' },
    { title: 'Chọn nhận diện và AI tóm tắt', image: '03-provider.png', text: 'Chọn Whisper Offline + Nội bộ Offline để giữ dữ liệu trên máy. Hoặc chọn AI tóm tắt Gemini nếu được phép gửi phần lời thoại lên dịch vụ. Chọn mẫu biên bản Phan Vũ (dự thảo).' },
    { title: 'Nghe lại, chỉnh và xác minh lời thoại', image: '04-transcript.png', text: 'Mở Lời thoại, bấm mốc thời gian để nghe lại khi có audio. Sửa tên người nói và đánh dấu Cần xác minh. Không xem nhãn AI là danh tính đã xác thực.' },
    { title: 'Kiểm tra bản tóm tắt', image: '05-summary.png', text: 'Bấm Xử lý cục bộ hoặc chọn AI. Đối chiếu kết luận, đầu việc, người phụ trách và hạn chót. Nếu sửa lời thoại, tạo lại biên bản.' },
    { title: 'Xuất và lưu biên bản', image: '06-export.png', text: 'Chọn Xuất biên bản → Word, PDF, Excel hoặc định dạng phù hợp. Kiểm tra nội dung và xác nhận trước khi phát hành.' }
  ];
  let quickTipsStep = 0;
  let quickTipsFinishing = false;
  function renderQuickTips() {
    const tip = quickTips[quickTipsStep];
    $('quickTipsTitle').textContent = tip.title;
    $('quickTipsDescription').textContent = tip.text;
    $('quickTipsCounter').textContent = (quickTipsStep + 1) + ' / ' + quickTips.length;
    $('quickTipsImage').classList.remove('zoomed');
    $('quickTipsImage').src = '/guide/' + tip.image;
    $('quickTipsBack').disabled = quickTipsStep === 0;
    $('quickTipsNext').textContent = quickTipsStep === quickTips.length - 1 ? 'Bắt đầu dùng' : 'Tiếp theo';
  }
  function openQuickTips() {
    const dialog = $('quickTipsDialog');
    if (dialog.open) return;
    quickTipsStep = 0;
    renderQuickTips();
    dialog.showModal();
  }
  async function finishQuickTips() {
    if (quickTipsFinishing) return;
    quickTipsFinishing = true;
    $('quickTipsSkip').disabled = true;
    $('quickTipsNext').disabled = true;
    try {
      if (state.settings && !state.settings.quickGuideCompleted) {
        await api('/api/settings/quick-guide-complete', {method:'POST'});
        state.settings.quickGuideCompleted = true;
      }
    } catch {
      toast('Chưa lưu được trạng thái hướng dẫn; có thể hiện lại vào lần mở sau.', 'error');
    } finally {
      $('quickTipsDialog').close();
      $('quickTipsSkip').disabled = false;
      $('quickTipsNext').disabled = false;
      quickTipsFinishing = false;
      observeAssistantContext();
    }
  }

  async function bootstrap() {
    loadBuildInfo();
    await api('/api/session', { method: 'POST' });
    const data = await api('/api/bootstrap');
    state.settings = data.settings;
    state.providers = data.providers || [];
    state.templates = data.templates || [];
    state.outputDevices = data.outputDevices || [];
    state.inputDevices = data.inputDevices || [];
    state.whisperModels = data.whisperModels || [];
    state.meetings = data.meetings || [];
    state.editingProvider = state.settings.activeLlmProvider || 'OfflineBuiltIn';
    state.quickSelectedProvider = state.settings.activeLlmProvider || 'OfflineBuiltIn';
    state.recMode = state.settings.recordingMode || 'Both';
    $('quickSttLanguage').value = state.settings.sttLanguage || 'auto';

    applyTheme(state.settings.theme || 'dark');
    populateDevices();
    populateTemplates();
    renderMeetingsList();
    if (data.recoveredRecordingCount > 0) {
      assistantNotify(assistantRules.tips.recovery);
      toast(`Đã khôi phục ${data.recoveredRecordingCount} bản ghi bị gián đoạn. Xem trong lịch sử cuộc họp.`, 'success');
    }
    renderSettingsUi();
    updateTopBadges();
    updateOnboardingBanner();
    updateDetectedApp(data.detectedMeetingApp);
    updateRecorderUi(data.recorderStatus);
    drawWaveform(0, 0, false);

    if (data.whisperDownload && data.whisperDownload.isDownloading) {
      startWhisperDownloadPolling();
    }

    if (state.pollTimer) clearInterval(state.pollTimer);
    state.pollTimer = setInterval(pollRecorderStatus, 220);
    if (!state.settings.quickGuideCompleted && !state.isRecording) openQuickTips();
    else observeAssistantContext();
  }

  function applyTheme(theme) {
    document.documentElement.setAttribute('data-theme', theme);
  }

  function updateOnboardingBanner() {
    const s = state.settings;
    const banner = $('onboardingBanner');
    if (!s || !banner) return;
    const pId = s.activeLlmProvider;
    const isLocal = pId === 'OfflineBuiltIn' || pId === 'Ollama' || pId === 'CustomOpenAI';
    const hasKey = !!(s.providers && s.providers[pId] && s.providers[pId].apiKey);
    banner.classList.toggle('hidden', isLocal || hasKey);
  }

  function updateTopBadges() {
    const s = state.settings;
    if (!s) return;
    const pId = s.activeLlmProvider || 'OfflineBuiltIn';
    const pName = (state.providers.find((p) => p.id === pId) || {}).name || pId;
    const pCfg = (s.providers && s.providers[pId]) || {};
    const model = pCfg.selectedModel || '';

    if (pId === 'OfflineBuiltIn') {
      $('llmBadge').textContent = 'AI: Nội bộ Offline (Không API)';
      $('llmBadge').className = 'chip chip-success';
      $('activeAiBadge').textContent = 'Nội bộ Offline · Không cần API Key';
    } else {
      $('llmBadge').textContent = `AI: ${pName} (${model})`;
      $('llmBadge').className = 'chip chip-accent';
      $('activeAiBadge').textContent = `${pName} · ${model || 'Chưa chọn model'}`;
    }

    const sttLabels = {
      OpenAIWhisper: 'OpenAI Whisper',
      GroqWhisper: 'Groq Whisper',
      GeminiAudio: 'Gemini Audio',
      LocalWhisper: 'Whisper Offline',
      CustomOpenAIWhisper: 'Custom STT'
    };
    $('sttBadge').textContent = `STT: ${sttLabels[s.activeSttProvider] || s.activeSttProvider}`;
  }

  function updateDetectedApp(appName) {
    const pill = $('detectedAppPill');
    if (appName) {
      $('detectedAppText').textContent = `Phát hiện: ${appName}`;
      pill.classList.remove('hidden');
    } else {
      pill.classList.add('hidden');
    }
  }

  // ---------- AUDIO DEVICES & RECORDER ----------
  function populateDevices(preserveSelection=false) {
    const outSel = $('outputDeviceSelect'), inSel = $('micDeviceSelect');
    function populate(select, devices, saved, label) {
      const selected=preserveSelection?select.value:(saved||'');
      select.replaceChildren();
      const def=document.createElement('option');def.value='';def.textContent=label;select.appendChild(def);
      for (const d of devices) {
        const opt=document.createElement('option');opt.value=d.id;opt.textContent=d.isDefault?`★ ${d.name} (Mặc định)`:d.name;select.appendChild(opt);
      }
      if (selected && !devices.some(d=>d.id===selected)) {
        const missing=document.createElement('option');missing.value=selected;missing.textContent='Thiết bị đã chọn không còn khả dụng — chọn lại';select.appendChild(missing);
      }
      select.value=selected;
    }
    populate(outSel,state.outputDevices,state.settings?.selectedOutputDeviceId,'Loa mặc định (Windows)');
    populate(inSel,state.inputDevices,state.settings?.selectedMicDeviceId,'Micro mặc định (Windows)');

    document.querySelectorAll('#recModeGroup .seg-btn').forEach((btn) => {
      btn.classList.toggle('active', btn.dataset.mode === state.recMode);
    });
    const sysGain = Math.round((state.settings?.systemGain ?? 1.0) * 100);
    const micGain = Math.round((state.settings?.micGain ?? 1.15) * 100);
    $('systemGainRange').value = sysGain;
    $('systemGainValue').textContent = `${sysGain}%`;
    $('micGainRange').value = micGain;
    $('micGainValue').textContent = `${micGain}%`;
    $('autoProcessCheckbox').checked = state.settings?.autoSummarizeAfterTranscribe ?? true;
  }

  function pushLiveGainsIfRecording() {
    if (!state.isRecording) return;
    clearTimeout(state.gainTimer);
    state.gainTimer = setTimeout(() => {
      api('/api/recorder/gains', {
        method: 'POST',
        body: JSON.stringify({
          systemGain: Number($('systemGainRange').value) / 100,
          micGain: Number($('micGainRange').value) / 100
        })
      }).catch(() => {});
    }, 80);
  }

  let pollCounter = 0;
  async function pollRecorderStatus() {
    pollCounter++;
    if (!state.isRecording && pollCounter % 14 !== 0) return;

    try {
      const st = await api('/api/recorder/status');
      updateRecorderUi(st);
      if (st.detectedMeetingApp !== undefined) {
        updateDetectedApp(st.detectedMeetingApp);
      }
    } catch { /* ignore transient poll errors */ }
  }

  let audioCheckProgress={}, activeAudioCheckPath=null;
  const sourceLabels={idle:'Chưa thu',disabled:'Không chọn',paused:'Tạm dừng',failed:'Không hoạt động',signal:'Có tín hiệu',quiet:'Chưa thấy tín hiệu'};
  function updateSourceStatus(st) {
    const active=!!st.isRecording;
    $('audioSourceStates').classList.toggle('hidden',!active);
    for (const [source,id,label] of [['system','systemSourceState','Loa'],['mic','micSourceState','Micro']]) {
      const el=$(id), status=assistantRules.sourceState(st,source);
      el.textContent=label+': '+sourceLabels[status];el.dataset.state=status;
      const name=source==='system'?st.systemDeviceName:st.micDeviceName;
      el.title=name||label;
    }
    const test=active && st.isAudioCheck;
    $('audioCheckPanel').classList.toggle('hidden',!test);
    $('audioCheckBtn').classList.toggle('hidden',active);
    $('liveCaptionCheckbox').disabled=test;
    if (!test) {audioCheckProgress={};activeAudioCheckPath=null;return;}
    if(activeAudioCheckPath!==st.activeFilePath) {audioCheckProgress={};activeAudioCheckPath=st.activeFilePath;}
    audioCheckProgress=assistantRules.stepAudioCheck(st,audioCheckProgress);
    const phase=audioCheckProgress.phase;
    $('audioCheckInstruction').textContent=st.hasRecordingFault?'Nguồn thu bị gián đoạn. Dừng và lưu phần đã ghi.':st.isPaused?'Tạm dừng kiểm tra.':phase==='system'?'Bước Loa: phát âm thử từ Teams/Zoom, giữ im lặng.':phase==='mic'?'Bước Micro: tắt tiếng loa, nói một câu ngắn.':'Kiểm tra đủ thời gian. Bấm Dừng & Lưu rồi nghe lại.';
    const detail=(source,seen,name,label)=>{
      const status=assistantRules.sourceState(st,source);
      if(status==='disabled')return label+': Không chọn';
      return label+' — '+(name||'Chưa xác định thiết bị')+' · '+(status==='failed'?'Không hoạt động':seen?'Đã thấy tín hiệu':sourceLabels[status]);
    };
    $('audioCheckSystem').textContent=detail('system',audioCheckProgress.systemSeen,st.systemDeviceName,'Loa');
    $('audioCheckMic').textContent=detail('mic',audioCheckProgress.micSeen,st.micDeviceName,'Micro');
  }

  function updateRecorderUi(st) {
    if (!st) return;
    state.isRecording = !!st.isRecording || !!st.hasPendingSave;
    state.isPaused = !!st.isPaused;
    observeAssistantRecorder(st);
    updateSourceStatus(st);

    const caption = st.liveCaption;
    if (state.isRecording && caption) {
      $('liveCaptionCheckbox').checked = caption.state !== 'off';
      $('liveCaptionPanel').classList.toggle('hidden', caption.state === 'off');
      $('liveCaptionText').textContent = caption.text || '';
      $('liveCaptionTime').textContent = caption.text ? formatTime(caption.startSeconds || 0) : '';
      $('liveCaptionStatus').textContent = caption.message || '';
    } else if (!state.isRecording) {
      $('liveCaptionPanel').classList.add('hidden');
    }
    const formatted = formatTime(st.elapsedSeconds || 0);
    $('recTimer').textContent = formatted;
    $('miniRecTimer').textContent = formatted;

    $('startRecBtn').classList.toggle('hidden', state.isRecording);
    $('pauseRecBtn').classList.toggle('hidden', !state.isRecording || state.isPaused || !!st.hasRecordingFault);
    $('resumeRecBtn').classList.toggle('hidden', !state.isRecording || !state.isPaused || !!st.hasRecordingFault);
    $('stopRecBtn').classList.toggle('hidden', !state.isRecording);
    $('miniRecIndicator').classList.toggle('hidden', !st.isRecording || !!st.hasRecordingFault);

    const sysLvl = st.systemLevel || 0;
    const micLvl = st.micLevel || 0;
    $('sysVuBar').style.width = `${Math.min(100, Math.round(sysLvl * 100))}%`;
    $('micVuBar').style.width = `${Math.min(100, Math.round(micLvl * 100))}%`;
    drawWaveform(sysLvl, micLvl, !!st.isRecording && !state.isPaused && !st.hasRecordingFault);

    const badge = $('recLiveBadge');
    if (state.isRecording) {
      badge.textContent = st.hasPendingSave ? 'Chưa lưu' : st.hasRecordingFault ? 'Thu âm gián đoạn' : (state.isPaused ? 'Tạm dừng' : st.isAudioCheck ? '● Đang ghi thử' : '● Đang ghi âm');
      badge.classList.toggle('recording', !state.isPaused && !st.hasRecordingFault);
      $('recStateText').textContent = state.isPaused && !st.hasRecordingFault
        ? 'Đã tạm dừng ghi âm — bấm Tiếp tục để ghi tiếp'
        : (st.warningMessage || 'Đang thu âm song song & tự động lưu đĩa mỗi 5 giây...');
    } else {
      badge.textContent = 'Sẵn sàng';
      badge.classList.remove('recording');
      $('recStateText').textContent = 'Bấm Bắt đầu ghi âm khi cuộc họp bắt đầu';
    }
  }

  async function startRecording(isAudioCheck=false) {
    if (assistantState.starting) return;
    assistantState.starting=true;
    const wasSpeaking=!!window.speechSynthesis?.speaking;
    stopAssistantSpeech();
    try {
      if (wasSpeaking) await new Promise(resolve=>setTimeout(resolve,300));
      const body = {
        title: $('recTitleInput').value.trim(),
        mode: state.recMode,
        isAudioCheck: isAudioCheck===true,
        liveCaptionEnabled: isAudioCheck!==true && $('liveCaptionCheckbox').checked,
        outputDeviceId: $('outputDeviceSelect').value || '',
        micDeviceId: $('micDeviceSelect').value || '', 
        systemGain: Number($('systemGainRange').value) / 100,
        micGain: Number($('micGainRange').value) / 100
      };
      const res = await api('/api/recorder/start', { method: 'POST', body: JSON.stringify(body) });
      updateRecorderUi(res.status);
      toast(`Đang ghi âm: ${res.title}`, 'success');
    } catch (err) {
      toast(`Không thể bắt đầu ghi âm: ${err.message}`, 'error');
    } finally {assistantState.starting=false;}
  }

  let stopRequestPending = false;
  async function stopRecording() {
    if (stopRequestPending) return;
    stopRequestPending = true;
    let ownsStopRequest = true;
    $('stopRecBtn').disabled = true;
    try {
      const res = await api('/api/recorder/stop', { method: 'POST' });
      stopRequestPending = false;
      ownsStopRequest = false;
      $('stopRecBtn').disabled = false;
      updateRecorderUi({ isRecording: false, isPaused: false, elapsedSeconds: 0, systemLevel: 0, micLevel: 0 });
      if (!res.meeting?.isAudioCheck) {
        $('recTitleInput').value = '';
        $('liveCaptionCheckbox').checked = false;
      }
      await reloadMeetingsList();
      if (res.meeting) {
        const opened = await openMeeting(res.meeting.id);
        if (res.silentWarning) {
          toast(res.silentWarning, 'error');
        } else if (res.meeting.isAudioCheck) {
          toast(res.qualityWarning || 'Đã lưu bản ghi kiểm tra. Anh nghe lại để đối chiếu hai nguồn.', res.qualityWarning ? 'info' : 'success');
        } else {
          toast('Đã lưu bản ghi cuộc họp!', 'success');
          if (opened && sameMeeting(res.meeting.id) && $('autoProcessCheckbox').checked) {
            await runAiJob('pipeline');
          }
        }
      }
    } catch (err) {
      toast(`Lỗi dừng ghi âm: ${err.message}`, 'error');
      try { updateRecorderUi(await api('/api/recorder/status')); } catch { /* next polling cycle retries */ }
    } finally { if (ownsStopRequest) { stopRequestPending = false; $('stopRecBtn').disabled = false; } }
  }

  // ---------- MEETINGS LIST & WORKSPACE ----------
  let meetingListSerial = 0;
  async function reloadMeetingsList(query = '') {
    const q = query || $('searchMeetingsInput').value.trim();
    const serial = ++meetingListSerial;
    const url = q ? `/api/meetings?q=${encodeURIComponent(q)}` : '/api/meetings';
    const meetings = await api(url);
    if (serial !== meetingListSerial || q !== $('searchMeetingsInput').value.trim()) return;
    state.meetings = meetings;
    renderMeetingsList();
  }

  function sameMeeting(id) {
    return state.currentMeeting?.id === id && activeViewId() === 'viewMeeting';
  }

  function updateMeetingSnapshot(meeting, render = false) {
    if (!meeting) return;
    // Update the visible history entry from the authoritative response.
    meetingListSerial++;
    const index = state.meetings.findIndex(m => m.id === meeting.id);
    if (index >= 0 && (!state.meetings[index].updatedAt || meeting.updatedAt >= state.meetings[index].updatedAt))
      state.meetings[index] = meeting;
    if (state.currentMeeting?.id === meeting.id && (!state.currentMeeting.updatedAt || meeting.updatedAt >= state.currentMeeting.updatedAt)) {
      const notesDraft = $('meetingNotesEditor').value;
      const keepNotes = notesDraft !== (state.currentMeeting.notes || '') && notesDraft !== (meeting.notes || '');
      state.currentMeeting = meeting;
      if (render && sameMeeting(meeting.id)) {
        renderCurrentMeeting();
        if (keepNotes) $('meetingNotesEditor').value = notesDraft;
      }
    }
    renderMeetingsList();
  }

  function renderMeetingsList() {
    const list = $('meetingsList');
    const countEl = $('meetingsCount');
    if (countEl) countEl.textContent = state.meetings?.length ? `${state.meetings.length}` : '0';

    if (!state.meetings || state.meetings.length === 0) {
      list.innerHTML = '<div class="muted" style="padding:14px 8px;">Chưa có cuộc họp nào. Bấm <strong>Ghi âm cuộc họp mới</strong>, <strong>Nhập ghi âm</strong> hoặc <strong>Dán văn bản</strong>.</div>';
      return;
    }

    list.innerHTML = '';
    state.meetings.forEach((m) => {
      const item = document.createElement('button');
      item.className = 'meeting-item' + (sameMeeting(m.id) ? ' active' : '');
      const statusMap = {
        Completed: { text: 'Đã tóm tắt', cls: 'done' },
        Transcribed: { text: 'Có lời thoại', cls: '' },
        Transcribing: { text: 'Đang chuyển text', cls: 'busy' },
        Summarizing: { text: 'Đang tóm tắt', cls: 'busy' },
        Error: { text: 'Cần kiểm tra', cls: 'err' },
        Recorded: { text: 'Đã ghi âm', cls: '' }
      };
      const st = m.status === 'Completed' && m.summaryNeedsReview ? { text: 'Cần cập nhật', cls: 'review' } : (statusMap[m.status] || { text: m.status, cls: '' });
      item.title = m.title || '';

      item.innerHTML = `
        <div class="meeting-item-title">${escapeHtml(m.title)}</div>
        <div class="meeting-item-meta">
          <span>${escapeHtml(m.detectedApp || 'Cuộc họp')}</span>
          <span class="status-tag ${st.cls}">${st.text}</span>
        </div>
        <div class="meeting-item-meta">
          <span>${formatDate(m.createdAt)}</span>
          <span>${m.durationSeconds > 0 ? formatShortTime(m.durationSeconds) : ''}</span>
        </div>
      `;
      item.addEventListener('click', () => openMeeting(m.id));
      list.appendChild(item);
    });
  }

  function hasUnsavedMeetingEdits() {
    const m = state.currentMeeting;
    if (!m) return false;
    return (!$('summaryEditor').classList.contains('hidden') && $('summaryEditor').value !== (m.summaryMarkdown || '')) ||
      (!$('transcriptEditor').classList.contains('hidden') && $('transcriptEditor').value !== (m.fullTranscript || '')) ||
      $('meetingNotesEditor').value !== (m.notes || '');
  }

  async function openMeeting(meetingId) {
    if (hasUnsavedMeetingEdits()) {
      if (state.currentMeeting.id === meetingId) { showView('viewMeeting'); return true; }
      if (!confirm('Cuộc họp đang có thay đổi chưa lưu. Bỏ thay đổi để mở cuộc họp khác?')) return false;
    }
    const serial = ++meetingOpenSerial;
    let m;
    try { m = await api(`/api/meetings/${encodeURIComponent(meetingId)}`); }
    catch (error) { if (serial === meetingOpenSerial) toast(error.message, 'error'); return false; }
    if (serial !== meetingOpenSerial) return false;
    state.currentMeeting = m;
    showView('viewMeeting');
    state.activeJobId = null;
    setJobProgress(false);
    $('chatSendBtn').disabled = state.pendingChats.has(meetingId);
    renderMeetingsList();
    renderCurrentMeeting();

    try {
      const aj = await api(`/api/meetings/${encodeURIComponent(meetingId)}/active-job`);
      if (serial !== meetingOpenSerial) return false;
      if (aj && aj.active && aj.job) {
        if (state.activeJobId !== aj.job.jobId) {
          state.activeJobId = aj.job.jobId;
          setJobProgress(true, aj.job.message || 'Đang xử lý...');
          pollJobUntilDone(aj.job.jobId);
        } else {
          setJobProgress(true, aj.job.message || 'Đang xử lý...');
        }
      } else {
        setJobProgress(false);
      }
    } catch {
      if (serial === meetingOpenSerial) setJobProgress(false);
    }
    return serial === meetingOpenSerial && sameMeeting(meetingId);
  }

  function renderCurrentMeeting() {
    const m = state.currentMeeting;
    if (!m) return;

    $('meetingTitleInput').value = m.title || '';
    $('meetingTitleInput').title = m.title || '';
    const metaParts = [
      formatDate(m.createdAt),
      m.detectedApp || 'Cuộc họp',
      m.durationSeconds > 0 ? `Thời lượng ${formatShortTime(m.durationSeconds)}` : null,
      m.sttEngineUsed ? `STT: ${m.sttEngineUsed}` : null
    ].filter(Boolean);
    $('meetingMetaLine').textContent = metaParts.join('  •  ');

    // Update 3-step visual stepper
    const hasAudioOrText = !!(m.audioFilePath || (m.fullTranscript && m.fullTranscript.trim()));
    const hasTranscript = !!(m.fullTranscript && m.fullTranscript.trim());
    const hasSummary = !!(m.summaryMarkdown && m.summaryMarkdown.trim());
    $('stepAudio').classList.toggle('done', hasAudioOrText);
    $('stepTranscript').classList.toggle('done', hasTranscript);
    $('stepSummary').classList.toggle('done', hasSummary);

    // Toggle audio-dependent buttons cleanly when text-only meeting
    const hasAudio = !!m.audioFilePath;
    const resumeSummary = !!m.pipelineSummaryPending && hasTranscript;
    $('runPipelineBtn').classList.toggle('hidden', !hasAudio && !resumeSummary);
    $('runPipelineBtn').querySelector('span').textContent = resumeSummary ? 'Tiếp tục tóm tắt' : 'Xử lý & tóm tắt';
    $('runPipelineBtn').title = resumeSummary ? 'Lời thoại đã lưu; không nhận diện lại. Chọn Chuyển lời thoại để làm lại.' : 'Nhận diện rồi tóm tắt';
    $('runTranscribeBtn').classList.toggle('hidden', !hasAudio);

    // Audio player
    const audioBar = $('audioPlayerBar');
    const audioEl = $('meetingAudio');
    if (hasAudio) {
      audioBar.classList.remove('hidden');
      const srcUrl = `/api/meetings/${encodeURIComponent(m.id)}/audio`;
      if (!audioEl.dataset.meetingId || audioEl.dataset.meetingId !== m.id) {
        audioEl.dataset.meetingId = m.id;
        audioEl.src = srcUrl;
      }
      audioEl.playbackRate = state.playbackRate || 1;
    } else {
      audioBar.classList.add('hidden');
      audioEl.pause();
      audioEl.removeAttribute('src');
      audioEl.dataset.meetingId = '';
    }

    const errEl = $('meetingErrorBanner');
    if (m.lastError) {
      $('meetingErrorText').textContent = `Lỗi gần nhất: ${m.lastError}`;
      const showOfflineFallback = hasTranscript || hasAudio;
      $('errorFallbackOfflineBtn').classList.toggle('hidden', !showOfflineFallback);
      errEl.classList.remove('hidden');
    } else {
      errEl.classList.add('hidden');
    }

    syncQuickSelects();

    // Summary tab
    $('summarySourceInfo').textContent = m.summaryModelUsed
      ? `Tạo bởi ${m.summaryProviderUsed} (${m.summaryModelUsed})`
      : 'Chưa có bản tóm tắt';
    $('summaryReviewBadge').classList.toggle('hidden', !m.summaryNeedsReview);
    $('summaryReviewBadge').title = 'Lời thoại đã thay đổi từ lần tạo biên bản.';
    const summaryEl = $('summaryRendered');
    summaryEl.innerHTML = renderMarkdown(m.summaryMarkdown);
    const emptyOffBtn = summaryEl.querySelector('[data-empty-offline]');
    if (emptyOffBtn) emptyOffBtn.addEventListener('click', () => runLocalMeeting());
    const emptyAiBtn = summaryEl.querySelector('[data-empty-ai]');
    if (emptyAiBtn) emptyAiBtn.addEventListener('click', () => runAiJob(hasTranscript ? 'summarize' : 'pipeline'));

    $('summaryEditor').value = m.summaryMarkdown || '';
    summaryEl.classList.remove('hidden');
    $('summaryEditor').classList.add('hidden');
    $('saveSummaryBtn').classList.add('hidden');

    // Transcript tab
    renderTranscriptSegments();
    $('transcriptEditor').value = m.fullTranscript || '';
    $('transcriptSegmentsView').classList.remove('hidden');
    $('transcriptEditor').classList.add('hidden');
    $('saveTranscriptBtn').classList.add('hidden');

    // Chat tab
    renderChatHistory();

    // Notes tab
    $('meetingNotesEditor').value = m.notes || '';
  }

  function highlightRawTextSafe(rawText, rawQuery) {
    if (!rawQuery) return escapeHtml(rawText);
    const escapedRx = rawQuery.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    const rx = new RegExp(`(${escapedRx})`, 'gi');
    return String(rawText || '')
      .split(rx)
      .map((part, idx) => (idx % 2 === 1 ? `<mark class="hl">${escapeHtml(part)}</mark>` : escapeHtml(part)))
      .join('');
  }

  function renderTranscriptSegments() {
    const m = state.currentMeeting;
    const container = $('transcriptSegmentsView');
    const statsEl = $('transcriptStats');
    const filter = ($('transcriptSearchInput').value || '').trim().toLowerCase();

    if (!m) return;

    const wordCount = (m.fullTranscript || '').trim() ? (m.fullTranscript || '').trim().split(/\s+/).length : 0;
    const segCount = m.segments ? m.segments.length : 0;
    if (statsEl) {
      statsEl.textContent = wordCount > 0
        ? `${wordCount.toLocaleString('vi-VN')} từ${segCount > 0 ? ` · ${segCount} đoạn` : ''}`
        : '';
    }

    if (m.segments && m.segments.length > 0) {
      const indexed = m.segments.map((segment, index) => ({segment, index}));
      const filtered = filter
        ? indexed.filter(({segment: s}) => ((s.speaker ? `${s.speaker}: ` : '') + (s.text || '')).toLowerCase().includes(filter))
        : indexed;
      if (filtered.length === 0) {
        container.innerHTML = '<p class="muted">Không tìm thấy đoạn hội thoại nào khớp từ khóa.</p>';
        return;
      }
      container.innerHTML = '';
      filtered.forEach(({segment: seg, index: idx}) => {
        const row = document.createElement('div');
        row.className = 'segment-row';
        row.dataset.start = String(seg.startSeconds || 0);
        row.dataset.end = String(seg.endSeconds || (seg.startSeconds || 0) + 5);
        row.dataset.idx = String(idx);

        const btn = document.createElement('button');
        btn.className = 'seg-time';
        btn.textContent = formatShortTime(seg.startSeconds);
        btn.title = 'Nhấn để phát âm thanh từ mốc này';
        btn.addEventListener('click', () => {
          const audio = $('meetingAudio');
          if (audio && audio.src) {
            audio.currentTime = Math.max(0, seg.startSeconds || 0);
            audio.play().catch(() => {});
          }
        });
        const txt = document.createElement('div');
        txt.className = 'seg-text';
        const fullLine = (seg.speaker ? `${seg.speaker}: ` : '') + (seg.text || '');
        if (filter) {
          txt.innerHTML = highlightRawTextSafe(fullLine, filter);
        } else {
          txt.textContent = fullLine;
        }
        row.appendChild(btn);
        row.appendChild(txt);
        btn.disabled = !m.audioFilePath;
        const controls = document.createElement('div');
        controls.className = 'segment-review-controls';
        const label = document.createElement('span');
        label.textContent = seg.speakerInferred ? 'Nhãn giọng dự kiến' : (seg.speaker || 'Chưa gán người nói');
        if (seg.needsReview) label.textContent += ' · Cần xác minh';
        label.className = 'muted';
        const edit = document.createElement('button');
        edit.className = 'btn btn-secondary btn-xs';
        edit.textContent = 'Người nói';
        edit.addEventListener('click', () => {
          state.speakerEdit = { meeting: m, segment: seg, index: idx };
          $('speakerNameInput').value = seg.speaker || '';
          $('speakerApplyAll').checked = false;
          $('speakerApplyLabel').classList.toggle('hidden', !seg.speaker);
          $('speakerModal').showModal();
          $('speakerNameInput').focus();
        });
        const flag = document.createElement('button');
        flag.className = 'btn btn-secondary btn-xs';
        flag.textContent = seg.needsReview ? 'Bỏ đánh dấu' : 'Cần xác minh';
        flag.addEventListener('click', () => saveSegmentReview(m, seg, seg.speaker || '', !seg.needsReview, false, true, idx));
        controls.append(label, edit, flag);
        row.appendChild(controls);
        container.appendChild(row);
      });
    } else if (m.fullTranscript) {
      container.innerHTML = `<div class="segment-row"><div class="seg-text">${filter ? highlightRawTextSafe(m.fullTranscript, filter) : escapeHtml(m.fullTranscript)}</div></div>`;
    } else {
      container.innerHTML = '<p class="muted">Chưa có bản ghi lời thoại. Bấm <strong>"Chuyển tiếng sang Text"</strong> để chuyển đổi âm thanh sang văn bản.</p>';
    }
  }

  async function saveSegmentReview(meeting, segment, speaker, needsReview, applySameSpeaker, flagOnly = false, index = meeting.segments.indexOf(segment)) {
    if (!sameMeeting(meeting.id)) return;
    if ((!$('summaryEditor').classList.contains('hidden') && $('summaryEditor').value !== (meeting.summaryMarkdown || '')) ||
        (!$('transcriptEditor').classList.contains('hidden') && $('transcriptEditor').value !== (meeting.fullTranscript || ''))) {
      toast('Lưu hoặc bỏ văn bản đang sửa trước khi đánh dấu đoạn thoại.', 'info'); return;
    }
    try {
      const r = await api(`/api/meetings/${encodeURIComponent(meeting.id)}/segment-review`, {
        method: 'POST', body: JSON.stringify({ index, expectedUpdatedAt: meeting.updatedAt,
          speaker, needsReview: !!needsReview, applySameSpeaker, flagOnly })
      });
      updateMeetingSnapshot(r.meeting, true);
      toast('Đã lưu đoạn thoại. Tóm tắt cũ không tự thay đổi; hãy tạo lại nếu cần.', 'success');
    } catch (e) { toast(e.message || 'Không lưu được đoạn thoại.', 'error'); }
  }

  function syncAudioHighlight() {
    const audio = $('meetingAudio');
    if (!audio || audio.paused) return;
    const t = audio.currentTime;
    const rows = document.querySelectorAll('#transcriptSegmentsView .segment-row[data-start]');
    rows.forEach((row) => {
      const start = Number(row.dataset.start);
      const end = Number(row.dataset.end);
      const isPlaying = t >= start && t < end;
      row.classList.toggle('playing', isPlaying);
    });
  }

  function renderChatHistory() {
    const m = state.currentMeeting;
    const box = $('chatMessages');
    if (!m || !m.chatHistory || m.chatHistory.length === 0) {
      box.innerHTML = '<p class="muted chat-empty-hint">Bạn có thể đặt bất kỳ câu hỏi nào về nội dung cuộc họp, yêu cầu viết email follow-up hoặc trích xuất đầu việc (hoạt động cả chế độ <strong>Nội bộ Offline</strong> lẫn AI Cloud).</p>';
      return;
    }
    box.innerHTML = '';
    m.chatHistory.forEach((msg) => {
      const div = document.createElement('div');
      div.className = 'chat-bubble ' + (msg.role === 'user' ? 'chat-user' : 'chat-ai markdown-body');
      if (msg.role === 'user') {
        div.textContent = msg.content;
      } else {
        div.innerHTML = renderMarkdown(msg.content);
      }
      box.appendChild(div);
    });
    box.scrollTop = box.scrollHeight;
  }

  function populateTemplates() {
    const selects = [$('quickTemplateSelect'), $('defaultTemplateSelect')];
    selects.forEach((sel) => {
      sel.innerHTML = '';
      state.templates.forEach((t) => {
        const opt = document.createElement('option');
        opt.value = t.id;
        opt.textContent = t.name;
        sel.appendChild(opt);
      });
    });
    if (state.settings?.defaultTemplateId) {
      $('quickTemplateSelect').value = state.settings.defaultTemplateId;
      $('defaultTemplateSelect').value = state.settings.defaultTemplateId;
    }
  }

  function syncQuickSelects() {
    const pSel = $('quickProviderSelect');
    const desired = state.quickSelectedProvider || state.settings.activeLlmProvider || 'OfflineBuiltIn';
    pSel.innerHTML = '';
    state.providers.forEach((p) => {
      const opt = document.createElement('option');
      opt.value = p.id;
      opt.textContent = p.name;
      pSel.appendChild(opt);
    });
    pSel.value = desired;
    populateQuickModels(pSel.value);
    updateProcessingPlan();
  }

  function populateQuickModels(providerId) {
    const mSel = $('quickModelSelect');
    const cfg = state.settings.providers[providerId] || {};
    if (providerId === 'OfflineBuiltIn') {
      mSel.innerHTML = '<option value="offline-vietnamese-nlp-v1">Phân tích Nội bộ Offline</option>';
      mSel.classList.add('hidden');
      return;
    }
    mSel.classList.remove('hidden');

    const models = (cfg.cachedModels && cfg.cachedModels.length > 0)
      ? cfg.cachedModels
      : [{ id: cfg.selectedModel || 'default', displayName: cfg.selectedModel || 'Mặc định' }];

    mSel.innerHTML = '';
    let hasSelected = false;
    models.forEach((m) => {
      const opt = document.createElement('option');
      opt.value = m.id;
      opt.textContent = m.displayName || m.id;
      if (m.id === cfg.selectedModel) hasSelected = true;
      mSel.appendChild(opt);
    });
    if (!hasSelected && cfg.selectedModel) {
      const opt = document.createElement('option');
      opt.value = cfg.selectedModel;
      opt.textContent = cfg.selectedModel;
      mSel.prepend(opt);
    }
    if (state.quickSelectedModel && models.some((m) => m.id === state.quickSelectedModel)) {
      mSel.value = state.quickSelectedModel;
    } else if (cfg.selectedModel) {
      mSel.value = cfg.selectedModel;
    }
  }

  function updateProcessingPlan() {
    if (!state.settings) return;
    const summary = $('quickProviderSelect').value || 'OfflineBuiltIn';
    const explicit = $('quickSttSelect').value;
    const matching = { OfflineBuiltIn:'LocalWhisper', Gemini:'GeminiAudio', OpenAI:'OpenAIWhisper', Groq:'GroqWhisper' };
    const stt = explicit === 'auto' ? (matching[summary] || state.settings.activeSttProvider) : explicit;
    const sttLabels = { LocalWhisper:'Whisper cục bộ', GeminiAudio:'Gemini Audio', OpenAIWhisper:'OpenAI STT', GroqWhisper:'Groq STT', CustomOpenAIWhisper:'Custom STT' };
    const summaryName = state.providers.find(p => p.id === summary)?.name || summary;
    const audio = stt === 'LocalWhisper' ? 'Âm thanh giữ trên máy' : 'Âm thanh gửi đến dịch vụ STT đã chọn';
    const transcript = summary === 'OfflineBuiltIn' ? 'text giữ trên máy' : 'text gửi đến máy chủ tóm tắt đã chọn';
    const hasAudio = !!state.currentMeeting?.audioFilePath;
    const hasTranscript = !!state.currentMeeting?.fullTranscript?.trim();
    const modelHint = hasAudio && stt === 'LocalWhisper' && !state.settings.localWhisperModelPath && !state.whisperModels.some(m => m.isDownloaded) ? ' · Chưa có model Whisper: tải trong Cài đặt.' : '';
    const route = hasAudio ? `${sttLabels[stt] || stt} → ${summaryName} · ${audio}; ${transcript}${modelHint}` :
      `${summaryName} · ${transcript}${hasTranscript ? ' · Dùng lời thoại hiện có' : ''}`;
    $('processingPlanInfo').textContent = route;
    $('processingPlanInfo').classList.toggle('remote-route', (hasAudio && stt !== 'LocalWhisper') || summary !== 'OfflineBuiltIn');
  }

  // ---------- AI PIPELINE / TRANSCRIBE / SUMMARIZE ----------
  function runLocalMeeting() {
    const m = state.currentMeeting;
    if (!m) return;
    const hasTranscript = !!m.fullTranscript?.trim();
    const action = !hasTranscript && m.audioFilePath ? 'pipeline' : 'summarize';
    return runAiJob(action, { provider: 'OfflineBuiltIn', model: 'offline-vietnamese-nlp-v1', sttProvider: 'LocalWhisper' });
  }
  async function runAiJob(action, overrides = null) {
    const m = state.currentMeeting;
    if (!m) return;

    const editingSummary = !$('summaryEditor').classList.contains('hidden') && $('summaryEditor').value !== (m.summaryMarkdown || '');
    const editingTranscript = !$('transcriptEditor').classList.contains('hidden') && $('transcriptEditor').value !== (m.fullTranscript || '');
    const editingNotes = $('meetingNotesEditor').value !== (m.notes || '');
    if (editingSummary || editingTranscript || editingNotes) {
      toast('Hãy lưu hoặc bỏ thay đổi đang sửa trước khi xử lý AI.', 'info');
      return;
    }
    if (action === 'pipeline' && m.pipelineSummaryPending && (m.fullTranscript || '').trim()) action = 'summarize';
    const selectedStt = overrides?.sttProvider || $('quickSttSelect')?.value || 'auto';
    const payload = {
      provider: (overrides && overrides.provider) || $('quickProviderSelect').value || 'OfflineBuiltIn',
      model: (overrides && overrides.model) || $('quickModelSelect').value,
      templateId: (overrides && overrides.templateId) || $('quickTemplateSelect').value,
      sttLanguage: $('quickSttLanguage').value || 'auto',
      ...(selectedStt !== 'auto' ? { sttProvider: selectedStt } : {})
    };

    try {
      setJobProgress(true, 'Đang gửi yêu cầu xử lý...');
      const res = await api(`/api/meetings/${encodeURIComponent(m.id)}/${action}`, {
        method: 'POST',
        body: JSON.stringify(payload)
      });

      if (sameMeeting(m.id)) state.activeJobId = res.job.jobId;
      if (res.alreadyRunning) {
        toast('Tiến trình cho cuộc họp này đang chạy, đã kết nối lại trạng thái.', 'info');
      }
      await pollJobUntilDone(res.job.jobId);
    } catch (err) {
      if (sameMeeting(m.id)) { state.activeJobId = null; setJobProgress(false); }
      toast(err.message, 'error');
    }
  }

  function setJobProgress(visible, text = '') {
    $('jobProgressBanner').classList.toggle('hidden', !visible);
    $('jobProgressText').textContent = text;
    ['runPipelineBtn', 'runTranscribeBtn', 'runSummarizeBtn', 'runOfflineSummarizeBtn', 'toggleEditSummaryBtn', 'toggleEditTranscriptBtn'].forEach((id) => {
      const el = $(id);
      if (el) el.disabled = visible;
    });
  }

  async function pollJobUntilDone(jobId) {
    if (state.pollingJobs.has(jobId)) return;
    state.pollingJobs.add(jobId);
    let consecutiveErrors = 0;
    try {
      while (true) {
        await new Promise((r) => setTimeout(r, 450));
        let data;
        try {
          data = await api(`/api/jobs/${encodeURIComponent(jobId)}`);
          consecutiveErrors = 0;
        } catch (err) {
          consecutiveErrors++;
          if (consecutiveErrors < 5) continue;
          if (state.activeJobId === jobId) {
            state.activeJobId = null;
            setJobProgress(false);
          }
          toast(`Mất kết nối theo dõi tiến trình: ${err.message}`, 'error');
          break;
        }

        const job = data.job;
        const isViewingThisMeeting = sameMeeting(job.meetingId);
        if (isViewingThisMeeting) {
          state.activeJobId = jobId;
          setJobProgress(true, job.message || 'Đang xử lý...');
        }

        if (job.state === 'completed') {
          if (state.activeJobId === jobId) state.activeJobId = null;
          if (isViewingThisMeeting) {
            setJobProgress(false);
            if (data.meeting) updateMeetingSnapshot(data.meeting, true);
          }
          await reloadMeetingsList();
          toast('Hoàn tất xử lý cuộc họp!', 'success');
          break;
        }
        if (job.state === 'cancelled') {
          if (state.activeJobId === jobId) state.activeJobId = null;
          if (isViewingThisMeeting) {
            setJobProgress(false);
            if (data.meeting) updateMeetingSnapshot(data.meeting, true);
          }
          await reloadMeetingsList();
          toast('Đã hủy tiến trình.', 'info');
          break;
        }
        if (job.state === 'failed') {
          if (state.activeJobId === jobId) state.activeJobId = null;
          if (isViewingThisMeeting) {
            setJobProgress(false);
            if (data.meeting) updateMeetingSnapshot(data.meeting, true);
          }
          await reloadMeetingsList();
          toast(job.error || 'Xử lý thất bại.', 'error');
          break;
        }
      }
    } finally {
      state.pollingJobs.delete(jobId);
    }
  }

  // ---------- SETTINGS UI & DYNAMIC MODEL LOADING ----------
  function renderSettingsUi() {
    const s = state.settings;
    if (!s) return;

    const localGrid = $('localProviderCards');
    const cloudGrid = $('cloudProviderCards');
    localGrid.innerHTML = '';
    cloudGrid.innerHTML = '';

    state.providers.forEach((p) => {
      const cfg = s.providers[p.id] || {};
      const isOfflineBuiltIn = p.id === 'OfflineBuiltIn';
      const isLocal = !!p.isLocal || isOfflineBuiltIn || p.id === 'Ollama' || p.id === 'CustomOpenAI';
      const hasKey = !!cfg.apiKey;
      const modelCount = cfg.cachedModels ? cfg.cachedModels.length : 0;

      const card = document.createElement('button');
      card.type = 'button';
      card.className = 'provider-card'
        + (isOfflineBuiltIn ? ' offline-card' : '')
        + (state.editingProvider === p.id ? ' active' : '');

      let subText;
      if (isOfflineBuiltIn) {
        subText = '● Miễn phí · Không cần API';
      } else if (isLocal) {
        subText = modelCount > 0 ? `● Local · ${modelCount} model` : '● Chạy máy nội bộ';
      } else if (hasKey) {
        subText = modelCount > 0 ? `● Đã có API · ${modelCount} model` : '● Đã nhập API Key';
      } else {
        subText = '○ Chưa nhập API Key';
      }
      if (s.activeLlmProvider === p.id) subText += ' · Mặc định';

      card.innerHTML = `
        <div class="provider-card-name">${escapeHtml(p.name)}</div>
        <div class="provider-card-sub">${subText}</div>
      `;
      card.addEventListener('click', () => {
        captureCurrentProviderInputs();
        state.editingProvider = p.id;
        state.settings.activeLlmProvider = p.id;
        state.quickSelectedProvider = p.id;
        state.quickSelectedModel = null;
        renderSettingsUi();
      });

      if (isLocal) localGrid.appendChild(card);
      else cloudGrid.appendChild(card);
    });

    const curId = state.editingProvider;
    const pMeta = state.providers.find((p) => p.id === curId) || { name: curId, defaultBaseUrl: '', defaultModel: '' };
    const cfg = s.providers[curId] || { apiKey: '', baseUrl: pMeta.defaultBaseUrl, selectedModel: pMeta.defaultModel, cachedModels: [] };

    $('cfgProviderTitle').textContent = pMeta.name;
    $('cfgProviderStatus').textContent = s.activeLlmProvider === curId ? 'Đang chọn làm mặc định' : '';

    const isBuiltIn = curId === 'OfflineBuiltIn';
    $('offlineBuiltInInfo').classList.toggle('hidden', !isBuiltIn);
    $('apiProviderConfigFields').classList.toggle('hidden', isBuiltIn);

    if (!isBuiltIn) {
      $('cfgApiKey').value = cfg.apiKey || '';
      $('cfgBaseUrl').value = cfg.baseUrl || pMeta.defaultBaseUrl || '';
      $('cfgModelManual').value = cfg.selectedModel || pMeta.defaultModel || '';
      populateSettingsModelDropdown(cfg);
    }

    $('sttProviderSelect').value = s.activeSttProvider || 'LocalWhisper';
    $('sttLanguageSelect').value = s.sttLanguage || 'auto';
    $('sttModelInput').value = s.sttModel || 'whisper-1';
    $('sttInitialPromptInput').value = s.sttInitialPrompt || '';
    $('customSttBaseUrl').value = s.customSttBaseUrl || 'http://localhost:8000/v1';
    $('customSttApiKey').value = s.customSttApiKey || '';
    $('localWhisperPathInput').value = s.localWhisperModelPath || '';
    toggleSttSections();
    renderWhisperCatalog();

    $('defaultTemplateSelect').value = s.defaultTemplateId || 'standard';
    $('summaryLanguageSelect').value = s.summaryLanguage || 'vi';
    $('customPromptInput').value = s.customSummaryPrompt || '';
    const tempPct = Math.round((s.temperature ?? 0.2) * 100);
    $('tempRange').value = tempPct;
    $('tempValue').textContent = (tempPct / 100).toFixed(2);
    $('minimizeTrayCheckbox').checked = s.minimizeToTray ?? true;
    renderAssistantSettings();
  }

  function populateSettingsModelDropdown(cfg) {
    const sel = $('cfgModelSelect');
    sel.innerHTML = '';
    const list = (cfg.cachedModels && cfg.cachedModels.length > 0) ? cfg.cachedModels : [];
    if (list.length === 0) {
      const opt = document.createElement('option');
      opt.value = cfg.selectedModel || '';
      opt.textContent = cfg.selectedModel
        ? `${cfg.selectedModel} (Bấm "Load Model từ API" để tải danh sách đầy đủ)`
        : '-- Nhập API Key rồi bấm Load Model --';
      sel.appendChild(opt);
    } else {
      list.forEach((m) => {
        const opt = document.createElement('option');
        opt.value = m.id;
        opt.textContent = m.displayName || m.id;
        sel.appendChild(opt);
      });
      if (cfg.selectedModel && list.some((m) => m.id === cfg.selectedModel)) {
        sel.value = cfg.selectedModel;
      }
    }
  }

  function captureCurrentProviderInputs() {
    if (!state.settings) return;
    const id = state.editingProvider;
    if (id === 'OfflineBuiltIn') return;
    const cfg = state.settings.providers[id];
    if (!cfg) return;
    cfg.apiKey = $('cfgApiKey').value.trim();
    cfg.baseUrl = $('cfgBaseUrl').value.trim();
    cfg.selectedModel = $('cfgModelManual').value.trim() || $('cfgModelSelect').value.trim();
  }

  function toggleSttSections() {
    const mode = $('sttProviderSelect').value;
    $('sttCustomEndpointGroup').classList.toggle('hidden', mode !== 'CustomOpenAIWhisper');
    $('sttCloudModelField').classList.toggle('hidden', mode === 'LocalWhisper');
    $('localWhisperSection').classList.toggle('hidden', mode !== 'LocalWhisper');

    const modelInput = $('sttModelInput');
    if (mode === 'GroqWhisper' && (!modelInput.value || modelInput.value === 'whisper-1' || modelInput.value.includes('gemini'))) {
      modelInput.value = 'whisper-large-v3-turbo';
    } else if (mode === 'OpenAIWhisper' && (!modelInput.value || modelInput.value.includes('gemini') || modelInput.value.includes('large-v3'))) {
      modelInput.value = 'whisper-1';
    } else if (mode === 'GeminiAudio' && (!modelInput.value || !modelInput.value.includes('gemini'))) {
      modelInput.value = state.settings?.providers?.Gemini?.selectedModel || 'gemini-2.5-flash';
    }
  }

  function renderWhisperCatalog() {
    const container = $('whisperCatalogList');
    container.innerHTML = '';
    const activePath = $('localWhisperPathInput').value.trim();

    state.whisperModels.forEach((m) => {
      const isSelected = m.isDownloaded && activePath && m.localPath && activePath.toLowerCase() === m.localPath.toLowerCase();
      const row = document.createElement('div');
      row.className = 'whisper-item' + (isSelected ? ' selected' : '');
      row.innerHTML = `
        <div>
          <div class="whisper-item-title">${escapeHtml(m.name)} <span class="chip">${escapeHtml(m.sizeLabel)}</span></div>
          <div class="muted">${escapeHtml(m.qualityNote)}</div>
        </div>
        <div class="btn-row">
          ${m.isDownloaded
            ? `<button type="button" class="btn ${isSelected ? 'btn-primary' : 'btn-secondary'} btn-xs" data-use="${escapeHtml(m.localPath)}">${isSelected ? '✓ Đang dùng' : 'Chọn dùng'}</button>
               <button type="button" class="btn btn-ghost-danger btn-xs" data-del="${escapeHtml(m.id)}" title="Xóa file model khỏi ổ cứng">Xóa</button>`
            : `<button type="button" class="btn btn-primary btn-xs" data-dl="${escapeHtml(m.id)}">Tải model</button>`
          }
        </div>
      `;
      const useBtn = row.querySelector('[data-use]');
      if (useBtn) {
        useBtn.addEventListener('click', () => {
          $('localWhisperPathInput').value = useBtn.dataset.use;
          state.settings.localWhisperModelPath = useBtn.dataset.use;
          renderWhisperCatalog();
          toast(`Đã chọn model Whisper: ${m.name}`, 'success');
        });
      }
      const delBtn = row.querySelector('[data-del]');
      if (delBtn) {
        delBtn.addEventListener('click', async () => {
          if (!confirm(`Xóa file model "${m.name}" (${m.sizeLabel}) khỏi ổ cứng?`)) return;
          try {
            const res = await api('/api/whisper/delete', { method: 'POST', body: JSON.stringify({ modelId: m.id }) });
            state.whisperModels = res.models || state.whisperModels;
            if (isSelected) {
              $('localWhisperPathInput').value = '';
              state.settings.localWhisperModelPath = '';
            }
            renderWhisperCatalog();
            toast(`Đã xóa model ${m.name}.`, 'info');
          } catch (err) {
            toast(err.message, 'error');
          }
        });
      }
      const dlBtn = row.querySelector('[data-dl]');
      if (dlBtn) {
        dlBtn.addEventListener('click', async () => {
          try {
            await api('/api/whisper/download', { method: 'POST', body: JSON.stringify({ modelId: m.id }) });
            startWhisperDownloadPolling();
            toast(`Đang tải ${m.name}...`, 'info');
          } catch (err) {
            toast(err.message, 'error');
          }
        });
      }
      container.appendChild(row);
    });
    updateProcessingPlan();
  }

  function startWhisperDownloadPolling() {
    $('whisperDownloadBar').classList.remove('hidden');
    if (state.whisperPollTimer) clearInterval(state.whisperPollTimer);
    state.whisperPollTimer = setInterval(async () => {
      try {
        const res = await api('/api/whisper/progress');
        const dl = res.download;
        state.whisperModels = res.models || state.whisperModels;
        const mbDone = dl.downloadedBytes ? (dl.downloadedBytes / (1024 * 1024)).toFixed(1) : '0.0';
        const mbTotal = dl.totalBytes ? ` / ${(dl.totalBytes / (1024 * 1024)).toFixed(1)} MB` : ' MB';
        $('whisperDownloadText').textContent = `${dl.statusMessage} (${mbDone}${mbTotal} · ${dl.percent || 0}%)`;
        $('whisperDownloadFill').style.width = `${dl.percent || 0}%`;

        if (!dl.isDownloading) {
          clearInterval(state.whisperPollTimer);
          state.whisperPollTimer = null;
          $('whisperDownloadBar').classList.add('hidden');
          if (dl.completedFilePath) {
            $('localWhisperPathInput').value = dl.completedFilePath;
            state.settings.localWhisperModelPath = dl.completedFilePath;
            toast(dl.statusMessage, 'success');
          } else if (dl.error) {
            toast(dl.error, 'error');
          }
          renderWhisperCatalog();
        }
      } catch { /* ignore */ }
    }, 800);
  }

  async function loadModelsFromApi() {
    captureCurrentProviderInputs();
    const id = state.editingProvider;
    const cfg = state.settings.providers[id];
    const fb = $('apiTestFeedback');
    fb.className = 'feedback-box';
    fb.textContent = 'Đang tải danh sách model từ API...';
    fb.classList.remove('hidden');
    $('loadModelsBtn').disabled = true;

    try {
      const res = await api('/api/models/load', {
        method: 'POST',
        body: JSON.stringify({ provider: id, apiKey: cfg.apiKey, baseUrl: cfg.baseUrl })
      });
      cfg.cachedModels = res.models || [];
      if (res.selectedModel) {
        cfg.selectedModel = res.selectedModel;
        $('cfgModelManual').value = res.selectedModel;
      }
      populateSettingsModelDropdown(cfg);
      updateTopBadges();
      updateOnboardingBanner();
      fb.className = 'feedback-box feedback-ok';
      fb.textContent = res.message || `Đã tải ${cfg.cachedModels.length} model!`;
      toast(`Đã tải ${cfg.cachedModels.length} model từ ${id}`, 'success');
    } catch (err) {
      fb.className = 'feedback-box feedback-err';
      fb.textContent = err.message;
      toast(err.message, 'error');
    } finally {
      $('loadModelsBtn').disabled = false;
    }
  }

  async function testProviderConnection() {
    captureCurrentProviderInputs();
    const id = state.editingProvider;
    const cfg = state.settings.providers[id];
    const fb = $('apiTestFeedback');
    fb.className = 'feedback-box';
    fb.textContent = 'Đang kiểm tra kết nối API...';
    fb.classList.remove('hidden');

    try {
      const res = await api('/api/models/test', {
        method: 'POST',
        body: JSON.stringify({ provider: id, apiKey: cfg.apiKey, baseUrl: cfg.baseUrl })
      });
      fb.className = `feedback-box ${res.ok ? 'feedback-ok' : 'feedback-err'}`;
      fb.textContent = res.message;
    } catch (err) {
      fb.className = 'feedback-box feedback-err';
      fb.textContent = err.message;
    }
  }

  async function saveAllSettings() {
    captureCurrentProviderInputs();
    const s = state.settings;
    s.activeLlmProvider = state.editingProvider;
    s.activeSttProvider = $('sttProviderSelect').value;
    s.sttLanguage = $('sttLanguageSelect').value;
    $('quickSttLanguage').value = s.sttLanguage || 'auto';
    s.sttModel = $('sttModelInput').value.trim();
    s.sttInitialPrompt = $('sttInitialPromptInput').value.trim();
    s.customSttBaseUrl = $('customSttBaseUrl').value.trim();
    s.customSttApiKey = $('customSttApiKey').value.trim();
    s.localWhisperModelPath = $('localWhisperPathInput').value.trim();

    s.defaultTemplateId = $('defaultTemplateSelect').value;
    s.summaryLanguage = $('summaryLanguageSelect').value;
    s.customSummaryPrompt = $('customPromptInput').value;
    s.temperature = Number($('tempRange').value) / 100;
    s.minimizeToTray = $('minimizeTrayCheckbox').checked;

    s.recordingMode = state.recMode;
    s.selectedOutputDeviceId = $('outputDeviceSelect').value || null;
    s.selectedMicDeviceId = $('micDeviceSelect').value || null;
    s.systemGain = Number($('systemGainRange').value) / 100;
    s.micGain = Number($('micGainRange').value) / 100;
    s.autoSummarizeAfterTranscribe = $('autoProcessCheckbox').checked;

    try {
      const res = await api('/api/settings', { method: 'POST', body: JSON.stringify(s) });
      state.settings = res.settings;
      state.quickSelectedProvider = state.settings.activeLlmProvider;
      state.quickSelectedModel = null;
      updateTopBadges();
      updateOnboardingBanner();
      renderSettingsUi();
      toast('Đã lưu toàn bộ cài đặt thành công!', 'success');
    } catch (err) {
      toast(`Lỗi lưu cài đặt: ${err.message}`, 'error');
    }
  }

  // ---------- IMPORT & EXPORT ----------
  async function importAudioViaNativeOrInput() {
    try {
      const res = await api('/api/dialogs/pick-audio', { method: 'POST' });
      if (res.ok && res.meeting) {
        await reloadMeetingsList();
        await openMeeting(res.meeting.id);
        toast(`Đã nhập file: ${res.meeting.title}`, 'success');
      }
    } catch {
      $('hiddenFileInput').click();
    }
  }

  async function uploadAudioFile(file) {
    if (!file) return;
    try {
      toast(`Đang nhập file ${file.name}...`, 'info');
      const res = await fetch('/api/meetings/import-upload', {
        method: 'POST',
        headers: { 'X-File-Name': encodeURIComponent(file.name), 'X-MeetingAI-Session': sessionToken },
        body: file
      });
      const data = await res.json();
      if (!res.ok || !data.ok) throw new Error(data.error || 'Lỗi tải file');
      await reloadMeetingsList();
      const opened = await openMeeting(data.meeting.id);
      toast(`Đã nhập file: ${data.meeting.title}`, 'success');
      if (opened && sameMeeting(data.meeting.id) && state.settings?.autoSummarizeAfterTranscribe && state.settings.activeLlmProvider === 'OfflineBuiltIn') {
        await runLocalMeeting();
      }
    } catch (err) {
      toast(err.message, 'error');
    }
  }

  async function exportCurrentMeeting(fmt) {
    const m = state.currentMeeting;
    if (!m) return;
    if (m.summaryNeedsReview && !confirm('Lời thoại đã thay đổi từ lần tạo biên bản. Tiếp tục với bản tóm tắt cũ?')) return;
    if (fmt === 'copy') {
      await navigator.clipboard.writeText((m.summaryNeedsReview && m.summaryMarkdown ? 'CẢNH BÁO: lời thoại đã thay đổi; biên bản cần cập nhật.\n\n' : '') + (m.summaryMarkdown || m.fullTranscript || ''));
      toast('Đã sao chép nội dung vào Clipboard!', 'success');
      return;
    }

    try {
      const res = await api(`/api/meetings/${encodeURIComponent(m.id)}/export-save`, {
        method: 'POST',
        body: JSON.stringify({ format: fmt })
      });
      if (res.ok && res.path) {
        toast(`Đã lưu biên bản tại: ${res.path}`, 'success');
      }
      return;
    } catch (e) {
      toast(e.message || 'Không xuất được file. Kiểm tra thư mục lưu rồi thử lại.', 'error');
    }
  }

  async function saveSummaryEdits() {
    const m = state.currentMeeting;
    if (!m) return;
    const val = $('summaryEditor').value;
    if (val === (m.summaryMarkdown || '')) { $('toggleEditSummaryBtn').click(); return; }
    const reviewed = m.summaryNeedsReview && confirm('Anh đã đối chiếu biên bản với lời thoại mới? Chọn Hủy để vẫn lưu bản sửa nhưng giữ cảnh báo.');
    try {
      const r = await api(`/api/meetings/${encodeURIComponent(m.id)}`, {
        method: 'PUT',
        body: JSON.stringify({ summaryMarkdown: val, expectedSummaryMarkdown: m.summaryMarkdown || '', expectedFullTranscript: m.fullTranscript || '', confirmSummaryReview: !!reviewed })
      });
      updateMeetingSnapshot(r.meeting, true);
      toast('Đã lưu bản tóm tắt!', 'success');
    } catch (err) { toast(err.message, 'error'); }
  }

  async function saveTranscriptEdits() {
    const m = state.currentMeeting;
    if (!m) return;
    const val = $('transcriptEditor').value;
    if (val === (m.fullTranscript || '')) { $('toggleEditTranscriptBtn').click(); return; }
    if (m.segments?.some(s => s.speaker || s.needsReview || s.speakerInferred) &&
      !confirm('Sửa toàn bộ lời thoại có thể thay đổi nhãn và mốc đoạn. Anh có muốn tiếp tục?')) return;
    try {
      const r = await api(`/api/meetings/${encodeURIComponent(m.id)}`, {
        method: 'PUT',
        body: JSON.stringify({ fullTranscript: val, expectedFullTranscript: m.fullTranscript || '' })
      });
      updateMeetingSnapshot(r.meeting, true);
      toast('Đã lưu và đồng bộ văn bản lời thoại!', 'success');
    } catch (err) { toast(err.message, 'error'); }
  }

  async function saveNotesEdits() {
    const m = state.currentMeeting;
    if (!m) return;
    const val = $('meetingNotesEditor').value;
    try {
      const r = await api(`/api/meetings/${encodeURIComponent(m.id)}`, {
        method: 'PUT',
        body: JSON.stringify({ notes: val })
      });
      updateMeetingSnapshot(r.meeting);
      toast('Đã lưu ghi chú cá nhân!', 'success');
    } catch (error) { toast(error.message, 'error'); }
  }

  async function createPastedTextMeeting(forceOffline) {
    const title = $('pasteTitleInput').value.trim();
    const transcript = $('pasteTranscriptInput').value.trim();
    if (!transcript) { toast('Vui lòng dán nội dung văn bản cuộc họp.', 'error'); return; }
    try {
      const res = await api('/api/meetings/create-text', {
        method: 'POST',
        body: JSON.stringify({ title, transcript })
      });
      $('pasteModal').classList.add('hidden');
      $('pasteTitleInput').value = '';
      $('pasteTranscriptInput').value = '';
      await reloadMeetingsList();
      if (!(await openMeeting(res.meeting.id)) || !sameMeeting(res.meeting.id)) return;
      if (forceOffline) {
        await runLocalMeeting();
      } else {
        await runAiJob('summarize');
      }
    } catch (err) {
      toast(err.message, 'error');
    }
  }

  // ---------- EVENT WIRING ----------
  function wireEvents() {
    $('themeToggleBtn').addEventListener('click', async () => {
      const next = document.documentElement.getAttribute('data-theme') === 'dark' ? 'light' : 'dark';
      applyTheme(next);
      if (state.settings) {
        state.settings.theme = next;
        await api('/api/settings', { method: 'POST', body: JSON.stringify(state.settings) }).catch(() => {});
      }
    });

    $('navStudioBtn').addEventListener('click', () => showView('viewStudio'));
    $('navHelpBtn').addEventListener('click', () => showView('viewHelp'));
    $('helpOpenStudio').addEventListener('click', () => showView('viewStudio'));
    $('helpQuickTips').addEventListener('click', openQuickTips);
    $('quickTipsSkip').addEventListener('click', finishQuickTips);
    $('quickTipsDialog').addEventListener('cancel', e => { e.preventDefault(); finishQuickTips(); });
    $('quickTipsBack').addEventListener('click', () => { if (quickTipsStep > 0) { quickTipsStep--; renderQuickTips(); } });
    $('quickTipsNext').addEventListener('click', () => { if (quickTipsStep < quickTips.length - 1) { quickTipsStep++; renderQuickTips(); } else finishQuickTips(); });
    $('quickTipsImage').addEventListener('click', () => $('quickTipsImage').classList.toggle('zoomed'));

    document.querySelectorAll('.guide-index a').forEach(a => a.addEventListener('click', e => {
      e.preventDefault();
      document.querySelector(a.getAttribute('href'))?.scrollIntoView({block:'start',behavior:'smooth'});
    }));
    document.querySelectorAll('.guide-card img').forEach(img => {
      const missing = () => {
        img.hidden = true;
        const caption = img.closest('figure')?.querySelector('figcaption');
        if (caption && !caption.textContent.includes('Chưa có ảnh chụp')) caption.textContent += ' · Chưa có ảnh chụp trong bản build này';
      };
      img.addEventListener('error', missing);
      if (img.complete && img.naturalWidth === 0) missing();
      img.addEventListener('click', () => {
        $('guideImageFull').src = img.src;
        $('guideImageDialog').showModal();
      });
    });
    $('guideImageClose').addEventListener('click', () => $('guideImageDialog').close());
    $('miniRecJumpBtn').addEventListener('click', () => showView('viewStudio'));
    const openSettings = () => { renderSettingsUi(); showView('viewSettings'); };
    $('navSettingsBtn').addEventListener('click', openSettings);
    $('onboardingSetupBtn').addEventListener('click', openSettings);

    $('switchOfflineNowBtn').addEventListener('click', async () => {
      if (!state.settings) return;
      state.settings.activeLlmProvider = 'OfflineBuiltIn';
      state.editingProvider = 'OfflineBuiltIn';
      state.quickSelectedProvider = 'OfflineBuiltIn';
      await api('/api/settings', { method: 'POST', body: JSON.stringify(state.settings) });
      updateTopBadges();
      updateOnboardingBanner();
      toast('Đã chuyển sang Tóm tắt Nội bộ Offline (Không cần API Key)!', 'success');
    });

    $('importAudioBtn').addEventListener('click', importAudioViaNativeOrInput);

    const dz = $('audioDropzone');
    dz.addEventListener('keydown', (event) => { if (event.target === dz && (event.key === 'Enter' || event.key === ' ')) { event.preventDefault(); dz.click(); } });
    dz.addEventListener('click', importAudioViaNativeOrInput);
    dz.addEventListener('dragover', (e) => { e.preventDefault(); dz.classList.add('dragover'); });
    dz.addEventListener('dragleave', () => dz.classList.remove('dragover'));
    dz.addEventListener('drop', (e) => {
      e.preventDefault();
      dz.classList.remove('dragover');
      if (e.dataTransfer.files && e.dataTransfer.files[0]) uploadAudioFile(e.dataTransfer.files[0]);
    });
    $('hiddenFileInput').addEventListener('change', (e) => {
      if (e.target.files && e.target.files[0]) uploadAudioFile(e.target.files[0]);
      e.target.value = '';
    });

    // Speaker review modal
    const closeSpeaker = () => { $('speakerModal').close(); state.speakerEdit = null; };
    $('speakerCloseBtn').addEventListener('click', closeSpeaker);
    $('speakerCancelBtn').addEventListener('click', closeSpeaker);
    $('speakerModal').addEventListener('cancel', () => { state.speakerEdit = null; });
    $('speakerForm').addEventListener('submit', async e => {
      e.preventDefault();
      const edit = state.speakerEdit;
      if (!edit) return;
      const speaker = $('speakerNameInput').value.trim();
      const all = $('speakerApplyAll').checked;
      closeSpeaker();
      await saveSegmentReview(edit.meeting, edit.segment, speaker, edit.segment.needsReview, all, false, edit.index);
    });
    // Paste text modal
    $('pasteTextBtn').addEventListener('click', () => $('pasteModal').classList.remove('hidden'));
    $('closePasteModalBtn').addEventListener('click', () => $('pasteModal').classList.add('hidden'));
    $('cancelPasteBtn').addEventListener('click', () => $('pasteModal').classList.add('hidden'));
    $('confirmPasteBtn').addEventListener('click', () => createPastedTextMeeting(false));
    $('confirmPasteOfflineBtn').addEventListener('click', () => createPastedTextMeeting(true));

    let searchTimeout;
    $('searchMeetingsInput').addEventListener('input', () => {
      clearTimeout(searchTimeout);
      searchTimeout = setTimeout(() => reloadMeetingsList(), 220);
    });

    document.querySelectorAll('#recModeGroup .seg-btn').forEach((btn) => {
      btn.addEventListener('click', () => {
        state.recMode = btn.dataset.mode;
        document.querySelectorAll('#recModeGroup .seg-btn').forEach((b) => b.classList.toggle('active', b === btn));
      });
    });
    $('systemGainRange').addEventListener('input', (e) => {
      $('systemGainValue').textContent = `${e.target.value}%`;
      pushLiveGainsIfRecording();
    });
    $('micGainRange').addEventListener('input', (e) => {
      $('micGainValue').textContent = `${e.target.value}%`;
      pushLiveGainsIfRecording();
    });
    $('refreshDevicesBtn').addEventListener('click', async () => {
      const d = await api('/api/recorder/devices');
      state.outputDevices = d.outputDevices || [];
      state.inputDevices = d.inputDevices || [];
      populateDevices(true);
      updateDetectedApp(d.detectedMeetingApp);
      toast('Đã cập nhật danh sách thiết bị âm thanh!', 'info');
    });

    $('liveCaptionCheckbox').addEventListener('change', async () => {
      if (!state.isRecording) return;
      try {
        const st = await api('/api/recorder/captions', {method:'POST', body: JSON.stringify({enabled: $('liveCaptionCheckbox').checked})});
        updateRecorderUi(st);
      } catch (err) { toast('Không đổi được phụ đề: ' + err.message, 'error'); }
    });
    $('startRecBtn').addEventListener('click', () => startRecording(false));
    $('audioCheckBtn').addEventListener('click', () => startRecording(true));
    $('pauseRecBtn').addEventListener('click', async () => {
      const r = await api('/api/recorder/pause', { method: 'POST' });
      updateRecorderUi(r.status);
    });
    $('resumeRecBtn').addEventListener('click', async () => {
      const r = await api('/api/recorder/resume', { method: 'POST' });
      updateRecorderUi(r.status);
    });
    $('stopRecBtn').addEventListener('click', stopRecording);

    document.querySelectorAll('#viewMeeting .tab-btn').forEach((btn) => {
      btn.addEventListener('click', () => {
        const target = btn.dataset.tab;
        document.querySelectorAll('#viewMeeting .tab-btn').forEach((b) => b.classList.toggle('active', b === btn));
        $('tabSummary').classList.toggle('hidden', target !== 'summary');
        $('tabTranscript').classList.toggle('hidden', target !== 'transcript');
        $('tabChat').classList.toggle('hidden', target !== 'chat');
        $('tabNotes').classList.toggle('hidden', target !== 'notes');
      });
    });

    $('meetingAudio').addEventListener('timeupdate', syncAudioHighlight);
    document.querySelectorAll('.speed-btn').forEach((btn) => {
      btn.addEventListener('click', () => {
        document.querySelectorAll('.speed-btn').forEach((b) => b.classList.toggle('active', b === btn));
        state.playbackRate = Number(btn.dataset.speed || 1);
        $('meetingAudio').playbackRate = state.playbackRate;
      });
    });

    $('meetingTitleInput').addEventListener('blur', async () => {
      const m = state.currentMeeting;
      if (!m) return;
      const newTitle = $('meetingTitleInput').value.trim();
      if (newTitle && newTitle !== m.title) {
        try {
          const r = await api(`/api/meetings/${encodeURIComponent(m.id)}`, {
            method: 'PUT', body: JSON.stringify({ title: newTitle })
          });
          updateMeetingSnapshot(r.meeting);
        } catch (error) { toast(error.message, 'error'); }
      }
    });

    // Preserve user's quick provider/model selection across renders!
    $('quickSttSelect').addEventListener('change', updateProcessingPlan);
    $('quickSttLanguage').addEventListener('change', updateProcessingPlan);
    $('quickProviderSelect').addEventListener('change', (e) => {
      state.quickSelectedProvider = e.target.value;
      state.quickSelectedModel = null;
      populateQuickModels(e.target.value);
      updateProcessingPlan();
    });
    $('quickModelSelect').addEventListener('change', (e) => {
      state.quickSelectedModel = e.target.value;
    });

    $('runPipelineBtn').addEventListener('click', () => runAiJob('pipeline'));
    $('runTranscribeBtn').addEventListener('click', () => runAiJob('transcribe'));
    $('runSummarizeBtn').addEventListener('click', () => runAiJob('summarize'));
    $('runOfflineSummarizeBtn').addEventListener('click', () => {
      state.quickSelectedProvider = 'OfflineBuiltIn';
      syncQuickSelects();
      runLocalMeeting();
    });
    $('errorFallbackOfflineBtn').addEventListener('click', () => {
      state.quickSelectedProvider = 'OfflineBuiltIn';
      syncQuickSelects();
      runLocalMeeting();
    });

    $('cancelJobBtn').addEventListener('click', async () => {
      if (!state.activeJobId) return;
      try {
        await api(`/api/jobs/${encodeURIComponent(state.activeJobId)}/cancel`, { method: 'POST' });
        toast('Đang gửi lệnh hủy tiến trình...', 'info');
      } catch (err) {
        toast(err.message, 'error');
      }
    });

    $('toggleEditSummaryBtn').addEventListener('click', () => {
      const editing = !$('summaryEditor').classList.contains('hidden');
      if (!editing && !$('transcriptEditor').classList.contains('hidden') && $('transcriptEditor').value !== (state.currentMeeting?.fullTranscript || '')) {
        toast('Lưu hoặc bỏ thay đổi lời thoại trước khi sửa biên bản.', 'info'); return;
      }
      if (editing && $('summaryEditor').value !== (state.currentMeeting?.summaryMarkdown || '')) {
        if (!confirm('Bỏ thay đổi chưa lưu của biên bản?')) return;
        $('summaryEditor').value = state.currentMeeting?.summaryMarkdown || '';
      }
      $('summaryRendered').classList.toggle('hidden', !editing);
      $('summaryEditor').classList.toggle('hidden', editing);
      $('saveSummaryBtn').classList.toggle('hidden', editing);
    });
    $('saveSummaryBtn').addEventListener('click', saveSummaryEdits);

    $('toggleEditTranscriptBtn').addEventListener('click', () => {
      const editing = !$('transcriptEditor').classList.contains('hidden');
      if (!editing && !$('summaryEditor').classList.contains('hidden') && $('summaryEditor').value !== (state.currentMeeting?.summaryMarkdown || '')) {
        toast('Lưu hoặc bỏ thay đổi biên bản trước khi sửa lời thoại.', 'info'); return;
      }
      if (editing && $('transcriptEditor').value !== (state.currentMeeting?.fullTranscript || '')) {
        if (!confirm('Bỏ thay đổi lời thoại chưa lưu?')) return;
        $('transcriptEditor').value = state.currentMeeting?.fullTranscript || '';
      }
      $('transcriptSegmentsView').classList.toggle('hidden', !editing);
      $('transcriptEditor').classList.toggle('hidden', editing);
      $('saveTranscriptBtn').classList.toggle('hidden', editing);
    });
    $('saveTranscriptBtn').addEventListener('click', saveTranscriptEdits);
    $('saveNotesBtn').addEventListener('click', saveNotesEdits);

    $('transcriptSearchInput').addEventListener('input', renderTranscriptSegments);
    $('constructionGlossaryBtn').addEventListener('click', () => {
      const el = $('sttInitialPromptInput');
      const terms = 'An Phú, trần chìm, trần nổi, thạch cao, xương chính, xương phụ, ty treo, giàn treo, vách ngăn, nghiệm thu, khối lượng, định mức, vật tư, bản vẽ, cao độ';
      el.value = [...new Set((el.value + ', ' + terms).split(',').map(t => t.trim()).filter(Boolean))].join(', ');
    });

    $('copySummaryBtn').addEventListener('click', async () => {
      if (state.currentMeeting?.summaryMarkdown) {
        const m = state.currentMeeting;
        if (m.summaryNeedsReview && !confirm('Lời thoại đã thay đổi. Sao chép biên bản cũ kèm cảnh báo?')) return;
        await navigator.clipboard.writeText((m.summaryNeedsReview ? 'CẢNH BÁO: lời thoại đã thay đổi; biên bản cần cập nhật.\n\n' : '') + m.summaryMarkdown);
        toast('Đã sao chép bản tóm tắt!', 'success');
      }
    });
    $('copyTranscriptBtn').addEventListener('click', async () => {
      if (state.currentMeeting?.fullTranscript) {
        await navigator.clipboard.writeText(state.currentMeeting.fullTranscript);
        toast('Đã sao chép lời thoại!', 'success');
      }
    });

    $('copyForChatGptBtn').addEventListener('click', async () => {
      const m = state.currentMeeting;
      if (!m?.fullTranscript?.trim()) { toast('Chưa có lời thoại. Hãy chuyển giọng nói sang text trước.', 'info'); return; }
      // Explicit clipboard only, no upload/network. The user chooses where to paste.
      const prompt = [
        'Hãy lập biên bản cuộc họp dựa hoàn toàn vào lời thoại bên dưới. Viết bằng tiếng Việt, giữ tên riêng và thuật ngữ gốc.',
        'Gồm: mục tiêu, nội dung chính theo chủ đề, quyết định đã chốt, bảng đầu việc / người phụ trách / thời hạn / căn cứ mốc thời gian, rủi ro và câu hỏi chưa giải quyết.',
        'Không tự bịa số liệu, tên người, quyết định hoặc thời hạn; đánh dấu cần xác minh khi không rõ. Phân biệt đề xuất với quyết định.',
        '', '--- LỜI THOẠI GỐC ---', m.fullTranscript
      ].join('\n');
      try { await navigator.clipboard.writeText(prompt); toast('Đã sao chép lời thoại và yêu cầu biên bản. Chỉ dán vào ChatGPT khi được phép chia sẻ nội dung.', 'success'); }
      catch { toast('Không sao chép được; dùng nút Sao chép hoặc xuất văn bản.', 'error'); }
    });

    $('exportMenuBtn').addEventListener('click', (e) => {
      e.stopPropagation();
      $('exportMenu').classList.toggle('hidden');
    });
    document.addEventListener('click', () => $('exportMenu').classList.add('hidden'));
    $('exportMenu').querySelectorAll('button').forEach((btn) => {
      btn.addEventListener('click', () => exportCurrentMeeting(btn.dataset.export));
    });

    $('deleteMeetingBtn').addEventListener('click', async () => {
      const m = state.currentMeeting;
      if (!m) return;
      if (!confirm(`Bạn có chắc muốn xóa cuộc họp "${m.title}" và file ghi âm liên quan?`)) return;

      const audioEl = $('meetingAudio');
      audioEl.pause();
      audioEl.removeAttribute('src');
      audioEl.load();
      audioEl.dataset.meetingId = '';

      try {
        const res = await api(`/api/meetings/${encodeURIComponent(m.id)}`, { method: 'DELETE' });
        if (!res.ok) throw new Error('Không xóa được cuộc họp.');
        if (sameMeeting(m.id)) { state.currentMeeting = null; showView('viewStudio'); }
        await reloadMeetingsList();
        toast('Đã xóa cuộc họp.', 'info');
      } catch (error) {
        if (sameMeeting(m.id)) renderCurrentMeeting();
        toast(error.message, 'error');
      }
    });

    $('clearChatBtn').addEventListener('click', async () => {
      const m = state.currentMeeting;
      if (!m || !m.chatHistory || m.chatHistory.length === 0) return;
      if (!confirm('Xóa toàn bộ lịch sử hỏi đáp của cuộc họp này?')) return;
      try {
        const res = await api(`/api/meetings/${encodeURIComponent(m.id)}/chat`, { method: 'DELETE' });
        updateMeetingSnapshot(res.meeting);
        if (sameMeeting(m.id)) renderChatHistory();
        toast('Đã xóa lịch sử hỏi đáp.', 'info');
      } catch (err) {
        toast(err.message, 'error');
      }
    });
    document.querySelectorAll('.chat-suggestions .chip-btn').forEach((btn) => {
      btn.addEventListener('click', () => {
        $('chatInput').value = btn.dataset.q;
        $('chatForm').dispatchEvent(new Event('submit'));
      });
    });
    $('chatForm').addEventListener('submit', async (e) => {
      e.preventDefault();
      const m = state.currentMeeting;
      const q = $('chatInput').value.trim();
      if (!m || !q || state.pendingChats.has(m.id)) return;
      state.pendingChats.add(m.id);
      $('chatInput').value = '';
      $('chatSendBtn').disabled = true;

      const box = $('chatMessages');
      const hint = box.querySelector('.chat-empty-hint');
      if (hint) hint.remove();
      const userDiv = document.createElement('div');
      userDiv.className = 'chat-bubble chat-user';
      userDiv.textContent = q;
      box.appendChild(userDiv);
      const loadingDiv = document.createElement('div');
      loadingDiv.className = 'chat-bubble chat-ai muted';
      loadingDiv.textContent = 'Đang phân tích...';
      box.appendChild(loadingDiv);
      box.scrollTop = box.scrollHeight;

      try {
        const res = await api(`/api/meetings/${encodeURIComponent(m.id)}/chat`, {
          method: 'POST',
          body: JSON.stringify({
            question: q,
            provider: $('quickProviderSelect').value || 'OfflineBuiltIn',
            model: $('quickModelSelect').value
          })
        });
        updateMeetingSnapshot(res.meeting);
        if (sameMeeting(m.id)) renderChatHistory();
      } catch (err) {
        if (sameMeeting(m.id)) {
          loadingDiv.textContent = `Lỗi: ${err.message}`;
          if (!$('chatInput').value) $('chatInput').value = q;
        }
        toast(err.message, 'error');
      } finally {
        state.pendingChats.delete(m.id);
        if (sameMeeting(m.id)) $('chatSendBtn').disabled = false;
      }
    });

    document.querySelectorAll('.settings-tab').forEach((btn) => {
      btn.addEventListener('click', () => {
        const target = btn.dataset.stab;
        document.querySelectorAll('.settings-tab').forEach((b) => b.classList.toggle('active', b === btn));
        $('stabLlm').classList.toggle('hidden', target !== 'llm');
        $('stabStt').classList.toggle('hidden', target !== 'stt');
        $('stabPrompt').classList.toggle('hidden', target !== 'prompt');
      });
    });

    $('toggleApiKeyVisBtn').addEventListener('click', () => {
      const inp = $('cfgApiKey');
      const isPwd = inp.type === 'password';
      inp.type = isPwd ? 'text' : 'password';
      $('toggleApiKeyVisBtn').textContent = isPwd ? 'Ẩn' : 'Hiện';
    });

    $('cfgModelSelect').addEventListener('change', (e) => {
      if (e.target.value) $('cfgModelManual').value = e.target.value;
    });

    $('loadModelsBtn').addEventListener('click', loadModelsFromApi);
    $('testConnBtn').addEventListener('click', testProviderConnection);
    $('assistantLauncher').addEventListener('click',()=>{assistantState.expanded=!assistantState.expanded;assistantState.current=null;renderAssistant();});
    $('assistantCollapse').addEventListener('click',()=>{assistantState.expanded=false;renderAssistant();});
    $('assistantBubbleDismiss').addEventListener('click',()=>{assistantState.current=null;renderAssistant();});
    $('assistantBubbleAction').addEventListener('click',()=>{const tip=assistantState.current;if(tip)assistantGo(tip.action);});
    $('assistantSettingsBtn').addEventListener('click',()=>assistantGo('settings'));
    ['assistantEnabled','assistantAlerts','assistantVoice'].forEach(id=>$(id).addEventListener('change',saveAssistantPreferences));
    if(window.speechSynthesis) window.speechSynthesis.addEventListener('voiceschanged',renderAssistantSettings);
    $('saveAllSettingsBtn').addEventListener('click', saveAllSettings);
    $('sttProviderSelect').addEventListener('change', toggleSttSections);
    $('tempRange').addEventListener('input', (e) => { $('tempValue').textContent = (Number(e.target.value) / 100).toFixed(2); });

    $('pickLocalWhisperBtn').addEventListener('click', async () => {
      try {
        const res = await api('/api/dialogs/pick-whisper-model', { method: 'POST' });
        if (res.ok && res.path) {
          $('localWhisperPathInput').value = res.path;
          state.settings.localWhisperModelPath = res.path;
          renderWhisperCatalog();
          toast('Đã nạp file model Whisper!', 'success');
        }
      } catch (err) {
        toast(err.message, 'error');
      }
    });

    $('cancelWhisperDownloadBtn').addEventListener('click', async () => {
      await api('/api/whisper/cancel', { method: 'POST' });
    });

    $('openRecordingsFolderBtn').addEventListener('click', async () => {
      await api('/api/dialogs/open-recordings', { method: 'POST' });
    });

    $('openLogsFolderBtn').addEventListener('click', async () => {
      await api('/api/dialogs/open-logs', { method: 'POST' });
    });

    $('autoProcessCheckbox').addEventListener('change', async (e) => {
      if (!state.settings) return;
      state.settings.autoSummarizeAfterTranscribe = !!e.target.checked;
      await api('/api/settings', { method: 'POST', body: JSON.stringify(state.settings) }).catch(() => {});
    });

    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') {
        $('pasteModal').classList.add('hidden');
        $('exportMenu').classList.add('hidden');
      }
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
        e.preventDefault();
        const view = activeViewId();
        if (view === 'viewSettings') {
          saveAllSettings();
        } else if (view === 'viewMeeting') {
          if (!$('summaryEditor').classList.contains('hidden')) {
            saveSummaryEdits();
          } else if (!$('transcriptEditor').classList.contains('hidden')) {
            saveTranscriptEdits();
          } else if (!$('tabNotes').classList.contains('hidden')) {
            saveNotesEdits();
          }
        }
      }
    });
  }

  document.addEventListener('DOMContentLoaded', () => {
    wireEvents();
    bootstrap().catch((err) => {
      console.error(err);
      toast(`Lỗi khởi động ứng dụng: ${err.message}`, 'error');
    });
  });
})();
