/* Local contextual assistant: fixed, actionable guidance, never echo credentials or transcript. */
(function (root) {
  'use strict';
  const tips = {
    model: {key:'model', title:'Chưa có model Whisper', body:'Anh tải model Small một lần để nhận diện offline nhé.', action:'stt', label:'Mở cài đặt STT'},
    auth: {key:'auth', title:'API Key không hợp lệ', body:'Kiểm tra đúng nhà cung cấp và API Key. Anh có thể dùng Whisper Offline nếu chưa có key.', action:'provider', label:'Kiểm tra API'},
    denied: {key:'denied', title:'API chưa được cấp quyền', body:'Kiểm tra quyền sử dụng model của nhà cung cấp. Không cần đổi key ngẫu nhiên.', action:'provider', label:'Kiểm tra API'},
    quota: {key:'quota', title:'API đang giới hạn yêu cầu', body:'Đợi rồi thử lại hoặc chuyển sang xử lý offline để tránh yêu cầu lặp.', action:'provider', label:'Cài đặt AI'},
    disk: {key:'disk', title:'Ổ đĩa sắp đầy', body:'Anh giải phóng dung lượng hoặc dừng và lưu phần đã ghi để tránh mất dữ liệu.', action:'studio', label:'Về ghi âm'},
    fault: {key:'fault', title:'Thu âm bị gián đoạn', body:'Bấm Dừng & Lưu để giữ phần đã ghi. Kiểm tra thiết bị và dung lượng trước khi ghi tiếp.', action:'studio', label:'Về ghi âm'},
    device: {key:'device', title:'Thiết bị thu âm cần kiểm tra', body:'Kiểm tra lại loa, tai nghe hoặc micro đang dùng trong cuộc họp.', action:'studio', label:'Kiểm tra thiết bị'},
    quiet: {key:'quiet', title:'Chưa thấy tín hiệu âm thanh', body:'Hơn 20 giây chưa có tín hiệu đáng kể. Có thể phòng đang im lặng; anh kiểm tra âm lượng và thiết bị nhé.', action:'studio', label:'Kiểm tra thiết bị'},
    micQuiet: {key:'micQuiet', title:'Micro chưa có tín hiệu', body:'Loa có âm thanh nhưng micro chưa có tín hiệu đáng kể. Nếu anh đang nói, kiểm tra đúng micro và quyền Windows.', action:'studio', label:'Kiểm tra thiết bị'},
    systemQuiet: {key:'systemQuiet', title:'Loa chưa có tín hiệu', body:'Micro có âm thanh nhưng loa chưa có tín hiệu đáng kể. Nếu người bên kia đang nói, đối chiếu loa/tai nghe trong Teams hoặc Zoom.', action:'studio', label:'Kiểm tra thiết bị'},
    recovery: {key:'recovery', title:'Đã khôi phục bản ghi', body:'Anh kiểm tra phần cuối âm thanh trong lịch sử trước khi nhận diện lại.', action:'studio', label:'Xem lịch sử'},
    audio: {key:'audio', title:'File ghi âm chưa hợp lệ', body:'Thử chọn file WAV, MP3 hoặc M4A có thể phát được. File gốc vẫn giữ nguyên.', action:'studio', label:'Về ghi âm'},
    network: {key:'network', title:'Chưa kết nối được dịch vụ AI', body:'Kiểm tra kết nối hoặc dùng Whisper Offline để tiếp tục mà không cần Internet.', action:'provider', label:'Cài đặt AI'},
    caption: {key:'caption', title:'Phụ đề tạm dừng', body:'Bản ghi chính vẫn tiếp tục nếu không có lỗi thu âm. Anh có thể tắt phụ đề và nhận diện đầy đủ sau cuộc họp.', action:'studio', label:'Về ghi âm'},
    review: {key:'review', title:'Biên bản cần đối chiếu lại', body:'Văn bản đã thay đổi hoặc còn điểm cần kiểm tra. Anh rà lại rồi tạo biên bản mới trước khi xuất.', action:'meeting', label:'Về cuộc họp'}
  };
  function fromError(message) {
    const x = String(message || '').toLowerCase();
    if (/\b401\b|api key không hợp lệ|incorrect api key/.test(x)) return tips.auth;
    if (/\b403\b|chưa được cấp quyền/.test(x)) return tips.denied;
    if (/\b429\b|quota|rate limit/.test(x)) return tips.quota;
    if (/dung lượng|ổ đĩa|disk full|no space/.test(x)) return tips.disk;
    if (/chưa chọn hoặc chưa tải model|chưa tải model whisper|chưa có model whisper|chưa chọn model whisper/.test(x)) return tips.model;
    if (/micro|tai nghe|thiết bị loa|thiết bị ghi âm/.test(x)) return tips.device;
    if (/file ghi âm rất ngắn|im lặng|file âm thanh.*không hợp lệ|file.*rỗng|không chuẩn hóa được âm thanh/.test(x)) return tips.audio;
    if (/mất kết nối|không thể kết nối|timeout|timed out/.test(x)) return tips.network;
    return null;
  }
  function activeSignal(status) {
    const sys = Number(status?.systemLevel) || 0, mic = Number(status?.micLevel) || 0;
    return status?.mode === 'MicOnly' ? mic : status?.mode === 'SystemOnly' ? sys : Math.max(sys,mic);
  }
  function observeRecording(status, silentFrom) {
    if (!status?.isRecording || status.isPaused) return {silentFrom:null, tip:null};
    if (status.hasRecordingFault) return {silentFrom:null, tip:tips.fault};
    const warning = fromError(status.warningMessage);
    if (warning) return {silentFrom:null,tip:warning};
    if (status.liveCaption?.state === 'error') return {silentFrom:null,tip:fromError(status.liveCaption.message) || tips.caption};
    const now = Number(status.elapsedSeconds);
    if (!Number.isFinite(now) || now < 0 || activeSignal(status) >= 0.01) return {silentFrom:null,tip:null};
    const start = silentFrom == null || silentFrom > now ? now : silentFrom;
    return {silentFrom:start, tip:now-start >= 20 ? tips.quiet : null};
  }
  function sourceState(status, source) {
    if (!status?.isRecording) return 'idle';
    const requested=source==='system' ? status.mode!=='MicOnly' : status.mode!=='SystemOnly';
    if (!requested) return 'disabled';
    if (status.isPaused) return 'paused';
    const active=source==='system' ? status.systemSourceActive : status.micSourceActive;
    if (active === false || status.hasRecordingFault) return 'failed';
    const level=Number(source==='system'?status.systemLevel:status.micLevel)||0;
    return level>=0.01 ? 'signal' : 'quiet';
  }
  // Per-channel advisory only after sustained asymmetry; natural silence is not treated as failure.
  function observeSources(status, previous = {}) {
    if (!status?.isRecording || status.isPaused || status.mode!=='Both' || status.isAudioCheck ||
        status.hasRecordingFault || status.systemSourceActive!==true || status.micSourceActive!==true)
      return {system:null,mic:null,tip:null};
    const now=Number(status.elapsedSeconds);
    if (!Number.isFinite(now)) return {system:null,mic:null,tip:null};
    const sys=sourceState(status,'system'), mic=sourceState(status,'mic');
    function channel(quiet, otherSignal, prior) {
      if (!quiet) return null;
      const p=prior && prior.since<=now ? {...prior} : {since:now,otherSeconds:0,lastSecond:-1};
      const second=Math.floor(now);
      if (otherSignal && second!==p.lastSecond) {p.otherSeconds++;p.lastSecond=second;}
      return p;
    }
    const system=channel(sys==='quiet',mic==='signal',previous.system);
    const micro=channel(mic==='quiet',sys==='signal',previous.mic);
    // Require evidence from the other source in at least three distinct seconds.
    // A conversation can legitimately be one-sided; always phrase advice conditionally.
    const tip=system && now-system.since>=45 && system.otherSeconds>=3 && mic==='signal' ? tips.systemQuiet
      : micro && now-micro.since>=45 && micro.otherSeconds>=3 && sys==='signal' ? tips.micQuiet : null;
    return {system,mic:micro,tip};
  }
  function stepAudioCheck(status, previous={}) {
    const elapsed=Number(status?.elapsedSeconds)||0, both=status.mode==='Both';
    const phase=both?(elapsed<10?'system':elapsed<20?'mic':'complete'):(elapsed<10?(status.mode==='SystemOnly'?'system':'mic'):'complete');
    const out={systemSeen:!!previous.systemSeen,micSeen:!!previous.micSeen,phase};
    if (status.isRecording && status.isAudioCheck && !status.isPaused && !status.hasRecordingFault) {
      if (phase==='system' && sourceState(status,'system')==='signal') out.systemSeen=true;
      if (phase==='mic' && sourceState(status,'mic')==='signal') out.micSeen=true;
    }
    return out;
  }
  function shouldNotify(tip, enabled, alerts, now, last) {
    return !!tip && !!enabled && !!alerts && (!last.has(tip.key) || now-last.get(tip.key) >= 120000);
  }
  function localVietnameseVoice(voices) {
    return (voices || []).find(v => v.localService === true && /^vi(?:-|$)/i.test(v.lang || '')) || null;
  }
  const api = {tips,fromError,observeRecording,sourceState,observeSources,stepAudioCheck,shouldNotify,localVietnameseVoice};
  if (typeof module !== 'undefined' && module.exports) module.exports=api;
  else root.MeetingAssistantRules=Object.freeze(api);
})(typeof globalThis !== 'undefined' ? globalThis : this);
