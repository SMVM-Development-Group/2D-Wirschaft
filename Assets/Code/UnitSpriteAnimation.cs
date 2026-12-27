using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed class UnitSpriteAnimation
{
    private const string ResourceRoot = "UnitAnimations/";
    private static readonly int TeamMask = Shader.PropertyToID("_TeamMask");
    private static readonly int TeamColor = Shader.PropertyToID("_TeamColor");
    private static readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
    private static Manifest manifest;
    private static Material teamMaterial;

    [Serializable]
    private sealed class Manifest
    {
        public int cell, columns, rows, frames;
        public Clip[] clips;
    }

    [Serializable]
    private sealed class Clip
    {
        public string unit, clip, file;
        public int fps;
        public bool loop;
        [NonSerialized] public Sprite[] sprites;
        [NonSerialized] public Texture2D mask;
    }

    private readonly SpriteRenderer renderer;
    private readonly Dictionary<string, Clip> clips;
    private Clip current;
    private float frame;
    private float facing;
    private Color teamColor;

    private static readonly Dictionary<string, Dictionary<string, Clip>> Units = new();

    public bool UsesTeamMask => current?.mask != null && teamMaterial != null;
    public bool IsPlayingAction => current != null && !current.loop;
    public Quaternion Rotation => Quaternion.Euler(0f, 0f, facing);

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
                clips.Add(clip.clip, clip);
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
        if (direction.sqrMagnitude < 0.0004f) return;
        facing = Mathf.Atan2(-direction.x, direction.y) * Mathf.Rad2Deg;
    }

    public bool Play(string name, bool restart = false)
    {
        if (!clips.TryGetValue(name, out Clip next)) return false;
        if (!restart && current == next) return true;
        if (next.sprites == null && !Load(next)) return false;

        current = next;
        frame = 0f;
        renderer.sprite = next.sprites[0];
        renderer.flipX = false;
        ApplyTeamMask();
        return true;
    }

    public void Update(string loop)
    {
        if (!IsPlayingAction && !Play(loop)) Play("Idle");
        if (current == null) return;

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
        renderer.sprite = current.sprites[(int)frame];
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
        for (int i = 0; i < clip.sprites.Length; i++)
        {
            int x = i % manifest.columns;
            int y = manifest.rows - 1 - i / manifest.columns;
            var rect = new Rect(x * cell, y * cell, cell, cell);
            clip.sprites[i] = Sprite.Create(sheet, rect, new Vector2(0.5f, 0.5f), cell, 0, SpriteMeshType.FullRect);
            clip.sprites[i].name = $"{clip.unit}_{clip.clip}_{i}";
        }

        clip.mask = Resources.Load<Texture2D>(ResourceRoot + "Masks/" + path.Substring("Sheets/".Length));
        if (clip.mask != null && teamMaterial == null)
        {
            Shader shader = Resources.Load<Shader>(ResourceRoot + "UnitTeamTint");
            if (shader != null && shader.isSupported) teamMaterial = new Material(shader);
        }
        return true;
    }

    private void ApplyTeamMask()
    {
        if (!UsesTeamMask) return;
        renderer.sharedMaterial = teamMaterial;
        renderer.GetPropertyBlock(Properties);
        Properties.SetTexture(TeamMask, current.mask);
        Properties.SetColor(TeamColor, teamColor);
        renderer.SetPropertyBlock(Properties);
    }

    public static void CopyTeamMask(SpriteRenderer source, SpriteRenderer destination)
    {
        if (teamMaterial == null || source.sharedMaterial != teamMaterial) return;
        destination.sharedMaterial = teamMaterial;
        source.GetPropertyBlock(Properties);
        destination.SetPropertyBlock(Properties);
    }
}
