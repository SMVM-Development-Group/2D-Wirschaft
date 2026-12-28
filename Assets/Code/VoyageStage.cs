using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using static UnityEngine.Mathf;

public sealed partial class Voyage
{
    Material stage;
    readonly Dictionary<string, Texture2D> art = new();
    RenderTexture frame;
    float chartAge;
    float clock, travel, elapsed, load, opacity, zoomTime, homeZoom;
    bool launching, spawned;
    Vector2 drift;
    readonly List<Canvas> hiddenHud = new();
    readonly List<CanvasGroup> fadingHud = new();
    readonly Vector4[] figures = new Vector4[8], poses = new Vector4[8];
    readonly List<Sailor> cast = new();

    class Sailor
    {
        public int actor, color, action;
        public float x, from, to, moved, duration, next, started = -10;
        public Label tag;
        public bool leaving;
    }

    // Keep shader, audio cues and the host's scene trigger on the same timeline.
    const float LaunchSpeed = 1.65f;
    int displayedPercent = -1;
    internal static bool ChartVisible => !current || current.elapsed >= 2.6f;
    internal static bool Loading => current && current.launching;

    void SetupStage()
    {
        stage = new Material(Asset<Shader>("Voyage"));
        foreach (string id in new[] { "coast", "brig", "palm", "room", "table", "ocean",
                                       "Sailor0", "Sailor1", "Sailor2", "Sailor3" })
            art[id == "table" ? "tableTop" : id] = Asset<Texture2D>(id);

        BindStage();
        int width = Screen.width >= 1920 ? 1920 : (Screen.width < 1366 ? 1280 : 1600);
        frame = new RenderTexture(width, width * 9 / 16, 0, RenderTextureFormat.ARGB32);
        frame.filterMode = FilterMode.Bilinear;
        painting.image = frame;
        stage.SetFloat("chartScale", 1);
        SceneManager.sceneLoaded += SceneLoaded;
    }

    void BindStage()
    {
        if (!stage) return;
        foreach (var layer in art) stage.SetTexture(layer.Key, layer.Value);
    }

