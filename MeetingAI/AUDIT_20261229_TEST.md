# MeetingAI 1.0.1 TEST — audit 29/12/2026

Baseline: Drive full-source ZIP 806,934 bytes, SHA-256
`7337a6704122faba4d51465defb24d6a92df44cbddfc3910d0e16c67dac98a1b`.
ZIP CRC verified. Preserve original backup and EXE.

## Fixes
- Offline default STT = local Whisper. Local summary of recording without transcript invokes pipeline; explicit local pipeline always uses Whisper even if old settings had cloud STT. Use existing installed model, no unrequested model download and no API fallback. Existing transcript is retained; empty recognition cannot replace it. Imported file auto-processes only if user enabled auto processing and chose offline summary.
- STT/LLM HTTP 401/403 display provider and actionable explanation without echoing response body or keys.
- Authenticated local API session per launch (fragment stripped, header required; HttpOnly SameSite cookie limited to audio/export GET). Anonymous local requests cannot read settings or control recording; external origin and same-site other-port browser requests rejected.
- Defensive upload cleanup/invalid duration checks, bounded JSON, unique recording paths, record finalization serialization and atomic job admission.
- Settings persist candidate before publishing in-memory; Windows DPAPI encryption failure no longer stores the secret as plaintext.
- File deletion boundary prevents deleting similarly named external folder. No meeting files, keys, logs, user records, or binary EXE in Git.

## Verification
JS parse and 139 DOM references checked locally. CI must run .NET Core tests, real synthetic speech + verified Whisper model on Windows, and publish self-contained TEST EXE. No actual microphone/Teams/Zoom, WebView2 or provider API account has been verified. First model download required if no local model exists; no audio is uploaded in local mode. Not a release.

- Follow-up 04:48: Gemini quick selection routes STT to Gemini Audio (not OpenAI); OpenAI/Groq route to their own audio engines. Other providers retain explicit STT settings. Regression sends only mock Gemini requests and verifies key isolation.

- Follow-up 04:50: quick STT selector defaults to Auto, explicit choice can mix local or cloud STT with independent summarizer. Dedicated local action always selects Whisper + offline summary. Integration fixture verifies explicit Gemini Audio + local summary sends only one mocked audio request, no cloud summary.
