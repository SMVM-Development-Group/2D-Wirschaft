using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// High-performance, zero-GC Layer-30 3D Combat VFX, World-Space Billboard HP/Shield Bars,
/// Terrain-Conforming Tactical Range Rings & Ground Command Markers for IslesView 3D mode.
/// </summary>
public sealed partial class IslesView
{
    public const int Layer3D = Layer;

    private struct Vfx3D
    {
        public Mesh mesh;
        public Vector3 pos;
        public Vector3 vel;
        public float gravity;
        public float drag;
        public Quaternion rot;
        public Vector3 rotVel;
        public Vector3 startScale;
        public Vector3 endScale;
        public Color color;
        public float elapsed;
        public float duration;
        public bool billboard;
    }

    private readonly List<Vfx3D> activeVfx = new List<Vfx3D>(256);
    private const int MaxVfx3D = 260;

    private Mesh crescentMesh;
    private Mesh lanceMesh;
    private Mesh ringVfxMesh;
    private Mesh unitQuadMesh;
    private Mesh unitCubeMesh;
    private Mesh unitSphereMesh;
    private Material vfxOpaqueMat;
    private Material vfxTransMat;
    private MaterialPropertyBlock vfxBlock;
    private MaterialPropertyBlock barBlock;

    // Terrain-conforming dynamic range ring mesh reused across tactical overlays
    private Mesh rangeRingMesh;
    private Vector3[] rangeRingVerts;
    private const int RangeRingSegs = 48;

    // 3D Build-Mode Resource Overlay Icon materials (matches 2D Wood_Overlay, Stone_Overlay, etc.!)
    private Material[] depositIconMats;
    private float auraParticleTimer;

    public static bool IsActive3D => active && active.world && active.view;
    public static Quaternion CameraRotation3D => IsActive3D ? active.view.transform.rotation : Quaternion.identity;
    public static float CameraZoom3D => IsActive3D ? active.view.orthographicSize : 12f;

    public static Vector3 WorldPoint3D(Vector2 pos2D, float extraHeight = 0f)
    {
        if (!IsActive3D) return new Vector3(pos2D.x, pos2D.y, 0f);
        float h = active.Height(pos2D);
        if (BuildingManager.IsStegAt(pos2D)) h = Mathf.Max(h, .13f);
        return XYZ(pos2D, h + extraHeight);
    }

    private void InitCombat3D()
    {
        vfxBlock ??= new MaterialPropertyBlock();
        barBlock ??= new MaterialPropertyBlock();

        unitQuadMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        unitCubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        unitSphereMesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");

        crescentMesh = BuildCrescentMesh(20, 0.36f, 0.92f, 155f);
        lanceMesh = BuildLanceMesh();
        ringVfxMesh = BuildFlatRingMesh(28, 0.72f, 1.0f);
        rangeRingMesh = BuildDynamicRingMesh(RangeRingSegs, out rangeRingVerts);

        vfxOpaqueMat = new Material(marker) { enableInstancing = true };
        vfxTransMat = new Material(marker) { enableInstancing = true, renderQueue = 3100 };
        // Enable URP Unlit transparency so 3D slashes, shockwaves, flames & smoke fade smoothly!
        if (vfxTransMat.HasProperty("_Surface")) vfxTransMat.SetFloat("_Surface", 1f);
        if (vfxTransMat.HasProperty("_Blend")) vfxTransMat.SetFloat("_Blend", 0f);
        if (vfxTransMat.HasProperty("_SrcBlend")) vfxTransMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (vfxTransMat.HasProperty("_DstBlend")) vfxTransMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (vfxTransMat.HasProperty("_ZWrite")) vfxTransMat.SetInt("_ZWrite", 0);
        if (vfxTransMat.HasProperty("_Cull")) vfxTransMat.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
        vfxTransMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        vfxTransMat.SetOverrideTag("RenderType", "Transparent");
    }

    private void DisposeCombat3D()
    {
        activeVfx.Clear();
        Release(crescentMesh); crescentMesh = null;
        Release(lanceMesh); lanceMesh = null;
        Release(ringVfxMesh); ringVfxMesh = null;
        Release(rangeRingMesh); rangeRingMesh = null;
        Release(vfxOpaqueMat); vfxOpaqueMat = null;
        Release(vfxTransMat); vfxTransMat = null;
        if (depositIconMats != null)
        {
            for (int i = 0; i < depositIconMats.Length; i++) Release(depositIconMats[i]);
            depositIconMats = null;
        }
    }

    // ── Procedural 3D Combat Meshes ──────────────────────────────────────────

