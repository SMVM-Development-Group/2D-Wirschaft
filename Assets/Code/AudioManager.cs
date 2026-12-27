using UnityEngine;

public class AudioManager : MonoBehaviour
{
    public static AudioManager Instance { get; private set; }
    public float MasterVolume { get; private set; } = 0.85f;
    public float AmbientVolume { get; private set; } = 0.65f;
    public float SfxVolume { get; private set; } = 0.90f;

    // One independent voice per family. Repeated events never stack or retune an active clip.
    private enum Cue { Work, Place, Complete, Production, Cargo, Demolition, Melee, Bow, Cannon, Recruit, Count }
    private sealed class Voice
    {
        public AudioSource source;
        public Vector2 position;
        public float radius, gain, nextTime;
    }
    private readonly Voice[] voices = new Voice[(int)Cue.Count];
    private readonly System.Random variation = new System.Random();
    private Camera mainCam;
    private AudioSource birds, people, sea, click, message, error;
    private AudioClip hammerA, hammerB, timber, steel, rubble, bow, cannon, coins, notification;
    private float nextCheck, water, crowd, nextClick, nextMessage, nextError;
    private int clickFrame = -1, feedbackFrame = -1;
    private float Effects => MasterVolume * SfxVolume;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        MasterVolume = PlayerPrefs.GetFloat("Audio_Master", 0.85f);
        AmbientVolume = PlayerPrefs.GetFloat("Audio_Ambient", 0.65f);
        SfxVolume = PlayerPrefs.GetFloat("Audio_SFX", 0.90f);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private static AudioClip Load(string name) => Resources.Load<AudioClip>("Sound/" + name);

    private AudioSource Source(string label, AudioClip loop = null)
    {
        var obj = new GameObject(label);
        obj.transform.SetParent(transform, false);
        var source = obj.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.volume = 0f;
        source.spatialBlend = 0f;
        if (loop != null)
        {
            source.loop = true;
            source.clip = loop;
            source.Play();
        }
        return source;
    }

    private void Start()
    {
        mainCam = Camera.main;
        hammerA = Load("hammerA");
        hammerB = Load("hammerB");
        timber = Load("timber");
        steel = Load("stealhammer");
        rubble = Load("rubble");
        bow = Load("bow");
        cannon = Load("cannon");
        coins = Load("coins");
        notification = Load("notification");
        birds = Source("Birds", Load("outsideandbird"));
        people = Source("People", Load("nearpeople"));
        sea = Source("Sea", Load("surf"));
        click = Source("Click");
        click.clip = Load("click");
        error = Source("Error");
        error.clip = timber;
        message = Source("Message");
        for (int i = 0; i < voices.Length; i++)
            voices[i] = new Voice { source = Source(((Cue)i).ToString()) };
    }

    public void SetVolumes(float master, float ambient, float sfx)
    {
        MasterVolume = Mathf.Clamp01(master);
        AmbientVolume = Mathf.Clamp01(ambient);
        SfxVolume = Mathf.Clamp01(sfx);
        PlayerPrefs.SetFloat("Audio_Master", MasterVolume);
        PlayerPrefs.SetFloat("Audio_Ambient", AmbientVolume);
        PlayerPrefs.SetFloat("Audio_SFX", SfxVolume);
    }

    public void PlaySelectSound() => clickFrame = Time.frameCount;

    public void PlayErrorSound()
    {
        feedbackFrame = Time.frameCount;
        if (error == null || Time.unscaledTime < nextError || Effects <= 0f) return;
        nextError = Time.unscaledTime + 0.55f;
        error.pitch = 0.74f;
        error.Play();
    }

    public void PlayNotificationSound(string key, NotificationType type)
    {
        if (type == NotificationType.Warning)
        {
            PlayErrorSound();
            return;
        }
        feedbackFrame = Time.frameCount;
        if (message == null || Effects <= 0f) return;
        bool trade = key == "trade_bought" || key == "trade_sold" || key == "trade_created";
        if (!trade && Time.unscaledTime < nextMessage) return;
        if (trade && message.clip == coins && message.isPlaying) return;
        nextMessage = Time.unscaledTime + 1.4f;
        message.clip = trade ? coins : notification;
        message.pitch = type == NotificationType.Combat ? 0.82f : type == NotificationType.Success ? 1.08f : 1f;
        message.Play();
    }

    public void PlayConstructionSound(Vector3 p) =>
        Play(Cue.Work, variation.Next(2) == 0 ? hammerA : hammerB, p, 12f, 0.14f, 2.8f);
    public void PlayPlacementSound(Vector3 p) => Play(Cue.Place, timber, p, 17f, 0.41f, 0.32f, 1.16f);
    public void PlayCompleteSound(Vector3 p) => Play(Cue.Complete, steel, p, 15f, 0.22f, 1.6f, 1.25f);
    public void PlayCargoSound(Vector3 p) => Play(Cue.Cargo, timber, p, 14f, 0.38f, 0.9f, 0.87f);
    public void PlayRecruitSound(Vector3 p) => Play(Cue.Recruit, steel, p, 13f, 0.2f, 2f, 0.81f);
    public void PlayDemolishSound(Vector3 p) => Play(Cue.Demolition, rubble, p, 23f, 0.16f, 0.9f);
    public void PlayMeleeSound(Vector3 p) => Play(Cue.Melee, steel, p, 17f, 0.23f, 0.24f);
    public void PlayBowSound(Vector3 p) => Play(Cue.Bow, bow, p, 16f, 0.25f, 0.2f);
    public void PlayCannonSound(Vector3 p) => Play(Cue.Cannon, cannon, p, 34f, 0.48f, 0.65f);

