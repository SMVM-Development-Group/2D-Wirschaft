using UnityEngine;

// Voyage survives the menu/lobby scene change. Keep its audio on the same object
// so a scene change never restarts the waves or creates a second AudioListener.
public sealed partial class Voyage
{
    enum Signal { Join, Leave, Ready, Unready, Chat, Error, Tick, Depart }
    AudioSource waves, shoreBirds, buttonVoice, roomVoice, chatVoice, launchVoice;
    AudioClip tap, wood, bell, confirmation;
    float ambienceGain, effectGain, nextButton, nextRoom, nextChat;

    AudioSource AddVoice(AudioClip loop = null)
    {
        var source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
        if (loop)
        {
            source.loop = true;
            source.clip = loop;
            source.Play();
        }
        return source;
    }

    void SetupSound()
    {
        RefreshAudioVolumes();
        waves = AddVoice(Resources.Load<AudioClip>("Sound/surf"));
        shoreBirds = AddVoice(Resources.Load<AudioClip>("Sound/outsideandbird"));
        tap = Resources.Load<AudioClip>("Sound/click");
        wood = Resources.Load<AudioClip>("Sound/timber");
        bell = Resources.Load<AudioClip>("Sound/stealhammer");
        confirmation = Resources.Load<AudioClip>("Sound/notification");
        buttonVoice = AddVoice();
        roomVoice = AddVoice();
        chatVoice = AddVoice();
        launchVoice = AddVoice();
    }

    internal void RefreshAudioVolumes()
    {
        float master = Mathf.Clamp01(PlayerPrefs.GetFloat("Audio_Master", 0.85f));
        ambienceGain = master * Mathf.Clamp01(PlayerPrefs.GetFloat("Audio_Ambient", 0.65f));
        effectGain = master * Mathf.Clamp01(PlayerPrefs.GetFloat("Audio_SFX", 0.90f));
    }

    void MixHarbor()
    {
        if (waves == null || shoreBirds == null) return;
        if (elapsed >= 2.6f)
        {
            if (waves.isPlaying) waves.Stop();
            if (shoreBirds.isPlaying) shoreBirds.Stop();
            return;
        }
        float gain = ambienceGain * Mathf.SmoothStep(0f, 1f, clock / 1.4f)
            * (1f - Mathf.SmoothStep(0f, 1f, elapsed / 2.6f));
        waves.volume = gain * Mathf.Lerp(0.13f, 0.085f, travel);
        shoreBirds.volume = gain * Mathf.Lerp(0.65f, 0.38f, travel);
    }

    void Sound(AudioSource voice, AudioClip clip, float gain, float pitch)
    {
        if (!voice || !clip || effectGain <= 0f) return;
        voice.clip = clip;
        voice.volume = effectGain * gain;
        voice.pitch = pitch;
        voice.Play();
    }

    void Click(bool setting = false)
    {
        if (launching || Time.unscaledTime < nextButton) return;
        nextButton = Time.unscaledTime + 0.09f;
        Sound(buttonVoice, tap, 0.31f, setting ? 1.18f : 1f);
    }

    void NotifyCrew(Signal signal)
    {
        float now = Time.unscaledTime;
        if (signal == Signal.Tick || signal == Signal.Depart)
        {
            if (signal == Signal.Tick) Sound(launchVoice, wood, 0.5f, 1.24f);
            else Sound(launchVoice, bell, 0.37f, 0.74f);
            return;
        }
        if (launching) return;
        if (signal == Signal.Chat)
        {
            if (now < nextChat) return;
            nextChat = now + 1.2f;
            Sound(chatVoice, tap, 0.28f, 1.48f);
            return;
        }
        if (now < nextRoom && signal != Signal.Error) return;
        nextRoom = now + 0.32f;
        switch (signal)
        {
            case Signal.Join: Sound(roomVoice, confirmation, 0.48f, 1.22f); break;
            case Signal.Leave: Sound(roomVoice, confirmation, 0.37f, 0.84f); break;
            case Signal.Ready: Sound(roomVoice, bell, 0.22f, 1.42f); break;
            case Signal.Unready: Sound(roomVoice, wood, 0.36f, 0.94f); break;
            case Signal.Error:
                if (buttonVoice) buttonVoice.Stop();
                Sound(roomVoice, wood, 0.5f, 0.72f);
                break;
        }
    }

    internal static void MenuError()
    {
        if (current) current.NotifyCrew(Signal.Error);
    }

    internal static void IncomingChat()
    {
        if (current && current.lobby)
        {
            current.NotifyCrew(Signal.Chat);
            current.OnIncomingChatMessage();
        }
    }
}