    void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
        BindStage();
        if (scene.name == SceneNames.GameScene)
        {
            if (!launching && !lobby && travel == 0) { Destroy(gameObject); return; }
            Begin();
            HideHud();
        }
    }

    void HideHud()
    {
        foreach (var canvas in FindObjectsByType<Canvas>())
            if (canvas.enabled && canvas.isRootCanvas && canvas.renderMode != RenderMode.WorldSpace)
            {
                if (!hiddenHud.Contains(canvas)) hiddenHud.Add(canvas);
                canvas.enabled = false;
            }
    }

    void ResetVoyage()
    {
        if (elapsed >= 2.6f)
        {
            if (waves && waves.clip) waves.Play();
            if (shoreBirds && shoreBirds.clip) shoreBirds.Play();
        }
        launching = spawned = false;
        elapsed = zoomTime = load = homeZoom = chartAge = 0;
        if (stage)
        {
            stage.SetFloat("chartAge", 0);
            stage.SetFloat("chartScale", 1);
            stage.SetTexture("localCoast", null);
            stage.SetTexture("localGround", null);
        }
        hiddenHud.Clear();
        fadingHud.Clear();
        painting.style.opacity = 1;
        progress.text = "";
        displayedPercent = -1;
        foreach (var actor in cast) actor.tag?.RemoveFromHierarchy();
        cast.Clear();
    }

    internal static void Begin()
    {
        if (!current || Loading) return;
        current.launching = true;
        current.main.SetEnabled(false);
        int actorNum = PhotonNetwork.LocalPlayer != null ? PhotonNetwork.LocalPlayer.ActorNumber : 1;
        current.stage.SetVector("marker", new Vector4(165 * Sin(actorNum * 3.8f),
            72 * Cos(actorNum * 2.5f), 0, 0));
    }

    internal static void Generation(float fraction)
    {
        if (Loading) current.load = .55f + .4f * Clamp01(fraction);
    }

    internal static void Spawned()
    {
        if (!Loading || !IslandManager.Instance || !IslandManager.Instance.IsGenerated || !Camera.main) return;
        current.BindHome(IslandManager.Instance.LocalSurface);
        current.load = 1;
        current.spawned = true;
        current.HideHud();
    }

    void BindHome(MeshRenderer surface)
    {
        if (!surface || !GameManager.Instance || !stage) return;
        var material = surface.sharedMaterial;
        if (!material) return;
        var bounds = surface.bounds;
        var home = GameManager.Instance.LocalHomeIslandPos;
        float scale = Min(260f / Max(1f, bounds.size.x), 206f / Max(1f, bounds.size.y));
        stage.SetTexture("localCoast", material.GetTexture("_Coast"));
        stage.SetTexture("localGround", material.mainTexture);
        stage.SetVector("terrainData", new Vector4(material.GetFloat("_Biome"),
            material.GetFloat("_Variation"), bounds.size.x, bounds.size.y));
        stage.SetVector("homeData", new Vector4(bounds.center.x, bounds.center.y,
            home.x - bounds.center.x, bounds.center.y - home.y));
        stage.SetFloat("chartScale", scale);
    }

    void SyncCast()
    {
        if (!PhotonNetwork.InRoom) return;
        var players = PhotonNetwork.PlayerList.OrderBy(p => p.ActorNumber).ToArray();
        foreach (var a in cast)
            if (!a.leaving && !players.Any(p => p.ActorNumber == a.actor))
            {
                a.leaving = true;
                Move(a, 745);
            }
        int maxShown = Min(players.Length, 8);
        for (int i = 0; i < maxShown; i++)
        {
            var p = players[i];
            float dest = (i - (maxShown - 1) * .5f) * Min(295, 660f / Max(1, maxShown - 1));
            var a = cast.Find(s => s.actor == p.ActorNumber && !s.leaving);
            if (a == null)
            {
                if (cast.Count >= 8)
                {
                    var old = cast.Find(s => s.leaving) ?? cast[0];
                    if (old != null)
                    {
                        old.tag?.RemoveFromHierarchy();
                        cast.Remove(old);
                    }
                }
                int safeActor = Max(1, p.ActorNumber);
                int color = (safeActor - 1) % 4;
                a = new Sailor
                {
                    actor = p.ActorNumber,
                    color = color,
                    action = color,
                    next = clock + 1.6f + i * 2.1f,
                    x = travel < 1 ? dest : 745,
                    tag = new Label { enableRichText = false, pickingMode = PickingMode.Ignore }
                };
                a.tag.AddToClassList("tag");
                root.Q("names").Add(a.tag);
                cast.Add(a);
                Move(a, dest);
            }
            if (a.to != dest) Move(a, dest);
            string crown = p.IsMasterClient ? "★ " : (IsReady(p) ? "✓ " : "");
            a.tag.text = crown + (string.IsNullOrEmpty(p.NickName) ? $"Kapitän {p.ActorNumber}" : p.NickName);
            a.tag.style.color = IsReady(p) ? new Color(.62f, 1f, .68f) : new Color(1f, .95f, .78f);
        }
    }

    void Move(Sailor a, float dest)
    {
        a.from = a.x;
        a.to = dest;
        a.moved = clock;
        a.duration = a.leaving || a.x == 745 ? 1.38f : .76f;
    }

    static float Ease(float x) => SmoothStep(0, 1, x);

    void AnimateCrew(Vector2 pointer)
    {
        System.Array.Clear(figures, 0, figures.Length);
        System.Array.Clear(poses, 0, poses.Length);
        float up = Ease((elapsed - 0.6f) / 2.4f);
        int count = 0;
        foreach (var sailor in cast) if (!sailor.leaving) count++;
        float size = Min(1, 4f / Max(count, 1));
        for (int i = cast.Count - 1; i >= 0; i--)
        {
            var a = cast[i];
            float f = Clamp01((clock - a.moved) / Max(0.01f, a.duration));
            if (a.leaving && f >= 1)
            {
                a.tag?.RemoveFromHierarchy();
                cast.RemoveAt(i);
                continue;
            }
            a.x = Lerp(a.from, a.to, Ease(f));
            float moving = Abs(a.to - a.from) > 1 ? Sin(f * PI) : 0;
            bool click = PointerInput.WasPrimaryPressedThisFrame() &&
                Abs(pointer.x - 1087 - a.x) < 96 * size && pointer.y > 224 && pointer.y < 510;
            if (!launching && !a.leaving && (click || clock > a.next))
            {
                a.action = (a.action + 1) % 4;
                a.started = clock;
                a.next = clock + 6.6f + i * .24f;
            }
            float phase = Clamp01((clock - a.started) / 1.65f);
            float power = Ease(phase * 5) * Ease((1 - phase) * 5) * (1 - Ease(elapsed / .65f));
            float jump = a.action == 2 ? power * Abs(Sin(phase * PI * 2)) : 0;
            float sway = a.action == 3 ? power * Sin(phase * PI * 6) : 0;
            float y = Lerp(-94, -251, up) - moving * 15 * Abs(Sin(clock * 11)) - jump * 84;
            float h = Lerp(219, 146, up) * size;
            float tilt = .03f * Sin(clock * 1.6f + i) + moving * .12f * Sin(clock * 11) + .24f * sway;
            if (i < figures.Length)
            {
                figures[i] = new Vector4(a.x + 17 * sway, y, h, a.action * 16 + Round(phase * 15));
                poses[i] = new Vector4(tilt, 1 + .018f * Sin(clock * 2 + i), a.color, 0);
            }
            if (a.tag != null)
            {
                a.tag.style.left = Length.Percent((1087 + a.x * 1.025f) / 16);
                a.tag.style.top = 654 + (y - h) * 1.025f - 10;
                a.tag.style.fontSize = Min(20 * size, 300 * size / Max(1, a.tag.text.Length));
                a.tag.style.opacity = (1 - up) * Ease((travel - .8f) / .2f);
            }
        }
        stage.SetVectorArray("crew", figures);
        stage.SetVectorArray("motion", poses);
    }

    void LateUpdate()
    {
        if (!stage || !frame) return;
        float dt = Min(.1f, Time.unscaledDeltaTime);
        clock += dt;
        bool inward = lobby || launching;
        travel = MoveTowards(travel, inward ? 1 : 0, dt / 1.75f);
        if (!launching && opacity == 0 && travel > 0 && travel < 1)
        {
            if (lobby && page != "room" && travel < 1) Page("room");
            if (menu && pendingHome) { pendingHome = false; Page("home"); }
        }
        bool show = !launching && (inward ? travel >= 1 : travel <= 0);
        opacity = MoveTowards(opacity, show ? 1 : 0, dt * 2.4f);
        if (show) rise = Min(1, rise + dt / .42f);
        main.SetEnabled(show);
        main.style.opacity = opacity;
        notice.style.opacity = opacity;
        section.style.opacity = Ease(rise);
        section.style.translate = new Translate(0, 14 * (1 - Ease(rise)));

        // Escape navigation (never fires while typing inside a TextField!)
        if (show && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame && !IsTypingInToolkitField())
        {
            if (menu && page != "home") Page("home");
            else if (lobby && page == "chat") Page("room");
        }

        if (page == "chat" && lobby) RefreshChatLog();

        // Guard Screen.width / Screen.height == 0 when minimized so drift NEVER becomes NaN!
        float sw = Max(1f, Screen.width);
        float sh = Max(1f, Screen.height);
        Vector2 mouse = PointerInput.GetPointerScreenPosition(new Vector2(sw, sh) * 0.5f);
        Vector2 pointer = new Vector2(Clamp01(mouse.x / sw), Clamp01(1f - mouse.y / sh));
        Vector2 targetDrift = parallax ? (pointer - Vector2.one * 0.5f) * new Vector2(22f, 14f) : Vector2.zero;
        if (float.IsNaN(drift.x) || float.IsNaN(drift.y)) drift = Vector2.zero;
        drift = Vector2.Lerp(drift, targetDrift, 1 - Exp(-2.76f * dt));

        if (launching && travel >= 1) Advance(dt * LaunchSpeed);
        MixHarbor();
        AnimateCrew(pointer * new Vector2(1600, 900));
        stage.SetFloat("clockTime", clock);
        stage.SetFloat("travel", travel);
        stage.SetFloat("elapsed", elapsed);
        stage.SetFloat("zoom", Ease(zoomTime / 2.6f));
        stage.SetFloat("shade", opacity);
        stage.SetFloat("inside", page == "home" ? 0 : 1);
        stage.SetVector("drift", drift);

        var previous = RenderTexture.active;
        try { Graphics.Blit(null, frame, stage); }
        finally { RenderTexture.active = previous; }
    }

    void Advance(float dt)
    {
        int previousSecond = FloorToInt(elapsed);
        elapsed += dt;
        int second = FloorToInt(elapsed);
        if (second != previousSecond && second <= 3)
            NotifyCrew(second == 3 ? Signal.Depart : Signal.Tick);
        if (elapsed >= 2.6f) load = Max(load, .55f * PhotonNetwork.LevelLoadingProgress);
        int percent = elapsed > 2.4f && zoomTime < 1.2f ? FloorToInt(load * 100) : -1;
        if (percent != displayedPercent)
        {
            displayedPercent = percent;
            progress.text = percent < 0 ? "" : $"Kartiere Inseln   {percent}%";
        }
        progress.style.opacity = 1 - Ease(zoomTime / 1.2f);
        if (!spawned || !Camera.main || !GameManager.Instance) return;
        chartAge += dt;
        stage.SetFloat("chartAge", chartAge);
        if (elapsed < 4.5f || chartAge < 0.9f) return;
        zoomTime += dt;
        var cam = Camera.main;
        if (homeZoom == 0) homeZoom = cam.orthographicSize;
        Vector2 home = GameManager.Instance.LocalHomeIslandPos;
        cam.transform.position = new Vector3(home.x, home.y, cam.transform.position.z);
        cam.orthographicSize = homeZoom * Lerp(1.12f, 1, Ease((zoomTime - 2.6f) / 1.0f));
        float units = 900 / (2 * Max(0.1f, cam.orthographicSize) * 1.025f);
        stage.SetVector("cameraScale", new Vector4(units * (1600f / 900f) / Max(0.1f, cam.aspect), units, 0, 0));
        painting.style.opacity = 1 - Ease((zoomTime - 2.6f) / 1.0f);
        if (zoomTime < 3.1f) return;

        foreach (var canvas in hiddenHud)
        {
            if (!canvas || canvas.TryGetComponent<CanvasGroup>(out _)) continue;
            var group = canvas.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
            fadingHud.Add(group);
            canvas.enabled = true;
        }
        foreach (var group in fadingHud)
            if (group) group.alpha = Ease((zoomTime - 3.1f) / .5f);
        if (zoomTime < 3.6f) return;
        foreach (var group in fadingHud) if (group) Destroy(group);
        foreach (var canvas in hiddenHud) if (canvas) canvas.enabled = true;
        launching = false;
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= SceneLoaded;
        if (current == this) current = null;
        if (frame) { frame.Release(); Destroy(frame); }
        if (stage) Destroy(stage);
        if (panel) Destroy(panel);
    }
}