    public void PlayProductionSound(Vector3 p, string resource)
    {
        bool metal = resource == "eisen" || resource == "gold" || resource == "stein";
        Play(Cue.Production, metal ? steel : timber, p, 9f, metal ? 0.1f : 0.19f, 4f, 0.94f);
    }

    private void Play(Cue cue, AudioClip clip, Vector2 position, float radius, float gain, float interval, float pitch = 1f)
    {
        Voice v = voices[(int)cue];
        if (v == null || mainCam == null || clip == null || Effects <= 0f ||
            Time.unscaledTime < v.nextTime || v.source.isPlaying) return;

        v.position = position;
        v.radius = radius;
        v.gain = gain;
        if (!Mix(v)) return;
        v.nextTime = Time.unscaledTime + interval;
        v.source.clip = clip;
        v.source.pitch = pitch * (0.93f + 0.14f * (float)variation.NextDouble());
        v.source.Play();
    }

    // Orthographic XY camera: fade at both the viewport edge and the physical hearing limit.
    private bool Mix(Voice v)
    {
        Vector2 delta = v.position - (Vector2)mainCam.transform.position;
        float zoom = Mathf.Max(0.01f, mainCam.orthographicSize);
        float x = delta.x / (zoom * mainCam.aspect);
        float edge = Mathf.Max(Mathf.Abs(x), Mathf.Abs(delta.y) / zoom);
        float distance = Mathf.Max(delta.magnitude / v.radius, edge);
        float proximity = 1f - Mathf.SmoothStep(0f, 1f, distance);
        float detail = 1f - Mathf.InverseLerp(v.radius * 0.65f, v.radius * 2f, zoom);
        v.source.panStereo = Mathf.Clamp(x * 0.65f, -0.65f, 0.65f);
        v.source.volume = v.gain * Effects * proximity * detail;
        return v.source.volume > 0.0001f;
    }

    private void LateUpdate()
    {
        if (mainCam == null) mainCam = Camera.main;
        click.volume = 0.32f * Effects;
        error.volume = 0.48f * Effects;
        message.volume = (message.clip == coins ? 0.36f : 0.57f) * Effects;
        // A button and its action can both request a click in the same frame.
        if (clickFrame == Time.frameCount && feedbackFrame != clickFrame && Time.unscaledTime >= nextClick && Effects > 0f)
        {
            nextClick = Time.unscaledTime + 0.09f;
            click.pitch = 0.97f + 0.06f * (float)variation.NextDouble();
            click.Play();
        }
        foreach (var v in voices)
            if (v.source.isPlaying && (mainCam == null || !Mix(v))) v.source.Stop();

        if (Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + 0.25f;
            SampleEnvironment();
        }
        float ambient = mainCam == null ? 0f : MasterVolume * AmbientVolume;
        bool night = DayNightManager.Instance != null && DayNightManager.Instance.IsNight();
        Fade(birds, ambient * (night ? 0.07f : 0.75f) * (1f - water));
        Fade(sea, ambient * 0.105f * water);
        Fade(people, ambient * 0.38f * crowd);
    }

    private void Fade(AudioSource source, float target)
    {
        source.volume = Mathf.Lerp(source.volume, target, 1f - Mathf.Exp(-3f * Time.unscaledDeltaTime));
        if (Mathf.Abs(source.volume - target) < 0.0005f || MasterVolume * AmbientVolume == 0f)
            source.volume = target;
    }

    private void SampleEnvironment()
    {
        water = crowd = 0f;
        if (mainCam == null) return;
        Vector2 center = mainCam.transform.position;
        float zoom = mainCam.orthographicSize;
        if (IslandManager.Instance != null && IslandManager.Instance.IslandCount > 0)
        {
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    if (!IslandManager.IsLand(center + new Vector2(x * mainCam.aspect, y) * zoom * 0.55f))
                        water += 1f / 9f;
        }
        if (zoom >= 18f) return;
        float radius = Mathf.Min(10f, zoom);
        int count = 0;
        var list = VillagerManager.Instance?.ActiveVillagers;
        if (list != null)
            for (int i = 0; i < list.Count && count < 5; i++)
            {
                var villager = list[i];
                if (villager != null && villager.gameObject.activeInHierarchy &&
                    ((Vector2)villager.transform.position - center).sqrMagnitude < radius * radius) count++;
            }
        for (int i = 0; i < Soldier.ActiveSoldiers.Count && count < 5; i++)
        {
            var soldier = Soldier.ActiveSoldiers[i];
            if (soldier != null && soldier.IsOwnedByLocalPlayer && !soldier.IsDead &&
                soldier.gameObject.activeInHierarchy && (soldier.Position2D - center).sqrMagnitude < radius * radius) count++;
        }
        crowd = count * 0.2f * (1f - Mathf.InverseLerp(8f, 18f, zoom));
    }
}
