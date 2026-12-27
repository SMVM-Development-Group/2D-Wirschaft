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

    internal static bool ChartVisible => !current || current.elapsed >= 4;
    internal static bool Loading => current && current.launching;

    void SetupStage()
    {
        stage = new Material(Asset<Shader>("Voyage"));
        foreach (string id in new[] { "coast", "brig", "palm", "room", "table", "ocean",
                                       "Sailor0", "Sailor1", "Sailor2", "Sailor3" })
            art[id == "table" ? "tableTop" : id] = Asset<Texture2D>(id);

        BindStage();
        int width = Screen.width < 1366 ? 1280 : 1600;
        frame = new RenderTexture(width, width * 9 / 16, 0, RenderTextureFormat.ARGB32);
        painting.image = frame;
        stage.SetFloat("chartScale", 1);
        SceneManager.sceneLoaded += SceneLoaded;
    }

    void BindStage()
    {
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
                hiddenHud.Add(canvas);
                canvas.enabled = false;
            }
    }

    void ResetVoyage()
    {
        if (elapsed >= 4f)
        {
            if (waves.clip) waves.Play();
            if (shoreBirds.clip) shoreBirds.Play();
        }
        launching = spawned = false;
        elapsed = zoomTime = load = homeZoom = chartAge = 0;
        stage.SetFloat("chartAge", 0);
        stage.SetFloat("chartScale", 1);
        stage.SetTexture("localCoast", null);
        stage.SetTexture("localGround", null);
        hiddenHud.Clear();
        fadingHud.Clear();
        painting.style.opacity = 1;
        progress.text = "";
        foreach (var actor in cast) actor.tag.RemoveFromHierarchy();
        cast.Clear();
    }

    internal static void Begin()
    {
        if (!current || Loading) return;
        current.launching = true;
        current.main.SetEnabled(false);
        // This is a decorative offset, independent of world coordinates and island assignments.
        current.stage.SetVector("marker", new Vector4(165 * Sin(PhotonNetwork.LocalPlayer.ActorNumber * 3.8f),
            72 * Cos(PhotonNetwork.LocalPlayer.ActorNumber * 2.5f), 0, 0));
    }

    internal static void Generation(float fraction)
    {
        if (Loading) current.load = .55f + .4f * fraction;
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
        if (!surface) return;
        var material = surface.sharedMaterial;
        var bounds = surface.bounds;
        var home = GameManager.Instance.LocalHomeIslandPos;
        // The quad includes the same four-cell shoreline padding as the game.
        float scale = Min(260f / bounds.size.x, 206f / bounds.size.y);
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
        for (int i = 0; i < players.Length; i++)
        {
            var p = players[i];
            float dest = (i - (players.Length - 1) * .5f) * Min(295, 660f / Max(1, players.Length - 1));
            var a = cast.Find(s => s.actor == p.ActorNumber && !s.leaving);
            if (a == null)
            {
                if (cast.Count == 8)
                {
                    var old = cast.Find(s => s.leaving);
                    old.tag.RemoveFromHierarchy();
                    cast.Remove(old);
                }
                int color = (p.ActorNumber - 1) % 4;
                a = new Sailor { actor = p.ActorNumber, color = color, action = color,
                    next = clock + 1.6f + i * 2.1f, x = travel < 1 ? dest : 745,
                    tag = new Label { enableRichText = false, pickingMode = PickingMode.Ignore } };
                a.tag.AddToClassList("tag");
                root.Q("names").Add(a.tag);
                cast.Add(a);
                Move(a, dest);
            }
            if (a.to != dest) Move(a, dest);
            a.tag.text = (IsReady(p) ? "◆ " : "") + p.NickName;
            a.tag.style.color = IsReady(p) ? new Color(.73f,1,.65f) : new Color(1,.96f,.8f);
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
        float up = Ease((elapsed - 1) / 4);
        int count = 0;
        foreach (var sailor in cast) if (!sailor.leaving) count++;
        float size = Min(1, 4f / Max(count, 1));
        for (int i = cast.Count - 1; i >= 0; i--)
        {
            var a = cast[i];
            float f = Clamp01((clock - a.moved) / a.duration);
            if (a.leaving && f >= 1)
            {
                a.tag.RemoveFromHierarchy();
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
            float power = Ease(phase * 5) * Ease((1 - phase) * 5) * (1 - Ease(elapsed / .8f));
            float jump = a.action == 2 ? power * Abs(Sin(phase * PI * 2)) : 0;
            float sway = a.action == 3 ? power * Sin(phase * PI * 6) : 0;
            float y = Lerp(-94, -251, up) - moving * 15 * Abs(Sin(clock * 11)) - jump * 84;
            float h = Lerp(219, 146, up) * size;
            float tilt = .03f * Sin(clock * 1.6f + i) + moving * .12f * Sin(clock * 11) + .24f * sway;
            figures[i] = new Vector4(a.x + 17 * sway, y, h, a.action * 16 + Round(phase * 15));
            poses[i] = new Vector4(tilt, 1 + .018f * Sin(clock * 2 + i), a.color, 0);
            a.tag.style.left = Length.Percent((1087 + a.x * 1.025f) / 16);
            a.tag.style.top = 654 + (y - h) * 1.025f - 10;
            a.tag.style.fontSize = Min(22 * size, 320 * size / Max(1, a.tag.text.Length));
            a.tag.style.opacity = (1 - up) * Ease((travel - .8f) / .2f);
        }
        stage.SetVectorArray("crew", figures);
        stage.SetVectorArray("motion", poses);
    }

    void LateUpdate()
    {
        float dt = Min(.1f, Time.unscaledDeltaTime);
        clock += dt;
        bool inward = lobby || launching;
        travel = MoveTowards(travel, inward ? 1 : 0, dt / 2.15f);
        if (!launching && opacity == 0 && travel > 0 && travel < 1)
        {
            if (lobby && page != "room" && travel < 1) Page("room");
            if (menu && pendingHome) { pendingHome = false; Page("home"); }
        }
        bool show = !launching && (inward ? travel >= 1 : travel <= 0);
        opacity = MoveTowards(opacity, show ? 1 : 0, dt * 2);
        if (show) rise = Min(1, rise + dt / .55f);
        main.SetEnabled(show);
        main.style.opacity = opacity;
        notice.style.opacity = opacity;
        section.style.opacity = Ease(rise);
        section.style.translate = new Translate(0, 12 * (1 - Ease(rise)));
        if (menu && show && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) Page("home");
        if (messages != null && lobby)
            messages.text = string.Join("\n", lobby.chatMessages.Skip(Max(0, lobby.chatMessages.Count - 8)));

        Vector2 mouse = PointerInput.GetPointerScreenPosition(new Vector2(Screen.width, Screen.height) / 2);
        Vector2 pointer = new(mouse.x / Screen.width, 1 - mouse.y / Screen.height);
        drift = Vector2.Lerp(drift, parallax ? (pointer - Vector2.one / 2) * new Vector2(22,14) : Vector2.zero, 1 - Exp(-2.76f * dt));
        if (launching && travel >= 1) Advance(dt);
        MixHarbor();
        AnimateCrew(pointer * new Vector2(1600, 900));
        stage.SetFloat("clockTime", clock);
        stage.SetFloat("travel", travel);
        stage.SetFloat("elapsed", elapsed);
        stage.SetFloat("zoom", Ease(zoomTime / 4.5f));
        stage.SetFloat("shade", opacity);
        stage.SetFloat("inside", page == "home" ? 0 : 1);
        stage.SetVector("drift", drift);

        var previous = RenderTexture.active;
        try { Graphics.Blit(null, frame, stage); }
        finally { RenderTexture.active = previous; }
    }

    void Advance(float dt)
    {
        // Use the animation clock shared by the host and guest transitions.
        int previousSecond = FloorToInt(elapsed);
        elapsed += dt;
        int second = FloorToInt(elapsed);
        if (second != previousSecond && second <= 4)
            NotifyCrew(second == 4 ? Signal.Depart : Signal.Tick);
        if (elapsed >= 4) load = Max(load, .55f * PhotonNetwork.LevelLoadingProgress);
        progress.text = elapsed > 4 && zoomTime < 1.8f ? $"Charting   {FloorToInt(load * 100)}%" : "";
        progress.style.opacity = 1 - Ease(zoomTime / 1.8f);
        if (!spawned || !Camera.main || !GameManager.Instance) return;
        chartAge += dt;
        stage.SetFloat("chartAge", chartAge);
        if (elapsed < 10 || chartAge < 1.6f) return;
        zoomTime += dt;
        var cam = Camera.main;
        if (homeZoom == 0) homeZoom = cam.orthographicSize;
        Vector2 home = GameManager.Instance.LocalHomeIslandPos;
        cam.transform.position = new Vector3(home.x, home.y, cam.transform.position.z);
        // Match the projected world units to the orthographic view before revealing the HUD.
        cam.orthographicSize = homeZoom * Lerp(1.12f, 1, Ease((zoomTime - 4.5f) / 1.5f));
        float units = 900 / (2 * cam.orthographicSize * 1.025f);
        stage.SetVector("cameraScale", new Vector4(units * (1600f / 900f) / cam.aspect, units, 0, 0));
        painting.style.opacity = 1 - Ease((zoomTime - 4.5f) / 1.5f);
        if (zoomTime < 5.3f) return;
        // Only animate temporary groups. Existing HUD groups own their own opacity and input.
        foreach (var canvas in hiddenHud)
        {
            if (!canvas || canvas.TryGetComponent<CanvasGroup>(out _)) continue;
            var group = canvas.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
            fadingHud.Add(group);
            canvas.enabled = true;
        }
        foreach (var group in fadingHud)
            if (group) group.alpha = Ease((zoomTime - 5.3f) / .7f);
        if (zoomTime < 6) return;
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
