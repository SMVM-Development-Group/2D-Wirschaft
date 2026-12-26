using UnityEngine;

/// <summary>
/// Pooled, volume-controlled Audio Manager.
/// Fixes & Improvements:
/// - Eliminates per-frame FindObjectsByType<Villager>() lag (uses VillagerManager.ActiveVillagers at 4Hz!)
/// - Eliminates per-click GameObject + AudioSource instantiation leak (uses pooled SFX sources!)
/// - Persisted Master / Ambient / SFX volume sliders for the Pause/Settings menu
/// - Uses ALL Resources/Sound clips (select, notification, hammer, demolish, melee, bow, cannon) with pitch variety
/// </summary>
public class AudioManager : MonoBehaviour
{
    public static AudioManager Instance { get; private set; }

    private const float NearPeopleZoomThreshold = 14f;
    private const float AmbientFadeSpeed = 0.8f;
    private const float AudibleWorldRadius = 38f;

    public float MasterVolume { get; private set; } = 0.85f;
    public float AmbientVolume { get; private set; } = 0.65f;
    public float SfxVolume { get; private set; } = 0.90f;

    private AudioSource ambientSource;
    private AudioSource nearPeopleSource;
    private AudioSource uiSource;
    private AudioSource[] worldSfxPool;
    private int worldPoolIndex;

    private Camera mainCam;
    private AudioClip outsideBirdClip;
    private AudioClip nearPeopleClip;
    private AudioClip notificationClip;
    private AudioClip selectClip;
    private AudioClip hammerClip;
    private AudioClip demolishClip;
    private AudioClip steelHammerClip;
    private AudioClip woodHitClip;

    private bool nearPeopleStarted;
    private float nextNearCheckTime;
    private bool cachedNearUnits;
    private float lastWorldSfxTime;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        MasterVolume = PlayerPrefs.GetFloat("Audio_Master", 0.85f);
        AmbientVolume = PlayerPrefs.GetFloat("Audio_Ambient", 0.65f);
        SfxVolume = PlayerPrefs.GetFloat("Audio_SFX", 0.90f);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        mainCam = Camera.main;

        outsideBirdClip = Resources.Load<AudioClip>("Sound/outsideandbird");
        nearPeopleClip = Resources.Load<AudioClip>("Sound/nearpeople");
        notificationClip = Resources.Load<AudioClip>("Sound/notification");
        selectClip = Resources.Load<AudioClip>("Sound/select");
        hammerClip = Resources.Load<AudioClip>("Sound/multiplehammerhit");
        demolishClip = Resources.Load<AudioClip>("Sound/abrissbotablegen");
        steelHammerClip = Resources.Load<AudioClip>("Sound/stealhammer");
        woodHitClip = Resources.Load<AudioClip>("Sound/woodhit");

        ambientSource = CreateSource("AmbientBirds", true, 0.4f);
        nearPeopleSource = CreateSource("NearPeople", true, 0f);
        uiSource = CreateSource("UISfx", false, 1f);

        worldSfxPool = new AudioSource[6];
        for (int i = 0; i < worldSfxPool.Length; i++)
        {
            worldSfxPool[i] = CreateSource($"WorldSfx_{i}", false, 0.85f);
        }

        ambientSource.clip = outsideBirdClip;
        nearPeopleSource.clip = nearPeopleClip;
        ApplyVolumes();

