package com.antam.seniorcare.engine;

import android.content.Context;
import android.speech.tts.TextToSpeech;

import java.util.Locale;

/**
 * Vietnamese Text-to-Speech voice assistant for elderly users.
 */
public final class VoiceAdvisor {
    private TextToSpeech tts;
    private boolean ready = false;
    private String pendingText = null;

    public VoiceAdvisor(Context context) {
        tts = new TextToSpeech(context.getApplicationContext(), status -> {
            if (status == TextToSpeech.SUCCESS) {
                int res = tts.setLanguage(new Locale("vi", "VN"));
                if (res == TextToSpeech.LANG_MISSING_DATA || res == TextToSpeech.LANG_NOT_SUPPORTED) {
                    tts.setLanguage(Locale.getDefault());
                }
                tts.setSpeechRate(0.92f); // Slightly slower, clearer pace for seniors
                ready = true;
                if (pendingText != null) {
                    speak(pendingText);
                    pendingText = null;
                }
            }
        });
    }

    public void speak(String text) {
        if (text == null || text.trim().isEmpty()) return;
        if (ready && tts != null) {
            tts.speak(text, TextToSpeech.QUEUE_FLUSH, null, "antam_tts_" + System.currentTimeMillis());
        } else {
            pendingText = text;
        }
    }

    public void stop() {
        if (tts != null) {
            tts.stop();
        }
    }

    public void shutdown() {
        if (tts != null) {
            tts.stop();
            tts.shutdown();
            tts = null;
        }
        ready = false;
    }
}