    private static Mesh BuildCrescentMesh(int segments, float innerR, float outerR, float arcDeg)
    {
        var verts = new Vector3[(segments + 1) * 2];
        var tris = new int[segments * 6];
        float startRad = -arcDeg * 0.5f * Mathf.Deg2Rad;
        float spanRad = arcDeg * Mathf.Deg2Rad;
        for (int i = 0; i <= segments; i++)
        {
            float u = i / (float)segments;
            float a = startRad + u * spanRad;
            // Taper thickness to sharp points at both ends of the sword arc!
            float taper = Mathf.Sin(u * Mathf.PI);
            float rIn = Mathf.Lerp(outerR * 0.94f, innerR, taper);
            float rOut = outerR * (0.90f + 0.10f * taper);
            float sin = Mathf.Sin(a), cos = Mathf.Cos(a);
            verts[i * 2] = new Vector3(sin * rIn, 0f, cos * rIn);
            verts[i * 2 + 1] = new Vector3(sin * rOut, 0.03f * taper, cos * rOut);
            if (i < segments)
            {
                int b = i * 2, t = i * 6;
                tris[t] = b; tris[t + 1] = b + 1; tris[t + 2] = b + 2;
                tris[t + 3] = b + 2; tris[t + 4] = b + 1; tris[t + 5] = b + 3;
            }
        }
        var m = new Mesh { vertices = verts, triangles = tris };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildLanceMesh()
    {
        // Sleek 3D piercing spear streak pointing along +Z
        var verts = new[]
        {
            new Vector3(0f, 0f, -0.55f),
            new Vector3(-0.14f, 0f, 0.12f),
            new Vector3(0.14f, 0f, 0.12f),
            new Vector3(0f, 0.12f, 0.12f),
            new Vector3(0f, -0.08f, 0.12f),
            new Vector3(0f, 0f, 0.72f)
        };
        var tris = new[]
        {
            0, 1, 3,  0, 3, 2,  0, 2, 4,  0, 4, 1,
            5, 3, 1,  5, 2, 3,  5, 4, 2,  5, 1, 4
        };
        var m = new Mesh { vertices = verts, triangles = tris };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildFlatRingMesh(int segs, float innerR, float outerR)
    {
        var verts = new Vector3[segs * 2];
        var tris = new int[segs * 6];
        for (int i = 0; i < segs; i++)
        {
            float a = i * Mathf.PI * 2f / segs;
            Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            int j = i * 2, k = ((i + 1) % segs) * 2;
            verts[j] = dir * innerR;
            verts[j + 1] = dir * outerR;
            int t = i * 6;
            tris[t] = j; tris[t + 1] = j + 1; tris[t + 2] = k;
            tris[t + 3] = k; tris[t + 4] = j + 1; tris[t + 5] = k + 1;
        }
        var m = new Mesh { vertices = verts, triangles = tris };
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildDynamicRingMesh(int segs, out Vector3[] verts)
    {
        verts = new Vector3[segs * 2];
        var tris = new int[segs * 6];
        for (int i = 0; i < segs; i++)
        {
            int j = i * 2, k = ((i + 1) % segs) * 2;
            int t = i * 6;
            tris[t] = j; tris[t + 1] = j + 1; tris[t + 2] = k;
            tris[t + 3] = k; tris[t + 4] = j + 1; tris[t + 5] = k + 1;
        }
        var m = new Mesh { vertices = verts, triangles = tris };
        m.MarkDynamic();
        return m;
    }

    // ── Public 3D Combat VFX Spawners (Mirrored from CombatVFX & SelectionManager) ──

    private void AddVfx(Vfx3D fx)
    {
        if (activeVfx.Count >= MaxVfx3D) activeVfx.RemoveAt(0);
        activeVfx.Add(fx);
    }

    public static void SpawnMeleeSlash3D(Vector2 attacker, Vector2 target, SoldierType type, bool isCounter, WeaponMod mod = WeaponMod.None)
    {
        if (!IsActive3D || !FogProjector.IsVisible(Vector2.Lerp(attacker, target, 0.5f))) return;
        Vector2 dir = target - attacker;
        float yaw = dir.sqrMagnitude > 0.0001f ? Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg : 0f;
        Vector3 atk3 = WorldPoint3D(attacker, 0.34f);
        Vector3 tgt3 = WorldPoint3D(target, 0.34f);
        Vector3 mid3 = Vector3.Lerp(atk3, tgt3, 0.52f);
        bool hasMod = mod != WeaponMod.None;
        Color modCol = hasMod ? WeaponUpgradeSystem.GetSpec(mod).accentColor : Color.white;

        if (type == SoldierType.Spear)
        {
            Vector3 fwd = new Vector3(dir.normalized.x, 0f, dir.normalized.y);
            Color lanceCol = hasMod ? modCol : (isCounter ? new Color(1f, 0.88f, 0.32f, 0.96f) : new Color(0.95f, 0.98f, 1f, 0.92f));
            if (mod == WeaponMod.Spear_Halberd)
            {
                // Vertical overhead crushing halberd cleave arc + armor-shatter ground ring!
                active.AddVfx(new Vfx3D
                {
                    mesh = active.crescentMesh,
                    pos = mid3 + Vector3.up * 0.14f,
                    rot = Quaternion.Euler(0f, yaw, 90f) * Quaternion.Euler(-45f, 0f, 0f),
                    rotVel = new Vector3(380f, 0f, 0f),
                    startScale = Vector3.one * 0.48f,
                    endScale = Vector3.one * 1.12f,
                    color = modCol,
                    duration = 0.24f
                });
                active.AddVfx(new Vfx3D
                {
                    mesh = active.ringVfxMesh,
                    pos = WorldPoint3D(target, 0.09f),
                    rot = Quaternion.identity,
                    startScale = Vector3.one * 0.18f,
                    endScale = Vector3.one * 1.15f,
                    color = modCol,
                    duration = 0.32f
                });
            }
            else
            {
                active.AddVfx(new Vfx3D
                {
                    mesh = active.lanceMesh,
                    pos = Vector3.Lerp(atk3, tgt3, 0.35f),
                    vel = fwd * (mod == WeaponMod.Spear_Phalanx ? 4.4f : 3.4f),
                    drag = 2.5f,
                    rot = Quaternion.Euler(0f, yaw, 0f),
                    startScale = new Vector3(0.42f, 0.42f, mod == WeaponMod.Spear_Phalanx ? 0.90f : 0.65f),
                    endScale = new Vector3(0.18f, 0.18f, mod == WeaponMod.Spear_Phalanx ? 1.95f : (isCounter ? 1.55f : 1.25f)),
                    color = lanceCol,
                    duration = 0.22f
                });
                if (mod == WeaponMod.Spear_Venom)
                {
                    // Second offset serpentine venom lance!
                    Vector3 side = new Vector3(-fwd.z, 0f, fwd.x) * 0.14f;
                    active.AddVfx(new Vfx3D
                    {
                        mesh = active.lanceMesh,
                        pos = Vector3.Lerp(atk3, tgt3, 0.25f) + side,
                        vel = fwd * 3.8f,
                        drag = 2.5f,
                        rot = Quaternion.Euler(0f, yaw + 8f, 0f),
                        startScale = new Vector3(0.32f, 0.32f, 0.55f),
                        endScale = new Vector3(0.14f, 0.14f, 1.30f),
                        color = new Color(0.36f, 1f, 0.48f, 0.92f),
                        duration = 0.24f
                    });
                }
                active.AddVfx(new Vfx3D
                {
                    mesh = active.ringVfxMesh,
                    pos = tgt3,
                    rot = Quaternion.Euler(90f, yaw, 0f),
                    startScale = Vector3.one * 0.12f,
                    endScale = Vector3.one * (isCounter ? 0.65f : 0.44f),
                    color = hasMod ? modCol : (isCounter ? new Color(1f, 0.84f, 0.25f, 0.90f) : new Color(1f, 0.95f, 0.80f, 0.82f)),
                    duration = 0.22f
                });
            }
        }
        else if (type == SoldierType.Shield)
        {
            Color shCol = hasMod ? modCol : new Color(0.45f, 0.88f, 1f, 0.92f);
            active.AddVfx(new Vfx3D
            {
                mesh = active.ringVfxMesh,
                pos = WorldPoint3D(target, 0.14f),
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.18f,
                endScale = Vector3.one * (mod == WeaponMod.Shield_Ember ? 1.25f : 0.92f),
                color = shCol,
                duration = 0.28f
            });
            active.AddVfx(new Vfx3D
            {
                mesh = active.crescentMesh,
                pos = mid3,
                rot = Quaternion.Euler(14f, yaw, 0f),
                rotVel = new Vector3(0f, mod == WeaponMod.Shield_Thorns ? -320f : -140f, 0f),
                startScale = Vector3.one * 0.36f,
                endScale = Vector3.one * (mod == WeaponMod.Shield_Fortress ? 0.95f : 0.76f),
                color = shCol,
                duration = 0.22f
            });
        }
        else
        {
            float tilt = mod == WeaponMod.Sword_Flame ? 75f : Random.Range(-22f, 22f);
            Color col = hasMod ? modCol : (isCounter ? new Color(1f, 0.82f, 0.22f, 0.98f) : new Color(1f, 0.96f, 0.86f, 0.92f));
            active.AddVfx(new Vfx3D
            {
                mesh = active.crescentMesh,
                pos = Vector3.Lerp(atk3, tgt3, 0.25f),
                rot = Quaternion.Euler(tilt, yaw - 52f, tilt * 0.6f),
                rotVel = new Vector3(0f, mod == WeaponMod.Sword_Storm ? 720f : 440f, 0f),
                startScale = Vector3.one * 0.42f,
                endScale = Vector3.one * (isCounter || mod == WeaponMod.Sword_Flame ? 1.15f : 0.88f),
                color = col,
                duration = 0.22f
            });
            if (mod == WeaponMod.Sword_Storm)
            {
                // 360-degree whirlwind ring around the spinning storm swordsman!
                active.AddVfx(new Vfx3D
                {
                    mesh = active.ringVfxMesh,
                    pos = WorldPoint3D(attacker, 0.30f),
                    rot = Quaternion.identity,
                    rotVel = new Vector3(0f, 540f, 0f),
                    startScale = Vector3.one * 0.32f,
                    endScale = Vector3.one * 1.18f,
                    color = new Color(0.50f, 0.84f, 1f, 0.86f),
                    duration = 0.26f
                });
            }
            if (isCounter || mod == WeaponMod.Sword_Bleed || mod == WeaponMod.Sword_Storm)
            {
                active.AddVfx(new Vfx3D
                {
                    mesh = active.crescentMesh,
                    pos = Vector3.Lerp(atk3, tgt3, 0.30f),
                    rot = Quaternion.Euler(-tilt, yaw + 52f, -tilt * 0.6f),
                    rotVel = new Vector3(0f, -460f, 0f),
                    startScale = Vector3.one * 0.36f,
                    endScale = Vector3.one * 1.00f,
                    color = hasMod ? modCol : new Color(1f, 0.65f, 0.16f, 0.90f),
                    duration = 0.24f
                });
            }
        }

        // Ballistic 3D metallic clash sparks!
        int sparks = isCounter ? 7 : 4;
        for (int i = 0; i < sparks; i++)
        {
            float a = (yaw + Random.Range(-85f, 85f)) * Mathf.Deg2Rad;
            float spd = Random.Range(1.8f, 4.2f);
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitCubeMesh,
                pos = tgt3,
                vel = new Vector3(Mathf.Sin(a) * spd, Random.Range(1.6f, 3.6f), Mathf.Cos(a) * spd),
                gravity = 11f,
                drag = 1.2f,
                rot = Quaternion.Euler(Random.Range(0f, 360f), Random.Range(0f, 360f), 0f),
                rotVel = new Vector3(360f, 240f, 180f),
                startScale = new Vector3(0.055f, 0.055f, 0.16f),
                endScale = Vector3.one * 0.015f,
                color = isCounter ? new Color(1f, 0.86f, 0.24f, 1f) : new Color(1f, 0.74f, 0.32f, 0.95f),
                duration = Random.Range(0.22f, 0.36f)
            });
        }

        if (isCounter)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.ringVfxMesh,
                pos = WorldPoint3D(target, 0.09f),
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.16f,
                endScale = Vector3.one * 0.96f,
                color = new Color(1f, 0.82f, 0.24f, 0.86f),
                duration = 0.30f
            });
        }
    }

    public static void SpawnBowRelease3D(Vector2 archer, Vector2 target, WeaponMod mod)
    {
        if (!IsActive3D || mod == WeaponMod.None || !FogProjector.IsVisible(archer)) return;
        Vector2 dir = (target - archer).sqrMagnitude > 0.001f ? (target - archer).normalized : Vector2.up;
        Color col = WeaponUpgradeSystem.GetSpec(mod).accentColor;
        Vector3 p = WorldPoint3D(archer + dir * 0.28f, 0.40f);
        active.AddVfx(new Vfx3D
        {
            mesh = active.ringVfxMesh,
            pos = p,
            rot = Quaternion.Euler(90f, Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg, 0f),
            startScale = Vector3.one * 0.08f,
            endScale = Vector3.one * 0.38f,
            color = new Color(col.r, col.g, col.b, 0.88f),
            duration = 0.20f
        });
    }

    public static void SpawnShieldBlock3D(Vector2 pos)
    {
        if (!IsActive3D || !FogProjector.IsVisible(pos)) return;
        Vector3 p = WorldPoint3D(pos, 0.34f);
        active.AddVfx(new Vfx3D
        {
            mesh = active.unitSphereMesh,
            pos = p,
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.30f,
            endScale = Vector3.one * 0.78f,
            color = new Color(0.32f, 0.86f, 1f, 0.52f),
            duration = 0.26f
        });
        active.AddVfx(new Vfx3D
        {
            mesh = active.ringVfxMesh,
            pos = WorldPoint3D(pos, 0.10f),
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.22f,
            endScale = Vector3.one * 0.85f,
            color = new Color(0.55f, 0.95f, 1f, 0.90f),
            duration = 0.28f
        });
    }

    public static void SpawnArrowImpact3D(Vector2 pos, bool isFireBolt, WeaponMod mod = WeaponMod.None)
    {
        if (!IsActive3D || !FogProjector.IsVisible(pos)) return;
        Vector3 p = WorldPoint3D(pos, 0.32f);
        if (mod == WeaponMod.Bow_Poison)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p,
                vel = Vector3.up * 0.55f,
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.20f,
                endScale = Vector3.one * 0.72f,
                color = new Color(0.24f, 0.92f, 0.34f, 0.76f),
                duration = 0.36f
            });
            active.AddVfx(new Vfx3D
            {
                mesh = active.ringVfxMesh,
                pos = WorldPoint3D(pos, 0.08f),
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.14f,
                endScale = Vector3.one * 0.74f,
                color = new Color(0.32f, 1f, 0.42f, 0.85f),
                duration = 0.30f
            });
            return;
        }
        if (mod == WeaponMod.Bow_Frost)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.ringVfxMesh,
                pos = WorldPoint3D(pos, 0.09f),
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.16f,
                endScale = Vector3.one * 0.92f,
                color = new Color(0.42f, 0.92f, 1f, 0.92f),
                duration = 0.34f
            });
            for (int i = 0; i < 4; i++)
            {
                float a = Random.Range(0f, 6.283f);
                active.AddVfx(new Vfx3D
                {
                    mesh = active.unitCubeMesh,
                    pos = p,
                    vel = new Vector3(Mathf.Cos(a) * 1.8f, Random.Range(1.4f, 2.8f), Mathf.Sin(a) * 1.8f),
                    gravity = 9f,
                    rot = Quaternion.Euler(45f, a * Mathf.Rad2Deg, 45f),
                    rotVel = new Vector3(260f, 240f, 0f),
                    startScale = Vector3.one * 0.09f,
                    endScale = Vector3.one * 0.02f,
                    color = new Color(0.72f, 0.96f, 1f, 0.96f),
                    duration = 0.30f
                });
            }
            return;
        }
        if (isFireBolt)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p,
                vel = Vector3.up * 0.6f,
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.22f,
                endScale = Vector3.one * 0.72f,
                color = new Color(1f, 0.55f, 0.12f, 0.92f),
                duration = 0.28f
            });
            for (int i = 0; i < 5; i++)
            {
                float a = Random.Range(0f, 6.283f);
                active.AddVfx(new Vfx3D
                {
                    mesh = active.unitCubeMesh,
                    pos = p,
                    vel = new Vector3(Mathf.Cos(a) * Random.Range(1.2f, 2.8f), Random.Range(1.5f, 3.2f), Mathf.Sin(a) * Random.Range(1.2f, 2.8f)),
                    gravity = 9f,
                    rot = Quaternion.identity,
                    rotVel = new Vector3(240f, 320f, 0f),
                    startScale = Vector3.one * 0.08f,
                    endScale = Vector3.one * 0.02f,
                    color = new Color(1f, 0.78f, 0.20f, 0.96f),
                    duration = 0.30f
                });
            }
        }
        else
        {
            for (int i = 0; i < 3; i++)
            {
                float a = Random.Range(0f, 6.283f);
                active.AddVfx(new Vfx3D
                {
                    mesh = active.unitCubeMesh,
                    pos = p,
                    vel = new Vector3(Mathf.Cos(a) * 1.6f, Random.Range(1.2f, 2.4f), Mathf.Sin(a) * 1.6f),
                    gravity = 10f,
                    rot = Quaternion.identity,
                    startScale = Vector3.one * 0.055f,
                    endScale = Vector3.one * 0.015f,
                    color = new Color(1f, 0.94f, 0.78f, 0.90f),
                    duration = 0.22f
                });
            }
        }
    }

    public static void SpawnMuzzleFlash3D(Vector2 from, Vector2 to, bool isCannon)
    {
        if (!IsActive3D || !FogProjector.IsVisible(from)) return;
        Vector2 dir = (to - from).sqrMagnitude > 0.001f ? (to - from).normalized : Vector2.up;
        float h = isCannon ? 0.58f : 1.28f; // Cannon deck height vs Tower parapet height!
        Vector3 p = WorldPoint3D(from + dir * (isCannon ? 0.55f : 0.20f), h);
        Vector3 fwd = new Vector3(dir.x, 0.15f, dir.y);

        active.AddVfx(new Vfx3D
        {
            mesh = active.unitSphereMesh,
            pos = p,
            vel = fwd * 0.8f,
            rot = Quaternion.identity,
            startScale = Vector3.one * (isCannon ? 0.34f : 0.22f),
            endScale = Vector3.one * (isCannon ? 0.88f : 0.48f),
            color = new Color(1f, 0.84f, 0.32f, 0.96f),
            duration = 0.16f
        });
        if (isCannon)
        {
            for (int i = 0; i < 3; i++)
            {
                active.AddVfx(new Vfx3D
                {
                    mesh = active.unitSphereMesh,
                    pos = p + new Vector3(Random.Range(-0.18f, 0.18f), Random.Range(-0.05f, 0.18f), Random.Range(-0.18f, 0.18f)),
                    vel = fwd * Random.Range(1.2f, 2.6f) + Vector3.up * Random.Range(0.4f, 1.1f),
                    drag = 2.4f,
                    rot = Quaternion.identity,
                    startScale = Vector3.one * 0.28f,
                    endScale = Vector3.one * 1.15f,
                    color = new Color(0.78f, 0.80f, 0.84f, 0.62f),
                    duration = Random.Range(0.45f, 0.70f)
                });
            }
        }
    }

    public static void SpawnCannonExplosion3D(Vector2 pos)
    {
        if (!IsActive3D || !FogProjector.IsVisible(pos)) return;
        bool onLand = IslandManager.IsLand(pos);
        Vector3 p = WorldPoint3D(pos, onLand ? 0.28f : 0.12f);

        if (!onLand) SpawnWaterSplash3D(pos, 1.45f);

        // Ground / water shockwave ring
        active.AddVfx(new Vfx3D
        {
            mesh = active.ringVfxMesh,
            pos = WorldPoint3D(pos, 0.08f),
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.35f,
            endScale = Vector3.one * 2.25f,
            color = new Color(1f, 0.72f, 0.22f, 0.88f),
            duration = 0.40f
        });
        // Blinding core flash
        active.AddVfx(new Vfx3D
        {
            mesh = active.unitSphereMesh,
            pos = p,
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.45f,
            endScale = Vector3.one * 1.55f,
            color = new Color(1f, 0.94f, 0.62f, 0.96f),
            duration = 0.22f
        });
        // Volumetric multi-layered fireballs
        for (int i = 0; i < 4; i++)
        {
            Vector3 off = new Vector3(Random.Range(-0.35f, 0.35f), Random.Range(0f, 0.32f), Random.Range(-0.35f, 0.35f));
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p + off,
                vel = Vector3.up * Random.Range(0.7f, 1.8f) + off * 1.5f,
                drag = 2.0f,
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.36f,
                endScale = Vector3.one * Random.Range(1.1f, 1.65f),
                color = new Color(1f, Random.Range(0.36f, 0.68f), 0.10f, 0.92f),
                duration = Random.Range(0.32f, 0.50f)
            });
        }
        // Rising dark smoke plumes
        for (int i = 0; i < 4; i++)
        {
            float a = Random.Range(0f, 6.283f);
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p + Vector3.up * 0.25f,
                vel = new Vector3(Mathf.Cos(a) * Random.Range(0.5f, 1.4f), Random.Range(1.1f, 2.2f), Mathf.Sin(a) * Random.Range(0.5f, 1.4f)),
                drag = 1.6f,
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.40f,
                endScale = Vector3.one * Random.Range(1.4f, 2.1f),
                color = new Color(0.24f, 0.24f, 0.27f, 0.68f),
                duration = Random.Range(0.65f, 0.95f)
            });
        }
        // Ballistic embers & shrapnel
        for (int i = 0; i < 8; i++)
        {
            float a = Random.Range(0f, 6.283f);
            float spd = Random.Range(2.4f, 5.2f);
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitCubeMesh,
                pos = p,
                vel = new Vector3(Mathf.Cos(a) * spd, Random.Range(2.8f, 5.6f), Mathf.Sin(a) * spd),
                gravity = 12f,
                rot = Quaternion.identity,
                rotVel = new Vector3(420f, 360f, 280f),
                startScale = Vector3.one * 0.10f,
                endScale = Vector3.one * 0.025f,
                color = new Color(1f, 0.72f, 0.20f, 1f),
                duration = Random.Range(0.35f, 0.58f)
            });
        }
    }

    public static void SpawnWaterSplash3D(Vector2 pos, float scale = 1f)
    {
        if (!IsActive3D || !FogProjector.IsVisible(pos)) return;
        Vector3 p = XYZ(pos, 0.05f);
        active.AddVfx(new Vfx3D
        {
            mesh = active.ringVfxMesh,
            pos = p,
            rot = Quaternion.identity,
            startScale = Vector3.one * (0.24f * scale),
            endScale = Vector3.one * (1.45f * scale),
            color = new Color(0.78f, 0.95f, 1f, 0.85f),
            duration = 0.52f
        });
        for (int i = 0; i < 4; i++)
        {
            float a = Random.Range(0f, 6.283f);
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p + Vector3.up * 0.1f,
                vel = new Vector3(Mathf.Cos(a) * 1.1f * scale, Random.Range(2.2f, 3.8f) * scale, Mathf.Sin(a) * 1.1f * scale),
                gravity = 10f,
                rot = Quaternion.identity,
                startScale = Vector3.one * (0.18f * scale),
                endScale = Vector3.one * (0.48f * scale),
                color = new Color(0.88f, 0.97f, 1f, 0.72f),
                duration = 0.45f
            });
        }
    }

    public static void SpawnTrailPuff3D(Vector2 pos, float height, bool isCannon, bool isFireBolt, WeaponMod mod = WeaponMod.None)
    {
        if (!IsActive3D || active.activeVfx.Count >= MaxVfx3D - 40 || !FogProjector.IsVisible(pos)) return;
        Vector3 p = XYZ(pos, active.Height(pos) + height + 0.36f);
        if (mod == WeaponMod.Bow_Poison)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p,
                vel = Vector3.up * 0.35f,
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.09f,
                endScale = Vector3.one * 0.24f,
                color = new Color(0.26f, 0.94f, 0.36f, 0.72f),
                duration = 0.24f
            });
            return;
        }
        if (mod == WeaponMod.Bow_Frost)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitCubeMesh,
                pos = p,
                rot = Quaternion.Euler(45f, 45f, 0f),
                rotVel = new Vector3(0f, 240f, 0f),
                startScale = Vector3.one * 0.08f,
                endScale = Vector3.one * 0.015f,
                color = new Color(0.55f, 0.95f, 1f, 0.86f),
                duration = 0.22f
            });
            return;
        }
        if (isCannon)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p,
                vel = Vector3.up * 0.45f,
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.14f,
                endScale = Vector3.one * 0.48f,
                color = new Color(0.44f, 0.44f, 0.48f, 0.54f),
                duration = 0.38f
            });
        }
        else if (isFireBolt)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p,
                vel = Vector3.up * 0.35f,
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.11f,
                endScale = Vector3.one * 0.02f,
                color = new Color(1f, 0.62f, 0.14f, 0.85f),
                duration = 0.22f
            });
        }
        else
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitCubeMesh,
                pos = p,
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.045f,
                endScale = Vector3.one * 0.01f,
                color = new Color(1f, 0.96f, 0.84f, 0.50f),
                duration = 0.15f
            });
        }
    }

    public static void SpawnDamageSmoke3D(Vector2 pos, bool onFire)
    {
        if (!IsActive3D || active.activeVfx.Count >= MaxVfx3D - 35 || !FogProjector.IsVisible(pos)) return;
        Vector3 p = WorldPoint3D(pos, 0.72f) + new Vector3(Random.Range(-0.25f, 0.25f), 0f, Random.Range(-0.25f, 0.25f));
        active.AddVfx(new Vfx3D
        {
            mesh = active.unitSphereMesh,
            pos = p,
            vel = new Vector3(Random.Range(-0.25f, 0.25f), Random.Range(0.85f, 1.35f), Random.Range(-0.25f, 0.25f)),
            drag = 0.8f,
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.22f,
            endScale = Vector3.one * 0.82f,
            color = new Color(0.20f, 0.20f, 0.22f, 0.56f),
            duration = 0.95f
        });
        if (onFire)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p - Vector3.up * 0.18f,
                vel = Vector3.up * 0.75f,
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.24f,
                endScale = Vector3.one * 0.08f,
                color = new Color(1f, Random.Range(0.42f, 0.68f), 0.12f, 0.88f),
                duration = 0.42f
            });
        }
    }

    public static void SpawnUnitDeath3D(Vector2 pos, Color teamColor)
    {
        if (!IsActive3D || !FogProjector.IsVisible(pos)) return;
        active.AddVfx(new Vfx3D
        {
            mesh = active.ringVfxMesh,
            pos = WorldPoint3D(pos, 0.08f),
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.18f,
            endScale = Vector3.one * 0.85f,
            color = new Color(teamColor.r, teamColor.g, teamColor.b, 0.82f),
            duration = 0.44f
        });
        active.AddVfx(new Vfx3D
        {
            mesh = active.unitSphereMesh,
            pos = WorldPoint3D(pos, 0.28f),
            vel = Vector3.up * 0.7f,
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.24f,
            endScale = Vector3.one * 0.76f,
            color = new Color(0.42f, 0.44f, 0.48f, 0.55f),
            duration = 0.52f
        });
    }

    public static void SpawnBuildingHit3D(Vector2 pos, bool heavy)
    {
        if (!IsActive3D || !FogProjector.IsVisible(pos)) return;
        Vector3 p = WorldPoint3D(pos, 0.52f);
        int count = heavy ? 6 : 3;
        for (int i = 0; i < count; i++)
        {
            float a = Random.Range(0f, 6.283f);
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitCubeMesh,
                pos = p,
                vel = new Vector3(Mathf.Cos(a) * Random.Range(1.2f, 2.8f), Random.Range(1.8f, 3.6f), Mathf.Sin(a) * Random.Range(1.2f, 2.8f)),
                gravity = 11f,
                rot = Quaternion.identity,
                rotVel = new Vector3(320f, 260f, 190f),
                startScale = Vector3.one * (heavy ? 0.12f : 0.08f),
                endScale = Vector3.one * 0.03f,
                color = i % 2 == 0 ? new Color(0.64f, 0.54f, 0.42f, 0.92f) : new Color(1f, 0.78f, 0.30f, 0.95f),
                duration = 0.38f
            });
        }
    }

    public static void SpawnBuildingCollapse3D(Vector2 pos, float footprint)
    {
        if (!IsActive3D || !FogProjector.IsVisible(pos)) return;
        float sc = Mathf.Clamp(footprint * 0.65f, 0.9f, 2.2f);
        Vector3 p = WorldPoint3D(pos, 0.45f);
        active.AddVfx(new Vfx3D
        {
            mesh = active.ringVfxMesh,
            pos = WorldPoint3D(pos, 0.09f),
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.35f,
            endScale = Vector3.one * (1.75f * sc),
            color = new Color(0.92f, 0.76f, 0.48f, 0.78f),
            duration = 0.48f
        });
        for (int i = 0; i < 6; i++)
        {
            float a = Random.Range(0f, 6.283f);
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitSphereMesh,
                pos = p,
                vel = new Vector3(Mathf.Cos(a) * Random.Range(0.9f, 2.2f), Random.Range(0.9f, 2.2f), Mathf.Sin(a) * Random.Range(0.9f, 2.2f)),
                drag = 1.6f,
                rot = Quaternion.identity,
                startScale = Vector3.one * (0.38f * sc),
                endScale = Vector3.one * (1.25f * sc),
                color = new Color(0.48f, 0.42f, 0.36f, 0.72f),
                duration = Random.Range(0.55f, 0.88f)
            });
        }
        for (int i = 0; i < 8; i++)
        {
            float a = Random.Range(0f, 6.283f);
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitCubeMesh,
                pos = p,
                vel = new Vector3(Mathf.Cos(a) * Random.Range(1.8f, 4.2f), Random.Range(2.4f, 5.2f), Mathf.Sin(a) * Random.Range(1.8f, 4.2f)),
                gravity = 12f,
                rot = Quaternion.identity,
                rotVel = new Vector3(400f, 300f, 250f),
                startScale = Vector3.one * 0.16f,
                endScale = Vector3.one * 0.05f,
                color = new Color(0.46f, 0.36f, 0.26f, 0.96f),
                duration = 0.62f
            });
        }
    }

    public static void SpawnHealSparkles3D(Vector2 pos, bool isFruitBoosted)
    {
        if (!IsActive3D || !FogProjector.IsVisible(pos)) return;
        int count = isFruitBoosted ? 4 : 2;
        for (int i = 0; i < count; i++)
        {
            Vector3 p = WorldPoint3D(pos, 0.32f) + new Vector3(Random.Range(-0.24f, 0.24f), Random.Range(0f, 0.22f), Random.Range(-0.24f, 0.24f));
            Color col = isFruitBoosted
                ? (i % 2 == 0 ? new Color(1f, 0.45f, 0.74f, 0.95f) : new Color(0.42f, 1f, 0.58f, 0.95f))
                : new Color(0.42f, 0.96f, 0.58f, 0.88f);
            active.AddVfx(new Vfx3D
            {
                mesh = active.unitCubeMesh,
                pos = p,
                vel = Vector3.up * Random.Range(0.9f, 1.6f),
                rot = Quaternion.Euler(45f, 45f, 0f),
                rotVel = new Vector3(0f, 220f, 0f),
                startScale = Vector3.one * (isFruitBoosted ? 0.11f : 0.08f),
                endScale = Vector3.one * 0.015f,
                color = col,
                duration = Random.Range(0.50f, 0.72f)
            });
        }
    }

    public static void SpawnPlacementBurst3D(Vector2 pos, bool isWater)
    {
        if (!IsActive3D || !FogProjector.IsVisible(pos)) return;
        if (isWater) { SpawnWaterSplash3D(pos, 0.95f); return; }
        active.AddVfx(new Vfx3D
        {
            mesh = active.ringVfxMesh,
            pos = WorldPoint3D(pos, 0.08f),
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.32f,
            endScale = Vector3.one * 1.38f,
            color = new Color(0.96f, 0.86f, 0.55f, 0.78f),
            duration = 0.36f
        });
    }

    public static void SpawnOrderPing3D(Vector2 pos, Color color, bool isAttack = false)
    {
        if (!IsActive3D) return;
        Vector3 p = WorldPoint3D(pos, 0.09f);
        active.AddVfx(new Vfx3D
        {
            mesh = active.ringVfxMesh,
            pos = p,
            rot = Quaternion.identity,
            startScale = Vector3.one * (isAttack ? 0.88f : 0.65f),
            endScale = Vector3.one * 0.12f,
            color = new Color(color.r, color.g, color.b, 0.95f),
            duration = 0.42f
        });
        active.AddVfx(new Vfx3D
        {
            mesh = active.ringVfxMesh,
            pos = p + Vector3.up * 0.02f,
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.14f,
            endScale = Vector3.one * (isAttack ? 1.15f : 0.82f),
            color = new Color(color.r, color.g, color.b, 0.65f),
            duration = 0.46f
        });
    }

    public static void SpawnStatusEffect3D(Vector2 pos, Color color, bool isRing = false)
    {
        if (!IsActive3D || active.activeVfx.Count >= MaxVfx3D - 35 || !FogProjector.IsVisible(pos)) return;
        if (isRing)
        {
            active.AddVfx(new Vfx3D
            {
                mesh = active.ringVfxMesh,
                pos = WorldPoint3D(pos, 0.10f),
                rot = Quaternion.identity,
                startScale = Vector3.one * 0.16f,
                endScale = Vector3.one * 0.78f,
                color = color,
                duration = 0.34f
            });
            return;
        }
        Vector3 p = WorldPoint3D(pos, 0.30f) + new Vector3(Random.Range(-0.18f, 0.18f), Random.Range(0f, 0.16f), Random.Range(-0.18f, 0.18f));
        active.AddVfx(new Vfx3D
        {
            mesh = active.unitSphereMesh,
            pos = p,
            vel = new Vector3(Random.Range(-0.25f, 0.25f), Random.Range(0.75f, 1.45f), Random.Range(-0.25f, 0.25f)),
            rot = Quaternion.identity,
            startScale = Vector3.one * 0.11f,
            endScale = Vector3.one * 0.03f,
            color = color,
            duration = 0.42f
        });
    }

    // ── Per-Frame 3D Combat Render Pass (VFX + World HP/Shield Bars + Range Rings) ──

    private void TickCombat3D(float dt)
    {
        if (vfxTransMat == null || view == null) return;

        // 1. Update & Draw 3D VFX
        Quaternion camRot = view.transform.rotation;
        for (int i = activeVfx.Count - 1; i >= 0; i--)
        {
            Vfx3D fx = activeVfx[i];
            fx.elapsed += dt;
            if (fx.elapsed >= fx.duration)
            {
                activeVfx.RemoveAt(i);
                continue;
            }

            float t = fx.elapsed / fx.duration;
            float easeOut = 1f - (1f - t) * (1f - t);

            if (fx.gravity != 0f) fx.vel.y -= fx.gravity * dt;
            if (fx.drag > 0f) fx.vel *= Mathf.Exp(-fx.drag * dt);
            fx.pos += fx.vel * dt;
            if (fx.rotVel.sqrMagnitude > 0.001f) fx.rot *= Quaternion.Euler(fx.rotVel * dt);

            activeVfx[i] = fx;

            Vector3 sc = Vector3.LerpUnclamped(fx.startScale, fx.endScale, easeOut);
            float alpha = t < 0.30f ? 1f : Mathf.Clamp01(1f - (t - 0.30f) / 0.70f);
            Color c = fx.color;
            c.a *= alpha;
            vfxBlock.Clear();
            vfxBlock.SetColor("_BaseColor", c);

            Quaternion rot = fx.billboard ? camRot : fx.rot;
            Graphics.DrawMesh(fx.mesh, Matrix4x4.TRS(fx.pos, rot, sc), vfxTransMat, Layer, view, 0, vfxBlock);
        }

        // 2. Draw 3D World-Space Billboard HP, Shield & Construction Bars
        DrawBars3D(camRot);

        // 3. Draw 3D Tactical Attack Range Rings for Selected Soldiers / Towers / Ships
        DrawTacticalOverlays3D();

        // 4. Draw 12 Bespoke Tier-Scaled 3D Weapon Auras (Stufe I -> II -> III!)
        DrawWeaponAuras3D(dt);

        // 5. Draw 3D Build-Mode Resource Overlay Icons (Wood -> Wood icon, Stone -> Stone icon, etc.!)
        if (buildIconsActive) DrawBuildResourceIcons3D(camRot);

        // 6. Draw 3D Floating Ocean Treasure Wrecks (bobbing golden chests + pulsing shimmer rings!)
        DrawOceanTreasures3D();
    }

    private void DrawOceanTreasures3D()
    {
        if (unitCubeMesh == null || ringVfxMesh == null || vfxOpaqueMat == null || vfxTransMat == null) return;
        var list = OceanTreasureSystem.ActiveTreasures;
        if (list.Count == 0) return;

        float t = Time.time;
        Vector2 camCenter = source != null ? (Vector2)source.transform.position : Vector2.zero;
        float maxDist = Mathf.Max(34f, reach + 10f);

        for (int i = 0; i < list.Count; i++)
        {
            var n = list[i];
            if (n == null || n.claimed) continue;
            if (Mathf.Abs(n.pos.x - camCenter.x) > maxDist || Mathf.Abs(n.pos.y - camCenter.y) > maxDist) continue;
            if (!FogProjector.IsExplored(n.pos)) continue;

            float bob = 0.08f + Mathf.Sin(t * 2.4f + n.phase) * 0.07f;
            Quaternion rock = Quaternion.Euler(Mathf.Sin(t * 1.9f + n.phase) * 8f, t * 24f + n.phase * 57f, Mathf.Cos(t * 1.5f + n.phase) * 7f);
            Vector3 p = XYZ(n.pos, bob);
            Color accent = OceanTreasureSystem.GetKindColor(n.kind);

            // Wooden treasure chest body
            vfxBlock.Clear();
            vfxBlock.SetColor("_BaseColor", new Color(0.46f, 0.27f, 0.13f, 1f));
            Graphics.DrawMesh(unitCubeMesh, Matrix4x4.TRS(p + Vector3.up * 0.18f, rock, new Vector3(0.62f, 0.36f, 0.44f)), vfxOpaqueMat, Layer, view, 0, vfxBlock);

            // Glowing golden trim lid
            vfxBlock.Clear();
            vfxBlock.SetColor("_BaseColor", Color.Lerp(new Color(0.98f, 0.80f, 0.24f, 1f), accent, 0.45f));
            Graphics.DrawMesh(unitCubeMesh, Matrix4x4.TRS(p + Vector3.up * 0.38f, rock, new Vector3(0.66f, 0.12f, 0.48f)), vfxOpaqueMat, Layer, view, 0, vfxBlock);

            // Pulsing shimmer ring on the water surface
            float pulse = 0.85f + 0.28f * Mathf.Sin(t * 3.2f + n.phase);
            vfxBlock.Clear();
            vfxBlock.SetColor("_BaseColor", new Color(accent.r, accent.g, accent.b, 0.62f));
            Graphics.DrawMesh(ringVfxMesh, Matrix4x4.TRS(XYZ(n.pos, 0.05f), Quaternion.identity, Vector3.one * (0.95f * pulse)), vfxTransMat, Layer, view, 0, vfxBlock);
        }
    }

    private void DrawWeaponAuras3D(float dt)
    {
        if (ringVfxMesh == null || vfxTransMat == null || unitSphereMesh == null) return;

        float now = Time.time;
        auraParticleTimer -= dt;
        bool spawnAmbientMotes = auraParticleTimer <= 0f;
        if (spawnAmbientMotes) auraParticleTimer = 0.28f;

        Vector2 camCenter = source != null ? (Vector2)source.transform.position : Vector2.zero;
        float maxDist = Mathf.Max(26f, reach);

        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (!s || s.IsDead || s.isEmbarked || s.weaponMod == WeaponMod.None || !s.gameObject.activeInHierarchy) continue;
            Vector2 pos = s.Position2D;
            if (Mathf.Abs(pos.x - camCenter.x) > maxDist || Mathf.Abs(pos.y - camCenter.y) > maxDist) continue;
            if (!s.IsOwnedByLocalPlayer && !FogProjector.IsVisible(pos)) continue;

            WeaponMod mod = s.weaponMod;
            int tier = Mathf.Clamp(s.weaponModTier, 1, WeaponUpgradeSystem.MaxTier);
            WeaponUpgradeSystem.GetSkinAndAuraPalette(mod, out _, out Color primary, out Color secondary);

            float seed = (s.netId * 0.73f) % 6.283f;
            float baseH = Height(pos);
            if (BuildingManager.IsStegAt(pos)) baseH = Mathf.Max(baseH, .13f);
            Vector3 foot = XYZ(pos, baseH + 0.065f);

            // Tier scaling: Stufe I = clean subtle aura, Stufe II = vivid dual aura + orbiters, Stufe III = radiant triple legendary aura!
            float tierScale = tier == 1 ? 0.86f : (tier == 2 ? 1.06f : 1.28f);
            float tierAlpha = tier == 1 ? 0.38f : (tier == 2 ? 0.58f : 0.78f);

            // Layer 1 (ALL Tiers I-III): Signature Ground Energy Ring
            float pulseRate = mod == WeaponMod.Sword_Storm ? 7.5f : (mod == WeaponMod.Sword_Bleed ? 4.8f : 3.2f);
            float pulse = 1f + (0.06f + tier * 0.025f) * Mathf.Sin(now * pulseRate + seed);
            Color ringCol = new Color(primary.r, primary.g, primary.b, tierAlpha);
            vfxBlock.Clear();
            vfxBlock.SetColor("_BaseColor", ringCol);
            Graphics.DrawMesh(ringVfxMesh,
                Matrix4x4.TRS(foot, Quaternion.Euler(0f, now * (mod == WeaponMod.Sword_Storm ? 140f : 35f) + seed * 57f, 0f),
                Vector3.one * (0.44f * tierScale * pulse)),
                vfxTransMat, Layer, view, 0, vfxBlock);

            // Layer 2 (Tier II & III): Counter-Rotating Secondary Halo
            if (tier >= 2)
            {
                float haloPulse = 1f + 0.07f * Mathf.Cos(now * (pulseRate * 0.8f) + seed);
                Color secRingCol = new Color(secondary.r, secondary.g, secondary.b, tier == 3 ? 0.56f : 0.36f);
                vfxBlock.Clear();
                vfxBlock.SetColor("_BaseColor", secRingCol);
                Graphics.DrawMesh(ringVfxMesh,
                    Matrix4x4.TRS(foot + Vector3.up * 0.025f, Quaternion.Euler(0f, -now * 55f, 0f),
                    Vector3.one * (0.56f * tierScale * haloPulse)),
                    vfxTransMat, Layer, view, 0, vfxBlock);
            }

            // Layer 3: Bespoke Orbiting Elemental Geometry unique to EVERY Weapon Mod!
            int orbCount = tier == 1 ? 1 : (tier == 2 ? 2 : 3);
            float orbitRadius = 0.32f + tier * 0.065f;
            float orbitY = baseH + 0.30f + tier * 0.04f;

            switch (mod)
            {
                case WeaponMod.Bow_Fire:
                case WeaponMod.Sword_Flame:
                case WeaponMod.Shield_Ember:
                {
                    // Flickering orbiting flame orbs bobbing warmly!
                    float spd = mod == WeaponMod.Sword_Flame ? 2.8f : 2.1f;
                    for (int k = 0; k < orbCount; k++)
                    {
                        float a = now * spd + seed + k * (6.283f / orbCount);
                        float bob = 0.07f * Mathf.Sin(now * 6.5f + k * 2.1f);
                        Vector3 p = new Vector3(pos.x + Mathf.Cos(a) * orbitRadius, orbitY + bob, pos.y + Mathf.Sin(a) * orbitRadius);
                        Color fc = Color.Lerp(primary, secondary, 0.5f + 0.5f * Mathf.Sin(now * 9f + k));
                        fc.a = tierAlpha + 0.16f;
                        vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", fc);
                        Graphics.DrawMesh(unitSphereMesh, Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * (0.065f + tier * 0.018f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    }
                    break;
                }
                case WeaponMod.Bow_Poison:
                case WeaponMod.Spear_Venom:
                {
                    // Swirling toxic emerald venom bubbles!
                    for (int k = 0; k < orbCount + 1; k++)
                    {
                        float a = now * 1.9f + seed + k * (6.283f / (orbCount + 1));
                        float rise = Mathf.Repeat(now * 0.7f + k * 0.31f + seed, 1f);
                        Vector3 p = new Vector3(pos.x + Mathf.Cos(a) * (orbitRadius * 0.85f), baseH + 0.14f + rise * 0.44f, pos.y + Mathf.Sin(a) * (orbitRadius * 0.85f));
                        Color pc = Color.Lerp(primary, secondary, rise);
                        pc.a = (1f - rise * 0.75f) * (tierAlpha + 0.15f);
                        vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", pc);
                        Graphics.DrawMesh(unitSphereMesh, Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * (0.055f + tier * 0.015f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    }
                    break;
                }
                case WeaponMod.Bow_Frost:
                {
                    // Rotating hovering crystalline ice diamonds!
                    for (int k = 0; k < orbCount; k++)
                    {
                        float a = -now * 1.6f + seed + k * (6.283f / orbCount);
                        float bob = 0.05f * Mathf.Sin(now * 3.5f + k * 1.7f);
                        Vector3 p = new Vector3(pos.x + Mathf.Cos(a) * orbitRadius, orbitY + 0.05f + bob, pos.y + Mathf.Sin(a) * orbitRadius);
                        Color ic = Color.Lerp(primary, secondary, 0.5f);
                        ic.a = tierAlpha + 0.18f;
                        vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", ic);
                        Quaternion q = Quaternion.Euler(45f, now * 90f + k * 60f, 45f);
                        Graphics.DrawMesh(unitCubeMesh, Matrix4x4.TRS(p, q, new Vector3(0.055f, 0.095f, 0.055f) * (0.85f + tier * 0.18f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    }
                    break;
                }
                case WeaponMod.Sword_Bleed:
                {
                    // Razor-sharp orbiting crimson crescent shards!
                    for (int k = 0; k < orbCount; k++)
                    {
                        float a = now * 3.2f + seed + k * (6.283f / orbCount);
                        Vector3 p = new Vector3(pos.x, orbitY - 0.04f, pos.y);
                        Color bc = new Color(primary.r, primary.g, primary.b, tierAlpha + 0.14f);
                        vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", bc);
                        Graphics.DrawMesh(crescentMesh, Matrix4x4.TRS(p, Quaternion.Euler(10f, a * Mathf.Rad2Deg, 0f), Vector3.one * (0.36f + tier * 0.08f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    }
                    break;
                }
                case WeaponMod.Sword_Storm:
                {
                    // High-speed electric wind-vortex crescent + zipping lightning sparks!
                    Color wc = new Color(primary.r, primary.g, primary.b, tierAlpha + 0.12f);
                    vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", wc);
                    Graphics.DrawMesh(crescentMesh, Matrix4x4.TRS(new Vector3(pos.x, orbitY, pos.y), Quaternion.Euler(0f, now * 340f + seed * 57f, 0f), Vector3.one * (0.40f + tier * 0.09f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    if (tier >= 2)
                    {
                        Color lc = new Color(secondary.r, secondary.g, secondary.b, tierAlpha + 0.18f);
                        vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", lc);
                        Graphics.DrawMesh(crescentMesh, Matrix4x4.TRS(new Vector3(pos.x, orbitY + 0.10f, pos.y), Quaternion.Euler(14f, -now * 280f, -10f), Vector3.one * (0.34f + tier * 0.07f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    }
                    break;
                }
                case WeaponMod.Spear_Halberd:
                {
                    // Heavy royal violet-gold floating armor-breaker runes!
                    for (int k = 0; k < orbCount; k++)
                    {
                        float a = now * 1.4f + seed + k * (6.283f / orbCount);
                        Vector3 p = new Vector3(pos.x + Mathf.Cos(a) * orbitRadius, orbitY + 0.06f, pos.y + Mathf.Sin(a) * orbitRadius);
                        Color hc = Color.Lerp(primary, secondary, k % 2 == 0 ? 0.15f : 0.85f);
                        hc.a = tierAlpha + 0.16f;
                        vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", hc);
                        Graphics.DrawMesh(unitCubeMesh, Matrix4x4.TRS(p, Quaternion.Euler(35f, now * 75f + k * 90f, 35f), Vector3.one * (0.075f + tier * 0.018f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    }
                    break;
                }
                case WeaponMod.Spear_Phalanx:
                {
                    // Regal golden phalanx crest sigils orbiting slowly!
                    for (int k = 0; k < orbCount; k++)
                    {
                        float a = now * 1.1f + seed + k * (6.283f / orbCount);
                        Vector3 p = new Vector3(pos.x + Mathf.Cos(a) * (orbitRadius * 1.05f), orbitY, pos.y + Mathf.Sin(a) * (orbitRadius * 1.05f));
                        Color gc = Color.Lerp(primary, secondary, 0.4f);
                        gc.a = tierAlpha + 0.18f;
                        vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", gc);
                        Graphics.DrawMesh(lanceMesh, Matrix4x4.TRS(p, Quaternion.Euler(-90f, a * Mathf.Rad2Deg, 0f), Vector3.one * (0.14f + tier * 0.03f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    }
                    break;
                }
                case WeaponMod.Shield_Thorns:
                {
                    // Outward-pointing rotating metallic thorn spikes!
                    int spikes = tier == 1 ? 3 : (tier == 2 ? 4 : 6);
                    for (int k = 0; k < spikes; k++)
                    {
                        float a = now * 1.5f + seed + k * (6.283f / spikes);
                        Vector3 p = new Vector3(pos.x + Mathf.Sin(a) * (orbitRadius * 0.92f), baseH + 0.18f, pos.y + Mathf.Cos(a) * (orbitRadius * 0.92f));
                        Color tc = Color.Lerp(primary, secondary, 0.35f);
                        tc.a = tierAlpha + 0.18f;
                        vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", tc);
                        Graphics.DrawMesh(lanceMesh, Matrix4x4.TRS(p, Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f), Vector3.one * (0.16f + tier * 0.03f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    }
                    break;
                }
                case WeaponMod.Shield_Fortress:
                {
                    // Floating azure-steel bastion shield plates orbiting steadily!
                    int plates = tier == 1 ? 2 : (tier == 2 ? 3 : 4);
                    for (int k = 0; k < plates; k++)
                    {
                        float a = now * 0.95f + seed + k * (6.283f / plates);
                        Vector3 p = new Vector3(pos.x + Mathf.Sin(a) * (orbitRadius * 1.02f), orbitY - 0.02f, pos.y + Mathf.Cos(a) * (orbitRadius * 1.02f));
                        Color fc = Color.Lerp(primary, secondary, 0.35f);
                        fc.a = tierAlpha + 0.14f;
                        vfxBlock.Clear(); vfxBlock.SetColor("_BaseColor", fc);
                        Graphics.DrawMesh(unitCubeMesh, Matrix4x4.TRS(p, Quaternion.Euler(0f, a * Mathf.Rad2Deg, 0f), new Vector3(0.14f + tier * 0.025f, 0.20f + tier * 0.03f, 0.035f)), vfxTransMat, Layer, view, 0, vfxBlock);
                    }
                    break;
                }
            }

            // Tier III Legendary Radiant Crown + Rising Elemental Motes (Tier II occasional, Tier III steady!)
            if (tier >= 3)
            {
                Color crownCol = new Color(secondary.r, secondary.g, secondary.b, 0.45f + 0.15f * Mathf.Sin(now * 4.5f + seed));
                vfxBlock.Clear();
                vfxBlock.SetColor("_BaseColor", crownCol);
                Graphics.DrawMesh(ringVfxMesh,
                    Matrix4x4.TRS(new Vector3(pos.x, baseH + 0.66f, pos.y), Quaternion.Euler(0f, now * 65f, 0f), Vector3.one * 0.24f),
                    vfxTransMat, Layer, view, 0, vfxBlock);
            }

            if (spawnAmbientMotes && activeVfx.Count < MaxVfx3D - 60)
            {
                float chance = tier == 1 ? 0.16f : (tier == 2 ? 0.40f : 0.78f);
                if (Random.value < chance)
                {
                    Vector3 mp = new Vector3(pos.x + Random.Range(-0.24f, 0.24f), baseH + 0.16f, pos.y + Random.Range(-0.24f, 0.24f));
                    Color mc = Color.Lerp(primary, secondary, Random.value);
                    mc.a = 0.85f;
                    AddVfx(new Vfx3D
                    {
                        mesh = (mod == WeaponMod.Bow_Frost || mod == WeaponMod.Spear_Halberd) ? unitCubeMesh : unitSphereMesh,
                        pos = mp,
                        vel = new Vector3(Random.Range(-0.18f, 0.18f), Random.Range(0.55f, 1.15f), Random.Range(-0.18f, 0.18f)),
                        rot = Quaternion.Euler(45f, Random.Range(0f, 360f), 45f),
                        rotVel = new Vector3(0f, 180f, 0f),
                        startScale = Vector3.one * (0.045f + tier * 0.015f),
                        endScale = Vector3.one * 0.01f,
                        color = mc,
                        duration = 0.55f
                    });
                }
            }
        }
    }

    private Material GetDepositIconMaterial(ResourceType type)
    {
        int idx = (int)type;
        if (idx < 0 || idx >= (int)ResourceType.None) return null;
        if (depositIconMats == null) depositIconMats = new Material[(int)ResourceType.None];
        if (depositIconMats[idx] != null) return depositIconMats[idx];

        Texture2D tex = Resources.Load<Texture2D>($"{type}_Overlay");
        if (tex == null) return null;

        Material m = new Material(vfxTransMat) { enableInstancing = true, renderQueue = 3050 };
        m.mainTexture = tex;
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
        depositIconMats[idx] = m;
        return m;
    }

    private void DrawBuildResourceIcons3D(Quaternion camRot)
    {
        var im = IslandManager.Instance;
        if (im == null || unitQuadMesh == null || vfxTransMat == null) return;

        var pm = PlacementManager.Instance;
        ResourceType required = (pm != null && pm.IsPlacing && pm.CurrentBuilding != null)
            ? pm.CurrentBuilding.requiredResourceType
            : ResourceType.None;
        bool filterByRequired = required != ResourceType.None;

        Vector2 camCenter = source != null ? (Vector2)source.transform.position : Vector2.zero;
        float maxDist = Mathf.Max(22f, reach);
        float pulse = 1f + 0.08f * Mathf.Sin(Time.unscaledTime * 5.2f);
        Quaternion groundFlat = Quaternion.Euler(90f, 0f, 0f);

        foreach (var node in im.Nodes)
        {
            if (node.type == ResourceType.None || !node.sr || !node.sr.enabled) continue;
            if (Mathf.Abs(node.pos.x - camCenter.x) > maxDist || Mathf.Abs(node.pos.y - camCenter.y) > maxDist) continue;
            if (BuildingManager.IsOccupied(node.pos) || !FogProjector.IsExplored(node.pos)) continue;

            Material iconMat = GetDepositIconMaterial(node.type);
            if (iconMat == null) continue;

            bool isMatch = !filterByRequired || node.type == required;
            float groundH = Height(node.pos);

            // Subtle colored ground tile highlight underneath matching resources during placement!
            if (filterByRequired && isMatch)
            {
                vfxBlock.Clear();
                vfxBlock.SetColor("_BaseColor", new Color(0.24f, 0.96f, 0.52f, 0.34f + 0.12f * Mathf.Sin(Time.unscaledTime * 5.2f)));
                Graphics.DrawMesh(unitQuadMesh, Matrix4x4.TRS(XYZ(node.pos, groundH + 0.07f), groundFlat, Vector3.one * 0.96f), vfxTransMat, Layer, view, 0, vfxBlock);
            }

            // Crisp camera-facing resource icon hovering cleanly over the deposit tile!
            float sc = isMatch ? (filterByRequired ? 0.96f * pulse : 0.86f) : 0.62f;
            Color tint = isMatch ? Color.white : new Color(0.75f, 0.78f, 0.84f, 0.52f);
            vfxBlock.Clear();
            vfxBlock.SetColor("_BaseColor", tint);
            Graphics.DrawMesh(unitQuadMesh, Matrix4x4.TRS(XYZ(node.pos, groundH + 0.36f), camRot, Vector3.one * sc), iconMat, Layer, view, 0, vfxBlock);
        }
    }

    private void DrawBillboardBar3D(Vector3 worldPos, Quaternion camRot, float width, float height, float pct, Color fillCol, float shieldPct = 0f)
    {
        pct = Mathf.Clamp01(pct);
        Vector3 right = camRot * Vector3.right;
        Vector3 up = camRot * Vector3.up;
        Vector3 back = camRot * Vector3.forward;

        // Dark background frame
        barBlock.Clear();
        barBlock.SetColor("_BaseColor", new Color(0.05f, 0.06f, 0.09f, 0.90f));
        Graphics.DrawMesh(unitQuadMesh, Matrix4x4.TRS(worldPos + back * 0.02f, camRot, new Vector3(width + 0.05f, height + 0.035f, 1f)), vfxOpaqueMat, Layer, view, 0, barBlock);

        // HP fill bar
        if (pct > 0.005f)
        {
            Vector3 fillPos = worldPos - right * (width * (1f - pct) * 0.5f);
            barBlock.Clear();
            barBlock.SetColor("_BaseColor", fillCol);
            Graphics.DrawMesh(unitQuadMesh, Matrix4x4.TRS(fillPos, camRot, new Vector3(width * pct, height, 1f)), vfxOpaqueMat, Layer, view, 0, barBlock);
        }

        // Cyan Shield bar perched neatly above HP bar
        if (shieldPct > 0.01f)
        {
            float sp = Mathf.Clamp01(shieldPct);
            float shH = height * 0.58f;
            Vector3 shPos = worldPos + up * (height * 0.92f) - right * (width * (1f - sp) * 0.5f);
            barBlock.Clear();
            barBlock.SetColor("_BaseColor", new Color(0.32f, 0.85f, 1f, 0.96f));
            Graphics.DrawMesh(unitQuadMesh, Matrix4x4.TRS(shPos, camRot, new Vector3(width * sp, shH, 1f)), vfxOpaqueMat, Layer, view, 0, barBlock);
        }
    }

    private void DrawBars3D(Quaternion camRot)
    {
        if (unitQuadMesh == null || vfxOpaqueMat == null) return;
        float zoomScale = Mathf.Clamp(view.orthographicSize / 16f, 0.72f, 1.45f);

        // Soldiers: show when selected, damaged, or actively fighting
        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (!s || s.IsDead || s.isEmbarked || !s.gameObject.activeInHierarchy) continue;
            if (!s.IsOwnedByLocalPlayer && !FogProjector.IsVisible(s.Position2D)) continue;

            float hpPct = s.currentHealth / Mathf.Max(1f, s.maxHealth);
            float shPct = s.shield > 0f ? s.currentShield / s.shield : 0f;
            bool show = s.IsSelected || hpPct < 0.995f || (s.shield > 0f && shPct < 0.995f) || s.IsInCombat;
            if (!show) continue;

            Vector3 p = WorldPoint3D(s.Position2D, 0.82f);
            Color col = s.IsOwnedByLocalPlayer
                ? Color.Lerp(UITheme.TextNegative, UITheme.TextPositive, hpPct)
                : PlayerColorUtility.GetColorForActor(s.ownerActorNumber, false);
            DrawBillboardBar3D(p, camRot, 0.64f * zoomScale, 0.085f * zoomScale, hpPct, col, shPct);
        }

        // Damaged or constructing Buildings & Ships
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            BuildingInstance b = BuildingInstance.AllBuildings[i];
            if (!b || !b.data || !b.gameObject.activeInHierarchy) continue;
            if (!b.isLocal && !FogProjector.IsVisible(b.transform.position)) continue;

            bool buildingNow = !b.IsConstructed();
            float hpPct = b.currentHP / (float)Mathf.Max(1, b.maxHP);
            if (!buildingNow && hpPct >= 0.995f) continue;

            float topY = b.data.shipData != null ? 1.45f : (Mathf.Max(b.FootprintWidth, b.FootprintHeight) >= 3 ? 1.85f : 1.25f);
            Vector3 p = WorldPoint3D(b.transform.position, topY);
            float barW = Mathf.Clamp(Mathf.Max(b.FootprintWidth, b.FootprintHeight) * 0.58f, 0.75f, 1.85f) * zoomScale;

            if (buildingNow)
            {
                DrawBillboardBar3D(p, camRot, barW, 0.10f * zoomScale, b.ConstructionProgress, new Color(0.96f, 0.76f, 0.24f, 1f));
            }
            else
            {
                Color col = b.isLocal
                    ? Color.Lerp(UITheme.TextNegative, UITheme.TextPositive, hpPct)
                    : PlayerColorUtility.GetColorForActor(b.ownerActorNumber, false);
                DrawBillboardBar3D(p, camRot, barW, 0.11f * zoomScale, hpPct, col);
            }
        }

        // Damaged Villagers
        for (int i = 0; i < villagers.Count; i++)
        {
            Villager v = villagers[i];
            if (!v || !v.Exposed || v.Health >= Villager.MaxHealth - 0.05f) continue;
            if (!v.isLocal && !FogProjector.IsVisible(v.transform.position)) continue;
            float hpPct = v.Health / Villager.MaxHealth;
            Vector3 p = WorldPoint3D(v.transform.position, 0.74f);
            DrawBillboardBar3D(p, camRot, 0.50f * zoomScale, 0.07f * zoomScale, hpPct, v.isLocal ? UITheme.TextPositive : UITheme.TextNegative);
        }
    }

    private void DrawTerrainRing3D(Vector2 center, float radius, float thickness, Color color)
    {
        if (rangeRingMesh == null || rangeRingVerts == null || radius <= 0.1f) return;
        float rIn = Mathf.Max(0.05f, radius - thickness * 0.5f);
        float rOut = radius + thickness * 0.5f;
        for (int i = 0; i < RangeRingSegs; i++)
        {
            float a = i * Mathf.PI * 2f / RangeRingSegs;
            float s = Mathf.Sin(a), c = Mathf.Cos(a);
            Vector2 pIn = center + new Vector2(s * rIn, c * rIn);
            Vector2 pOut = center + new Vector2(s * rOut, c * rOut);
            rangeRingVerts[i * 2] = XYZ(pIn, Height(pIn) + 0.08f);
            rangeRingVerts[i * 2 + 1] = XYZ(pOut, Height(pOut) + 0.08f);
        }
        rangeRingMesh.vertices = rangeRingVerts;
        rangeRingMesh.RecalculateBounds();
        vfxBlock.Clear();
        vfxBlock.SetColor("_BaseColor", color);
        Graphics.DrawMesh(rangeRingMesh, Matrix4x4.identity, vfxTransMat, Layer, view, 0, vfxBlock);
    }

    private void DrawTacticalOverlays3D()
    {
        // Selected soldiers' attack range ring (capped to first 4 distinct archers/soldiers to keep view clean)
        if (SelectionManager.Instance != null && SelectionManager.Instance.SelectedSoldiers.Count > 0)
        {
            var sel = SelectionManager.Instance.SelectedSoldiers;
            int drawn = 0;
            for (int i = 0; i < sel.Count && drawn < 5; i++)
            {
                Soldier s = sel[i];
                if (!s || s.IsDead || s.isEmbarked) continue;
                // Always show Archers' long range; show melee range only for small squads (<= 3)
                if (s.soldierType != SoldierType.Bow && sel.Count > 3) continue;
                Color c = PlayerColorUtility.GetColorForActor(s.ownerActorNumber, true);
                c.a = 0.42f;
                DrawTerrainRing3D(s.Position2D, s.attackRange, 0.11f, c);
                drawn++;
            }
        }

        // Selected Defense Tower range ring in 3D
        if (BuildingInfoPanel.Instance != null && BuildingInfoPanel.Instance.CurrentBuilding != null)
        {
            BuildingInstance cur = BuildingInfoPanel.Instance.CurrentBuilding;
            if (cur && cur.data != null && cur.data.isDefenseTower && cur.data.towerRange > 0f)
            {
                DrawTerrainRing3D(cur.transform.position, cur.data.towerRange, 0.16f, new Color(0.98f, 0.80f, 0.26f, 0.62f));
            }
        }

        // Selected Military Ship cannon range ring in 3D
        if (ShipCargoUI.Instance != null && ShipCargoUI.Instance.CurrentShip != null)
        {
            Ship curShip = ShipCargoUI.Instance.CurrentShip;
            if (curShip && curShip.IsMilitaryShip())
            {
                DrawTerrainRing3D(curShip.transform.position, curShip.CannonRange, 0.18f, new Color(1f, 0.44f, 0.24f, 0.56f));
            }
        }
    }
}