        if (ambientSource.clip != null) ambientSource.Play();
    }

    public void SetVolumes(float master, float ambient, float sfx)
    {
        MasterVolume = Mathf.Clamp01(master);
        AmbientVolume = Mathf.Clamp01(ambient);
        SfxVolume = Mathf.Clamp01(sfx);
        PlayerPrefs.SetFloat("Audio_Master", MasterVolume);
        PlayerPrefs.SetFloat("Audio_Ambient", AmbientVolume);
        PlayerPrefs.SetFloat("Audio_SFX", SfxVolume);
        ApplyVolumes();
    }

    private void ApplyVolumes()
    {
        if (ambientSource != null) ambientSource.volume = 0.42f * AmbientVolume * MasterVolume;
        if (uiSource != null) uiSource.volume = SfxVolume * MasterVolume;
    }

    private void Update()
    {
        if (mainCam == null) mainCam = Camera.main;
        UpdateNearPeopleAmbient();
    }

    // ── UI Sounds ────────────────────────────────────────────────────────────

    public void PlaySelectSound()
    {
        if (uiSource == null || selectClip == null) return;
        uiSource.pitch = Random.Range(0.96f, 1.05f);
        uiSource.PlayOneShot(selectClip, 0.65f * SfxVolume * MasterVolume);
    }

    public void PlayErrorSound()
    {
        if (uiSource == null) return;
        AudioClip clip = woodHitClip != null ? woodHitClip : selectClip;
        if (clip == null) return;
        uiSource.pitch = 0.72f;
        uiSource.PlayOneShot(clip, 0.6f * SfxVolume * MasterVolume);
    }

    public void PlayNotificationSound()
    {
        if (uiSource == null || notificationClip == null) return;
        uiSource.pitch = 1.0f;
        uiSource.PlayOneShot(notificationClip, 0.75f * SfxVolume * MasterVolume);
    }

    // ── World & Combat Sounds ────────────────────────────────────────────────

    public void PlayConstructionSound(Vector3 worldPos) => PlayWorldPooled(hammerClip, worldPos, 0.45f, 0.92f, 1.08f);
    public void PlayDemolishSound(Vector3 worldPos)     => PlayWorldPooled(demolishClip ?? woodHitClip, worldPos, 0.65f, 0.9f, 1.05f);
    public void PlayMeleeSound(Vector3 worldPos)        => PlayWorldPooled(steelHammerClip ?? woodHitClip, worldPos, 0.42f, 0.9f, 1.15f);
    public void PlayBowSound(Vector3 worldPos)          => PlayWorldPooled(woodHitClip ?? selectClip, worldPos, 0.35f, 1.15f, 1.32f);
    public void PlayCannonSound(Vector3 worldPos)       => PlayWorldPooled(demolishClip ?? hammerClip, worldPos, 0.72f, 0.62f, 0.75f);

    private void PlayWorldPooled(AudioClip clip, Vector3 worldPos, float baseVol, float minPitch, float maxPitch)
    {
        if (clip == null || worldSfxPool == null || worldSfxPool.Length == 0) return;
        if (Time.unscaledTime - lastWorldSfxTime < 0.05f) return;

        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;

        float audible = Mathf.Max(AudibleWorldRadius, mainCam.orthographicSize * 1.6f);
        float dist = Vector2.Distance(mainCam.transform.position, worldPos);
        if (dist > audible) return;

        float falloff = Mathf.Clamp01(1f - (dist / audible) * 0.75f);
        AudioSource src = worldSfxPool[worldPoolIndex];
        worldPoolIndex = (worldPoolIndex + 1) % worldSfxPool.Length;

        src.pitch = Random.Range(minPitch, maxPitch);
        src.PlayOneShot(clip, baseVol * falloff * SfxVolume * MasterVolume);
        lastWorldSfxTime = Time.unscaledTime;
    }

    private AudioSource CreateSource(string sourceName, bool loop, float volume)
    {
        GameObject sourceGO = new GameObject(sourceName);
        sourceGO.transform.SetParent(transform, false);
        AudioSource source = sourceGO.AddComponent<AudioSource>();
        source.loop = loop;
        source.playOnAwake = false;
        source.volume = volume;
        source.spatialBlend = 0f;
        return source;
    }

    private void UpdateNearPeopleAmbient()
    {
        if (nearPeopleSource == null || nearPeopleSource.clip == null || mainCam == null) return;

        if (Time.unscaledTime >= nextNearCheckTime)
        {
            nextNearCheckTime = Time.unscaledTime + 0.25f;
            cachedNearUnits = mainCam.orthographicSize <= NearPeopleZoomThreshold && HasUnitsNearCamera();
        }

        float targetVol = cachedNearUnits ? (0.35f * AmbientVolume * MasterVolume) : 0f;

        if (cachedNearUnits && !nearPeopleStarted)
        {
            nearPeopleSource.time = Random.Range(0f, Mathf.Max(0.1f, nearPeopleSource.clip.length - 0.5f));
            nearPeopleSource.Play();
            nearPeopleStarted = true;
        }

        nearPeopleSource.volume = Mathf.MoveTowards(nearPeopleSource.volume, targetVol, Time.unscaledDeltaTime * AmbientFadeSpeed);

        if (nearPeopleStarted && nearPeopleSource.volume <= 0.001f && !cachedNearUnits)
        {
            nearPeopleSource.Stop();
            nearPeopleStarted = false;
        }
    }

    private bool HasUnitsNearCamera()
    {
        Vector2 camPos = mainCam.transform.position;
        float radius = mainCam.orthographicSize * 1.3f;

        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s != null && Vector2.Distance(camPos, s.Position2D) <= radius) return true;
        }

        if (VillagerManager.Instance != null)
        {
            var list = VillagerManager.Instance.ActiveVillagers;
            for (int i = 0; i < list.Count; i++)
            {
                Villager v = list[i];
                if (v != null && Vector2.Distance(camPos, v.transform.position) <= radius) return true;
            }
        }

        return false;
    }
}
