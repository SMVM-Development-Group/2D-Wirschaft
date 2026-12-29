using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed class UnitSpriteAnimation
{
    private const string ResourceRoot = "UnitAnimations/";
    private static readonly int TeamMask = Shader.PropertyToID("_TeamMask");
    private static readonly int TeamColor = Shader.PropertyToID("_TeamColor");
    private static Manifest manifest;
    private static Shader teamShader;
    private static Material markerMaterial;

    public static void SetGroundMarker(SpriteRenderer marker)
    {
        marker.sprite = UITheme.CircleSprite;
        // Keep ground markers bound to the circle even on the first frame of a sheet change.
        if (markerMaterial == null)
        {
            markerMaterial = new Material(marker.sharedMaterial) { mainTexture = marker.sprite.texture };
        }
        marker.sharedMaterial = markerMaterial;
    }

    [Serializable]
    private sealed class Manifest
    {
        public int cell, columns, rows, frames;
        public Clip[] clips;
    }

    [Serializable]
    private sealed class Clip
    {
        public string unit, direction, clip, file;
        public int fps;
        public bool loop;
        [NonSerialized] public Sprite[] sprites;
        [NonSerialized] public Texture2D mask, sheet;
        [NonSerialized] public Vector4[] atlas;
        [NonSerialized] public Dictionary<Color, Material> materials;
    }

    private readonly SpriteRenderer renderer;
    private readonly Dictionary<string, Clip> clips;
    internal string Model => current?.unit;
    internal string ActionName => current?.clip;
    internal float Phase => current?.sprites == null ? 0 : Mathf.Clamp01((dying?deathTime*current.fps:frame)/current.sprites.Length);
    internal float DeathFade => !dying || current?.sprites == null ? 0f : Mathf.Clamp01((deathTime - current.sprites.Length / (float)Mathf.Max(1, current.fps) - 2.6f) / 1.0f);
    private Clip projectedFrom, projectedClip;
    private string projectedFacing;
    private static int lastSheetLoad = -1;

    // Rotate the directional overview art without changing the simulation's facing or clip.
    internal (Texture2D sheet, Texture2D mask, Vector4 uv, Color team, Color tint) ProjectFrame(Vector2 right, Color light)
    {
        float x = Vector2.Dot(Heading, right);
        float y = Heading.y * right.x - Heading.x * right.y;
        string direction = Mathf.Abs(x) > Mathf.Abs(y) ? (x > 0 ? "Right" : "Left") : (y > 0 ? "Up" : "Down");
        if (projectedFrom != current || projectedFacing != direction)
        {
            projectedFrom = current;
            projectedFacing = direction;
            clips.TryGetValue(direction + current.clip, out projectedClip);
        }
        var clip = projectedClip;
        // Avoid a burst of new sheet loads when rotating a large formation.
        if (clip != null && clip.sprites == null && lastSheetLoad != Time.frameCount)
        {
            lastSheetLoad = Time.frameCount;
            if (!Load(clip)) projectedClip = clip = null;
        }
        if (clip?.sprites == null) clip = current;
        int index = Mathf.Min(clip.sprites.Length - 1, (int)(Phase * clip.sprites.Length));
        return (clip.sheet, clip.mask, clip.atlas[index], teamColor, renderer.color * light);
    }
    internal bool Ready => current?.sprites != null && renderer && renderer.gameObject.activeInHierarchy;
    internal bool Visible => renderer && renderer.enabled && renderer.gameObject.activeInHierarchy;
    private Clip current;
    private float frame;
    public string Facing { get; private set; } = "Down";
    // The sprites only have four directions. Keep the original vector for the 3D rig.
    internal Vector2 Heading { get; private set; } = Vector2.down;
    private bool dying;
    private float deathTime;
    private Color deathColor;
    private Color teamColor;

    private static readonly Dictionary<string, Dictionary<string, Clip>> Units = new();

    public bool UsesTeamMask => current?.mask != null && teamShader != null;
    public bool IsPlayingAction => current != null && !current.loop;


    public static UnitSpriteAnimation Create(SpriteRenderer renderer, string unit)
    {
        if (manifest == null)
        {
            TextAsset asset = Resources.Load<TextAsset>(ResourceRoot + "Clips");
            if (asset == null) return null;
            manifest = JsonUtility.FromJson<Manifest>(asset.text);
            foreach (Clip clip in manifest.clips)
            {
                if (!Units.TryGetValue(clip.unit, out var clips))
                    Units.Add(clip.unit, clips = new Dictionary<string, Clip>());
                clips.Add(clip.direction + clip.clip, clip);
            }
        }

        if (!Units.TryGetValue(unit, out var unitClips)) return null;
        var animation = new UnitSpriteAnimation(renderer, unitClips);
        return animation.Play("Idle") ? animation : null;
    }

    private UnitSpriteAnimation(SpriteRenderer renderer, Dictionary<string, Clip> clips)
    {
        this.renderer = renderer;
        this.clips = clips;
        teamColor = Color.white;
    }

    public void SetTeamColor(Color color)
    {
        teamColor = color;
        ApplyTeamMask();
    }

    public void Face(Vector2 direction)
    {
        if (dying || direction.sqrMagnitude < 0.0004f) return;
        SetFacing(Mathf.Abs(direction.x) > Mathf.Abs(direction.y)
            ? (direction.x > 0 ? "Right" : "Left")
            : (direction.y > 0 ? "Up" : "Down"));
        Heading = direction.normalized;
    }

    public void SetFacing(string direction)
    {
        if (dying || direction == Facing || direction == null) return;
        string previous = Facing;
        Facing = direction;
        if (!Play(current.clip)) Facing = previous;
        Heading = Facing switch {
            "Right" => Vector2.right, "Left" => Vector2.left,
            "Up" => Vector2.up, _ => Vector2.down
        };
    }

    public bool Play(string name, bool restart = false)
    {
        if (dying) return false;
        if (!restart && current?.clip == name && current.direction == Facing) return true;
        if (!clips.TryGetValue(Facing + name, out Clip next)) return false;
        if (next.sprites == null && !Load(next)) return false;

        if (restart || current?.clip != name) frame = 0f;
        current = next;
        renderer.sprite = next.sprites[(int)frame];
        renderer.transform.localRotation = Quaternion.identity;
        renderer.flipX = false;
        ApplyTeamMask();
        return true;
    }

    public void Update(string loop)
    {
        if (dying) return;
        if (!IsPlayingAction && !Play(loop)) Play("Idle");
        if (current == null) return;

        int previous = (int)frame;
        frame += Time.deltaTime * current.fps;
        if (frame >= current.sprites.Length)
        {
            if (!current.loop)
            {
                if (!Play(loop)) Play("Idle");
                return;
            }
            frame %= current.sprites.Length;
        }
        if ((int)frame != previous) renderer.sprite = current.sprites[(int)frame];
    }

    public bool BeginDeath(string direction, float elapsed)
    {
        if (dying) return true;
        SetFacing(direction);
        if (!Play("Death", true)) return false;
        dying = true;
        deathColor = renderer.color;
        deathTime = 0f;
        return !AdvanceDeath(elapsed);
    }

    // True once the final pose has been held for three seconds and faded out.
    public bool AdvanceDeath(float delta)
    {
        deathTime += delta;
        int index = Mathf.Min((int)(deathTime * current.fps), current.sprites.Length - 1);
        renderer.sprite = current.sprites[index];
        float fade = (deathTime - current.sprites.Length / (float)current.fps - 3f) / 0.6f;
        Color color = deathColor;
        color.a *= 1f - Mathf.SmoothStep(0f, 1f, fade);
        renderer.color = color;
        return fade >= 1f;
    }

    public static void DisableInteraction(GameObject unit)
    {
        foreach (var collider in unit.GetComponentsInChildren<Collider2D>(true)) collider.enabled = false;
        foreach (var body in unit.GetComponentsInChildren<Rigidbody2D>(true)) body.simulated = false;
        foreach (var revealer in unit.GetComponentsInChildren<FogRevealer>(true)) revealer.enabled = false;
    }

    private static bool Load(Clip clip)
    {
        string path = clip.file.Substring(0, clip.file.Length - ".png".Length);
        Texture2D sheet = Resources.Load<Texture2D>(ResourceRoot + path);
        int cell = manifest.cell;
        if (sheet == null || sheet.width != cell * manifest.columns || sheet.height != cell * manifest.rows)
            return false;

        // The archive lists frames from the upper left. Unity texture coordinates start at the bottom.
        clip.sprites = new Sprite[manifest.frames];
        clip.sheet = sheet;
        clip.atlas = new Vector4[manifest.frames];
        for (int i = 0; i < clip.sprites.Length; i++)
        {
            int x = i % manifest.columns;
            int y = manifest.rows - 1 - i / manifest.columns;
            var rect = new Rect(x * cell, y * cell, cell, cell);
            clip.atlas[i] = new Vector4((rect.xMin + .5f) / sheet.width, (rect.yMin + .5f) / sheet.height,
                (rect.xMax - .5f) / sheet.width, (rect.yMax - .5f) / sheet.height);
            clip.sprites[i] = Sprite.Create(sheet, rect, new Vector2(0.5f, 0.5f), cell, 0, SpriteMeshType.FullRect);
            clip.sprites[i].name = $"{clip.unit}_{clip.clip}_{i}";
        }

        clip.mask = Resources.Load<Texture2D>(ResourceRoot + "Masks/" + path.Substring("Sheets/".Length));
        if (clip.mask != null && teamShader == null)
        {
            Shader shader = Resources.Load<Shader>(ResourceRoot + "UnitTeamTint");
            if (shader != null && shader.isSupported) teamShader = shader;
        }
        return true;
    }

    private void ApplyTeamMask()
    {
        if (!UsesTeamMask) return;
        renderer.sharedMaterial = TeamMaterial(current);
    }

    private Material TeamMaterial(Clip clip)
    {
        clip.materials ??= new Dictionary<Color, Material>();
        if (!clip.materials.TryGetValue(teamColor, out Material material) || !material)
        {
            material = new Material(teamShader);
            material.SetTexture(TeamMask, clip.mask);
            material.SetColor(TeamColor, teamColor);
            clip.materials[teamColor] = material;
        }
        return material;
    }

    public static void CopyTeamMask(SpriteRenderer source, SpriteRenderer destination)
    {
        if (teamShader != null && source.sharedMaterial != null && source.sharedMaterial.shader == teamShader)
            destination.sharedMaterial = source.sharedMaterial;
    }
}
