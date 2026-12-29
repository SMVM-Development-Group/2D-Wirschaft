using UnityEngine;

/// <summary>
/// Spatial RTS Audio Manager with multi-voice cue pooling, proper zoom attenuation,
/// full clip variety, and clean Voyage loading silence (eliminates double surf/birds!).
/// </summary>
public class AudioManager : MonoBehaviour
{
    public static AudioManager Instance { get; private set; }
    public float MasterVolume { get; private set; } = 0.85f;
    public float AmbientVolume { get; private set; } = 0.65f;
    public float SfxVolume { get; private set; } = 0.90f;

    private enum Cue { Work, Place, Complete, Production, Cargo, Demolition, Melee, Bow, Cannon, Recruit, Count }
    private sealed class Voice
    {
        public AudioSource source;
        public Vector2 position;
        public float radius, gain;
    }

    private const int VoicesPerCue = 3;
    private readonly Voice[,] voicePool = new Voice[(int)Cue.Count, VoicesPerCue];
    private readonly float[] cueNextTime = new float[(int)Cue.Count];
    private readonly System.Random variation = new System.Random();

    private Camera mainCam;
    private AudioSource birds, people, sea, click, message, error;
    private AudioClip hammerA, hammerB, multiHammer, timber, woodHit, steel, rubble, demolishFall, bow, cannon, coins, notification, selectClip;
    private float nextCheck, water, crowd, nextClick, nextMessage, nextError;
    private int clickFrame = -1, feedbackFrame = -1;
    private bool initialized;
    private float Effects => MasterVolume * SfxVolume;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        MasterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat("Audio_Master", 0.85f));
        AmbientVolume = Mathf.Clamp01(PlayerPrefs.GetFloat("Audio_Ambient", 0.65f));
        SfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat("Audio_SFX", 0.90f));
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
        multiHammer = Load("multiplehammerhit") ?? hammerA;
        timber = Load("impactPlank_medium_001") ?? Load("timber");
        woodHit = Load("impactWood_medium_003") ?? Load("woodhit") ?? timber;
        steel = Load("stealhammer");
        rubble = Load("rubble");
        demolishFall = Load("abrissbotablegen") ?? rubble;
        bow = Load("bow");
        cannon = Load("cannon");
        coins = Load("coins");
        notification = Load("notification");
        selectClip = Load("select") ?? Load("click");

        birds = Source("Birds", Load("outsideandbird"));
        people = Source("People", Load("nearpeople"));
        sea = Source("Sea", Load("surf"));
        click = Source("Click");
        click.clip = selectClip;
        error = Source("Error");
        error.clip = woodHit;
        message = Source("Message");

        for (int c = 0; c < (int)Cue.Count; c++)
            for (int k = 0; k < VoicesPerCue; k++)
                voicePool[c, k] = new Voice { source = Source($"{(Cue)c}_{k}") };

        initialized = true;
    }

    public void SetVolumes(float master, float ambient, float sfx)
    {
        MasterVolume = Mathf.Clamp01(master);
        AmbientVolume = Mathf.Clamp01(ambient);
        SfxVolume = Mathf.Clamp01(sfx);
        PlayerPrefs.SetFloat("Audio_Master", MasterVolume);
        PlayerPrefs.SetFloat("Audio_Ambient", AmbientVolume);
        PlayerPrefs.SetFloat("Audio_SFX", SfxVolume);
        PlayerPrefs.Save();
    }

    public void PlaySelectSound() => clickFrame = Time.frameCount;

    public void PlayErrorSound()
    {
        feedbackFrame = Time.frameCount;
        if (!initialized || error == null || Time.unscaledTime < nextError || Effects <= 0f) return;
        nextError = Time.unscaledTime + 0.45f;
        error.volume = .32f * Effects;
        error.pitch = 0.90f;
        error.Play();
    }

    public void PlayNotificationSound(string key, NotificationType type)
    {
        if (!initialized) return;
        if (type == NotificationType.Warning) { PlayErrorSound(); return; }
        feedbackFrame = Time.frameCount;
        if (message == null || Effects <= 0f) return;
        bool trade = key == "trade_bought" || key == "trade_sold" || key == "trade_created";
        if (!trade && Time.unscaledTime < nextMessage) return;
        if (trade && message.clip == coins && message.isPlaying) return;
        nextMessage = Time.unscaledTime + 1.2f;
        message.clip = trade ? coins : notification;
        message.volume = (trade ? .32f : .40f) * Effects;
        message.pitch = type == NotificationType.Combat ? 0.84f : type == NotificationType.Success ? 1.10f : 1f;
        message.Play();
    }

    // Generous audible radii so default zoom (20–40) hears the living world clearly!
    public void PlayConstructionSound(Vector3 p) =>
        Play(Cue.Work, variation.Next(5) == 0 ? multiHammer : (variation.Next(2) == 0 ? hammerA : hammerB), p, 18f, 0.13f, 2.8f);
    public void PlayPlacementSound(Vector3 p) => Play(Cue.Place, timber, p, 28f, 0.36f, 0.18f, 1.05f);
    public void PlayCompleteSound(Vector3 p) => Play(Cue.Complete, steel, p, 28f, 0.24f, 1.1f, 1.16f);
    public void PlayCargoSound(Vector3 p) => Play(Cue.Cargo, woodHit, p, 28f, 0.36f, 0.45f, 0.92f);
    public void PlayRecruitSound(Vector3 p) => Play(Cue.Recruit, steel, p, 28f, 0.24f, 0.9f, 0.86f);
    public void PlayDemolishSound(Vector3 p) => Play(Cue.Demolition, variation.Next(2) == 0 ? rubble : demolishFall, p, 38f, 0.26f, 0.45f);
    public void PlayMeleeSound(Vector3 p) => Play(Cue.Melee, steel, p, 30f, 0.26f, 0.10f);
    public void PlayBowSound(Vector3 p) => Play(Cue.Bow, bow, p, 32f, 0.28f, 0.09f);
    public void PlayCannonSound(Vector3 p) => Play(Cue.Cannon, cannon, p, 52f, 0.52f, 0.18f);

    public void PlayProductionSound(Vector3 p, string resource)
    {
        bool metal = resource == "eisen" || resource == "gold" || resource == "stein";
        Play(Cue.Production, metal ? steel : woodHit, p, 20f, metal ? 0.12f : 0.18f, 3.2f, 0.96f);
    }

    private void Play(Cue cue, AudioClip clip, Vector2 position, float radius, float gain, float interval, float pitch = 1f)
    {
        if (!initialized || mainCam == null || clip == null || Effects <= 0f || Voyage.Loading) return;
        int cIdx = (int)cue;
        if (Time.unscaledTime < cueNextTime[cIdx]) return;

        // Pick first idle voice in the pool for this cue family
        Voice freeVoice = null;
        for (int k = 0; k < VoicesPerCue; k++)
        {
            Voice candidate = voicePool[cIdx, k];
            if (candidate != null && candidate.source != null && !candidate.source.isPlaying)
            {
                freeVoice = candidate;
                break;
            }
        }
        if (freeVoice == null) return;

        freeVoice.position = position;
        freeVoice.radius = radius;
        freeVoice.gain = gain;
        if (!Mix(freeVoice)) return;

        cueNextTime[cIdx] = Time.unscaledTime + interval;
        freeVoice.source.clip = clip;
        freeVoice.source.pitch = pitch * (0.93f + 0.14f * (float)variation.NextDouble());
        freeVoice.source.Play();
    }

    // Smooth RTS orthographic spatial mixing that stays crisp and audible at normal strategy zoom (15–48)!
    private bool Mix(Voice v)
    {
        Vector2 delta = v.position - (Vector2)mainCam.transform.position;
        float zoom = Mathf.Max(0.01f, mainCam.orthographicSize);
        // Project through the actual view so panning follows the rotated 3D camera.
        Vector3 screen = IslesView.Viewport(mainCam, v.position);
        float x = (screen.x - .5f) * 2f;
        float edge = Mathf.Max(Mathf.Abs(x), Mathf.Abs((screen.y - .5f) * 2f));
        // Stop off-screen and distant construction noise even when zoomed far out.
        float distance = Mathf.Max(delta.magnitude / Mathf.Max(v.radius, zoom * .75f), edge);
        float proximity = 1f - Mathf.SmoothStep(0f, 1f, distance);
        float detail = Mathf.Lerp(1f, 0.13f, Mathf.InverseLerp(18f, 75f, zoom));
        v.source.panStereo = Mathf.Clamp(x * 0.62f, -0.62f, 0.62f);
        v.source.volume = v.gain * Effects * proximity * detail;
        return v.source.volume > 0.001f;
    }

    private void LateUpdate()
    {
        if (!initialized) return;
        if (mainCam == null) mainCam = Camera.main;

        click.volume = 0.23f * Effects;
        error.volume = 0.32f * Effects;
        message.volume = (message.clip == coins ? 0.32f : 0.40f) * Effects;

        if (clickFrame == Time.frameCount && feedbackFrame != clickFrame && Time.unscaledTime >= nextClick && Effects > 0f)
        {
            nextClick = Time.unscaledTime + 0.08f;
            click.pitch = 0.97f + 0.06f * (float)variation.NextDouble();
            click.Play();
        }

        for (int c = 0; c < (int)Cue.Count; c++)
            for (int k = 0; k < VoicesPerCue; k++)
            {
                Voice v = voicePool[c, k];
                if (v != null && v.source.isPlaying && (mainCam == null || !Mix(v)))
                    v.source.Stop();
            }

        if (Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + 0.25f;
            SampleEnvironment();
        }

        // Mute GameScene ambience while Voyage's own harbor surf/birds are still playing!
        float ambient = (mainCam == null || Voyage.Loading) ? 0f : MasterVolume * AmbientVolume;
        bool night = DayNightManager.Instance != null && DayNightManager.Instance.IsNight();
        Fade(birds, ambient * (night ? 0.035f : 0.42f) * (1f - water));
        Fade(sea, ambient * 0.17f * water);
        Fade(people, ambient * 0.26f * crowd);
    }

    private void Fade(AudioSource source, float target)
    {
        if (source == null) return;
        source.volume = Mathf.Lerp(source.volume, target, 1f - Mathf.Exp(-3f * Time.unscaledDeltaTime));
        if (Mathf.Abs(source.volume - target) < 0.0005f || target == 0f && source.volume < 0.002f)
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
                {
                    Vector2 sample = center + IslesView.GroundDelta(mainCam, new Vector2(x * mainCam.aspect, y)) * zoom * 0.55f;
                    if (!IslandManager.IsLand(sample) || IslandManager.IsLake(sample))
                        water += 1f / 9f;
                }
        }
        if (zoom >= 38f) return;
        float radius = Mathf.Min(16f, zoom);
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
            if (soldier != null && soldier.IsOwnedByLocalPlayer && !soldier.IsDead && !soldier.isEmbarked &&
                soldier.gameObject.activeInHierarchy && (soldier.Position2D - center).sqrMagnitude < radius * radius) count++;
        }
        crowd = count * 0.2f * (1f - Mathf.InverseLerp(12f, 38f, zoom));
    }
}
