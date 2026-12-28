using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Procedural 3D Armor, War-Helm, Horn, Spike, Cape & Weapon-Upgrade Sculptor for IslesView 3D.
/// Physically transforms upgraded soldiers across Stufe I -> Stufe II -> Stufe III into fierce,
/// heavily armored, unmistakably aggressive war champions — parented directly to their animated bones!
/// </summary>
public sealed partial class IslesView
{
    private Mesh gearHornMesh;
    private Mesh gearSpikeMesh;
    private Mesh gearPauldronMesh;
    private Mesh gearCrestMesh;
    private Mesh gearCapeMesh;
    private Mesh gearVisorMesh;
    private Mesh gearBladeMesh;
    private Material gearArmorMat;
    private Material gearGlowMat;

    private void InitSkinGear3D()
    {
        gearHornMesh = BuildCurvedHornMesh();
        gearSpikeMesh = BuildWarSpikeMesh();
        gearPauldronMesh = BuildPauldronMesh();
        gearCrestMesh = BuildHelmCrestMesh();
        gearCapeMesh = BuildJaggedCapeMesh();
        gearVisorMesh = BuildWarVisorMesh();
        gearBladeMesh = BuildWeaponBladeAddonMesh();

        var surfaceTemplate = Resources.Load<Material>(Folder + "Surface");
        gearArmorMat = new Material(surfaceTemplate) { enableInstancing = true };
        gearArmorMat.SetFloat("_Smoothness", 0.62f);
        gearArmorMat.SetFloat("_Metallic", 0.55f);
        gearArmorMat.EnableKeyword("_EMISSION");
        gearArmorMat.SetColor("_EmissionColor", Color.black);

        gearGlowMat = new Material(marker) { enableInstancing = true };
    }

    private void DisposeSkinGear3D()
    {
        Release(gearHornMesh); gearHornMesh = null;
        Release(gearSpikeMesh); gearSpikeMesh = null;
        Release(gearPauldronMesh); gearPauldronMesh = null;
        Release(gearCrestMesh); gearCrestMesh = null;
        Release(gearCapeMesh); gearCapeMesh = null;
        Release(gearVisorMesh); gearVisorMesh = null;
        Release(gearBladeMesh); gearBladeMesh = null;
        Release(gearArmorMat); gearArmorMat = null;
        Release(gearGlowMat); gearGlowMat = null;
    }

    // ── Procedural 3D Armor & Weapon Meshes ──────────────────────────────────

    private static Mesh BuildCurvedHornMesh()
    {
        // Sweeping curved tapered horn pointing outward (+X) and curving aggressively up (+Y) & slightly forward (+Z)
        const int rings = 7;
        const int sides = 6;
        var verts = new List<Vector3>(rings * sides + 1);
        var tris = new List<int>();

        for (int r = 0; r < rings; r++)
        {
            float t = r / (float)rings;
            float radius = Mathf.Lerp(0.11f, 0.015f, t);
            Vector3 center = new Vector3(
                t * 0.42f,
                t * t * 0.46f,
                Mathf.Sin(t * Mathf.PI) * 0.14f);
            Vector3 tangent = new Vector3(0.42f, 2f * t * 0.46f, Mathf.Cos(t * Mathf.PI) * Mathf.PI * 0.14f).normalized;
            Vector3 up = Vector3.Cross(tangent, Vector3.forward);
            if (up.sqrMagnitude < 0.001f) up = Vector3.up;
            up.Normalize();
            Vector3 side = Vector3.Cross(up, tangent).normalized;

            for (int s = 0; s < sides; s++)
            {
                float a = s * Mathf.PI * 2f / sides;
                verts.Add(center + (up * Mathf.Cos(a) + side * Mathf.Sin(a)) * radius);
            }
        }
        int tipIdx = verts.Count;
        verts.Add(new Vector3(0.46f, 0.56f, 0.04f));

        for (int r = 0; r < rings - 1; r++)
        {
            for (int s = 0; s < sides; s++)
            {
                int nextS = (s + 1) % sides;
                int a = r * sides + s, b = r * sides + nextS;
                int c = (r + 1) * sides + s, d = (r + 1) * sides + nextS;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
        }
        int lastRing = (rings - 1) * sides;
        for (int s = 0; s < sides; s++)
        {
            int nextS = (s + 1) % sides;
            tris.Add(lastRing + s); tris.Add(tipIdx); tris.Add(lastRing + nextS);
        }

        var m = new Mesh { vertices = verts.ToArray(), triangles = tris.ToArray() };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildWarSpikeMesh()
    {
        // Sharp 4-sided armored war spike pointing along +Y
        var verts = new[]
        {
            new Vector3(-0.11f, 0f, -0.11f),
            new Vector3( 0.11f, 0f, -0.11f),
            new Vector3( 0.11f, 0f,  0.11f),
            new Vector3(-0.11f, 0f,  0.11f),
            new Vector3( 0f, 0.52f,  0.02f)
        };
        var tris = new[]
        {
            0, 4, 1,  1, 4, 2,  2, 4, 3,  3, 4, 0,
            0, 1, 2,  0, 2, 3
        };
        var m = new Mesh { vertices = verts, triangles = tris };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildPauldronMesh()
    {
        // Layered curved shoulder armor dome with flared aggressive ridge
        const int segs = 8;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        verts.Add(new Vector3(0f, 0.24f, 0f)); // crown apex
        for (int i = 0; i < segs; i++)
        {
            float a = i * Mathf.PI * 2f / segs;
            float rx = 0.26f, rz = 0.24f;
            verts.Add(new Vector3(Mathf.Cos(a) * rx, 0.08f, Mathf.Sin(a) * rz));
            verts.Add(new Vector3(Mathf.Cos(a) * (rx * 1.18f), -0.10f, Mathf.Sin(a) * (rz * 1.12f)));
        }
        for (int i = 0; i < segs; i++)
        {
            int next = (i + 1) % segs;
            int u0 = 1 + i * 2, l0 = 2 + i * 2;
            int u1 = 1 + next * 2, l1 = 2 + next * 2;
            tris.Add(0); tris.Add(u1); tris.Add(u0);
            tris.Add(u0); tris.Add(u1); tris.Add(l0);
            tris.Add(l0); tris.Add(u1); tris.Add(l1);
        }
        var m = new Mesh { vertices = verts.ToArray(), triangles = tris.ToArray() };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildHelmCrestMesh()
    {
        // Dramatic sweeping Spartan/Knight helmet war-plume curving front (+Z) over top (+Y) to back (-Z)
        const int steps = 7;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            float a = Mathf.Lerp(-0.75f, 1.35f, t);
            float z = -Mathf.Sin(a) * 0.28f;
            float y = Mathf.Cos(a) * 0.28f;
            float finH = Mathf.Lerp(0.14f, 0.26f, Mathf.Sin(t * Mathf.PI));
            float zOut = -Mathf.Sin(a) * (0.28f + finH);
            float yOut = Mathf.Cos(a) * (0.28f + finH);
            float w = 0.045f * (1f - t * 0.4f);
            verts.Add(new Vector3(-w, y, z));
            verts.Add(new Vector3( w, y, z));
            verts.Add(new Vector3( 0f, yOut, zOut));
        }
        for (int i = 0; i < steps; i++)
        {
            int b = i * 3, n = (i + 1) * 3;
            tris.Add(b); tris.Add(b + 2); tris.Add(n);
            tris.Add(n); tris.Add(b + 2); tris.Add(n + 2);
            tris.Add(b + 1); tris.Add(n + 1); tris.Add(b + 2);
            tris.Add(n + 1); tris.Add(n + 2); tris.Add(b + 2);
        }
        var m = new Mesh { vertices = verts.ToArray(), triangles = tris.ToArray() };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildJaggedCapeMesh()
    {
        // Flowing dramatic jagged battle-mantle hanging from shoulders down behind the back (-Z)
        var verts = new[]
        {
            new Vector3(-0.26f,  0.00f,  0.00f), // 0 top left
            new Vector3( 0.00f,  0.02f, -0.02f), // 1 top mid
            new Vector3( 0.26f,  0.00f,  0.00f), // 2 top right
            new Vector3(-0.34f, -0.34f, -0.14f), // 3 mid left
            new Vector3( 0.00f, -0.34f, -0.18f), // 4 mid center
            new Vector3( 0.34f, -0.34f, -0.14f), // 5 mid right
            new Vector3(-0.42f, -0.74f, -0.26f), // 6 bottom jagged left
            new Vector3(-0.18f, -0.60f, -0.24f), // 7 notch left
            new Vector3( 0.00f, -0.82f, -0.30f), // 8 bottom center point
            new Vector3( 0.18f, -0.60f, -0.24f), // 9 notch right
            new Vector3( 0.42f, -0.74f, -0.26f)  // 10 bottom jagged right
        };
        var tris = new[]
        {
            // Back side + front side (double-sided so it reads cleanly from all orbit angles!)
            0, 3, 1,  1, 3, 4,  1, 4, 2,  2, 4, 5,
            3, 6, 7,  3, 7, 4,  4, 7, 8,  4, 8, 9,  4, 9, 5,  5, 9, 10,
            0, 1, 3,  1, 4, 3,  1, 2, 4,  2, 5, 4,
            3, 7, 6,  3, 4, 7,  4, 8, 7,  4, 9, 8,  4, 5, 9,  5, 10, 9
        };
        var m = new Mesh { vertices = verts, triangles = tris };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildWarVisorMesh()
    {
        // Fierce angular V-shaped war-helm brow & cheek-guard visor wrapping the front (+Z) of the head!
        var verts = new[]
        {
            new Vector3(-0.32f,  0.10f,  0.04f), // 0 left temple
            new Vector3( 0.00f,  0.14f,  0.34f), // 1 center top brow
            new Vector3( 0.32f,  0.10f,  0.04f), // 2 right temple
            new Vector3(-0.34f, -0.06f,  0.08f), // 3 left cheek
            new Vector3( 0.00f, -0.10f,  0.38f), // 4 sharp nose-guard point
            new Vector3( 0.34f, -0.06f,  0.08f)  // 5 right cheek
        };
        var tris = new[]
        {
            0, 1, 3,  1, 4, 3,  1, 2, 4,  2, 5, 4,
            0, 3, 1,  1, 3, 4,  1, 4, 2,  2, 4, 5
        };
        var m = new Mesh { vertices = verts, triangles = tris };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildWeaponBladeAddonMesh()
    {
        // Aggressive broad jagged battle-blade / axe-head extension along +Y
        var verts = new[]
        {
            new Vector3( 0.00f,  0.00f, -0.04f),
            new Vector3( 0.00f,  0.00f,  0.04f),
            new Vector3(-0.16f,  0.22f,  0.00f),
            new Vector3( 0.16f,  0.22f,  0.00f),
            new Vector3(-0.22f,  0.50f,  0.00f),
            new Vector3( 0.22f,  0.50f,  0.00f),
            new Vector3( 0.00f,  0.76f,  0.00f)
        };
        var tris = new[]
        {
            0, 2, 1,  1, 2, 3,  0, 1, 3,
            2, 4, 3,  3, 4, 5,  4, 6, 5,
            2, 3, 4,  3, 5, 4,  4, 5, 6
        };
        var m = new Mesh { vertices = verts, triangles = tris };
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // ── Dynamic Soldier Rig War-Gear Builder ─────────────────────────────────

    /// <summary>
    /// Attaches sculpted 3D aggressive armor, war-helms, horns, crests, spiked pauldrons,
    /// battle-capes, glowing visor eyes, and upgraded weapon/shield attachments directly to the soldier's bones!
    /// </summary>
    private void BuildSoldierWarGear(
        Transform root,
        Transform modelRoot,
        WeaponMod mod,
        int tier,
        List<GameObject> outGearObjects,
        List<(Renderer renderer, int index)> outWeaponMats,
        List<(Renderer renderer, int index)> outTrimMats)
    {
        // Clear any previous war-gear cleanly before rebuilding for the new tier/mod
        for (int i = 0; i < outGearObjects.Count; i++)
        {
            if (outGearObjects[i]) Release(outGearObjects[i]);
        }
        outGearObjects.Clear();

        if (mod == WeaponMod.None || gearArmorMat == null || !modelRoot) return;

        int t = Mathf.Clamp(tier, 1, WeaponUpgradeSystem.MaxTier);
        WeaponUpgradeSystem.GetSkinAndAuraPalette(mod, out Color armorCol, out Color trimCol, out Color secCol);

        // Locate animated bones by exact FBX names (fallback safely to modelRoot if missing)
        Transform FindBone(string exact)
        {
            foreach (var tr in modelRoot.GetComponentsInChildren<Transform>(true))
                if (tr.name == exact) return tr;
            return null;
        }

        Transform headBone = FindBone("Head") ?? modelRoot;
        Transform chestBone = FindBone("Chest") ?? modelRoot;
        Transform armL = FindBone("ArmL") ?? chestBone;
        Transform armR = FindBone("ArmR") ?? chestBone;
        Transform weaponBone = FindBone("Weapon");
        Transform shieldBone = FindBone("Shield");
        Transform bowBone = FindBone("Bow");

        // Measure exact anatomical bounds from the live Idle-sampled FBX renderers in root-local space!
        float unitH = UnitTargetHeight(root.name);
        float tierScale = t == 1 ? 0.92f : (t == 2 ? 1.12f : 1.32f);
        Quaternion rootRot = root.rotation;
        Quaternion invRootRot = Quaternion.Inverse(rootRot);
        Vector3 rootPos = root.position;

        Vector3 ToWorld(Vector3 rootLocal) => rootPos + rootRot * rootLocal;
        Vector3 ToRootLocal(Vector3 world) => invRootRot * (world - rootPos);

        bool TryBoneBoundsLocal(Transform bone, out Vector3 center, out Vector3 size)
        {
            center = Vector3.zero;
            size = Vector3.zero;
            if (!bone) return false;
            var rs = bone.GetComponentsInChildren<Renderer>(false);
            bool any = false;
            Bounds b = default;
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] == null || rs[i].name.StartsWith("War") || rs[i].name.StartsWith("Glow")) continue;
                if (!any) { b = rs[i].bounds; any = true; }
                else b.Encapsulate(rs[i].bounds);
            }
            if (!any) return false;
            center = ToRootLocal(b.center);
            size = b.size;
            return true;
        }

        // Exact head, chest, shoulder, weapon, shield, bow landmarks!
        Vector3 headCenter = new Vector3(0f, unitH * 0.78f, 0f);
        float headRadius = unitH * 0.19f;
        if (TryBoneBoundsLocal(headBone, out var hc, out var hs))
        {
            headCenter = hc;
            headRadius = Mathf.Clamp(Mathf.Max(hs.x, hs.z) * 0.5f, unitH * 0.14f, unitH * 0.25f);
        }

        Vector3 shPosL = new Vector3(-unitH * 0.24f, unitH * 0.50f, 0f);
        if (TryBoneBoundsLocal(armL, out var alC, out var alS))
            shPosL = new Vector3(alC.x - alS.x * 0.15f, alC.y + alS.y * 0.28f, alC.z);

        Vector3 shPosR = new Vector3(unitH * 0.24f, unitH * 0.50f, 0f);
        if (TryBoneBoundsLocal(armR, out var arC, out var arS))
            shPosR = new Vector3(arC.x + arS.x * 0.15f, arC.y + arS.y * 0.28f, arC.z);

        Vector3 backPos = new Vector3(0f, unitH * 0.52f, -unitH * 0.15f);
        if (TryBoneBoundsLocal(chestBone, out var chC, out var chS))
            backPos = new Vector3(chC.x, chC.y + chS.y * 0.34f, chC.z - chS.z * 0.48f);

        GameObject SpawnPiece(
            string pieceName,
            Transform parentBone,
            Mesh mesh,
            Vector3 rootLocalPos,
            Vector3 rootLocalEuler,
            Vector3 worldScale,
            Color baseColor,
            Color emissionColor,
            bool isGlowMat = false)
        {
            if (!parentBone || !mesh) return null;
            var go = new GameObject(pieceName);
            go.layer = Layer;
            go.transform.position = ToWorld(rootLocalPos);
            go.transform.rotation = rootRot * Quaternion.Euler(rootLocalEuler);
            go.transform.localScale = worldScale;
            go.transform.SetParent(parentBone, worldPositionStays: true);

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = isGlowMat ? gearGlowMat : gearArmorMat;
            mr.shadowCastingMode = isGlowMat
                ? UnityEngine.Rendering.ShadowCastingMode.Off
                : UnityEngine.Rendering.ShadowCastingMode.On;

            var pb = new MaterialPropertyBlock();
            pb.SetColor("_BaseColor", baseColor);
            if (!isGlowMat) pb.SetColor("_EmissionColor", emissionColor);
            mr.SetPropertyBlock(pb);

            outGearObjects.Add(go);
            return go;
        }

        Color darkSteel = Color.Lerp(new Color(0.14f, 0.15f, 0.18f), armorCol, 0.65f);
        Color brightTrim = Color.Lerp(trimCol, secCol, t >= 3 ? 0.35f : 0.12f);
        Color armorEmit = trimCol * (t == 1 ? 0.14f : (t == 2 ? 0.36f : 0.72f));
        Color brightEmit = Color.Lerp(trimCol, secCol, 0.3f) * (t == 1 ? 0.50f : (t == 2 ? 1.00f : 1.70f));

        // ── 1. FIERCE WAR-HELM VISOR & GLOWING EYES (Snapped to exact Head bounds!) ──
        SpawnPiece("WarVisor", headBone, gearVisorMesh,
            headCenter + new Vector3(0f, headRadius * 0.14f, headRadius * 0.24f),
            new Vector3(-6f, 0f, 0f),
            Vector3.one * (headRadius * 2.55f * (0.94f + t * 0.08f)),
            darkSteel, armorEmit);

        // Glowing fierce warrior eyes blazing in elemental color at Stufe II & III!
        if (t >= 2)
        {
            float eyeSize = headRadius * (t >= 3 ? 0.34f : 0.26f);
            Color eyeGlow = Color.Lerp(trimCol, secCol, 0.5f);
            SpawnPiece("GlowEyeL", headBone, unitSphereMesh,
                headCenter + new Vector3(-headRadius * 0.42f, -headRadius * 0.05f, headRadius * 0.92f),
                Vector3.zero, new Vector3(eyeSize * 1.35f, eyeSize * 0.70f, eyeSize * 0.65f),
                eyeGlow, brightEmit, isGlowMat: true);
            SpawnPiece("GlowEyeR", headBone, unitSphereMesh,
                headCenter + new Vector3( headRadius * 0.42f, -headRadius * 0.05f, headRadius * 0.92f),
                Vector3.zero, new Vector3(eyeSize * 1.35f, eyeSize * 0.70f, eyeSize * 0.65f),
                eyeGlow, brightEmit, isGlowMat: true);
        }

        // ── 2. AGGRESSIVE SHOULDER PAULDRONS + SHOULDER SPIKES (ArmL & ArmR) ──
        float pScale = unitH * 0.42f * tierScale;
        SpawnPiece("PauldronL", armL, gearPauldronMesh,
            shPosL, new Vector3(0f, 0f, 18f),
            new Vector3(pScale, pScale * 0.85f, pScale),
            darkSteel, armorEmit);
        SpawnPiece("PauldronR", armR, gearPauldronMesh,
            shPosR, new Vector3(0f, 0f, -18f),
            new Vector3(pScale, pScale * 0.85f, pScale),
            darkSteel, armorEmit);

        float spScale = unitH * (t == 1 ? 0.22f : (t == 2 ? 0.36f : 0.50f));
        SpawnPiece("ShoulderSpikeL", armL, gearSpikeMesh,
            shPosL + new Vector3(-unitH * 0.04f, unitH * 0.04f, 0f), new Vector3(0f, 0f, 38f),
            Vector3.one * spScale, brightTrim, brightEmit);
        SpawnPiece("ShoulderSpikeR", armR, gearSpikeMesh,
            shPosR + new Vector3( unitH * 0.04f, unitH * 0.04f, 0f), new Vector3(0f, 0f, -38f),
            Vector3.one * spScale, brightTrim, brightEmit);

        if (t >= 3)
        {
            SpawnPiece("ShoulderSpikeL2", armL, gearSpikeMesh,
                shPosL + new Vector3(-unitH * 0.02f, unitH * 0.07f, -unitH * 0.05f), new Vector3(-28f, 0f, 22f),
                Vector3.one * (spScale * 0.85f), secCol, brightEmit);
            SpawnPiece("ShoulderSpikeR2", armR, gearSpikeMesh,
                shPosR + new Vector3( unitH * 0.02f, unitH * 0.07f, -unitH * 0.05f), new Vector3(-28f, 0f, -22f),
                Vector3.one * (spScale * 0.85f), secCol, brightEmit);
        }

        // ── 3. HELM WAR-HORNS OR IMPERIAL CREST (Snapped to exact Head top!) ──
        bool usesWarHorns =
            mod == WeaponMod.Sword_Flame || mod == WeaponMod.Sword_Bleed ||
            mod == WeaponMod.Shield_Thorns || mod == WeaponMod.Shield_Ember ||
            mod == WeaponMod.Bow_Fire || mod == WeaponMod.Spear_Venom;

        bool usesCrest =
            mod == WeaponMod.Spear_Phalanx || mod == WeaponMod.Spear_Halberd ||
            mod == WeaponMod.Shield_Fortress || mod == WeaponMod.Sword_Storm ||
            mod == WeaponMod.Bow_Frost || mod == WeaponMod.Bow_Poison;

        if (usesWarHorns && t >= 1)
        {
            float hornScale = headRadius * (t == 1 ? 1.55f : (t == 2 ? 2.40f : 3.25f));
            Color hCol = t >= 3 ? brightTrim : Color.Lerp(darkSteel, brightTrim, 0.55f);
            SpawnPiece("WarHornL", headBone, gearHornMesh,
                headCenter + new Vector3(-headRadius * 0.72f, headRadius * 0.50f, headRadius * 0.12f),
                new Vector3(12f, 180f, -10f),
                Vector3.one * hornScale, hCol, t >= 2 ? brightEmit : armorEmit);
            SpawnPiece("WarHornR", headBone, gearHornMesh,
                headCenter + new Vector3( headRadius * 0.72f, headRadius * 0.50f, headRadius * 0.12f),
                new Vector3(12f, 0f, 10f),
                Vector3.one * hornScale, hCol, t >= 2 ? brightEmit : armorEmit);
        }
        if (usesCrest && t >= 1)
        {
            float crestScale = headRadius * (t == 1 ? 2.65f : (t == 2 ? 3.70f : 4.65f));
            SpawnPiece("HelmCrest", headBone, gearCrestMesh,
                headCenter + new Vector3(0f, headRadius * 0.32f, 0f),
                Vector3.zero,
                Vector3.one * crestScale, brightTrim, t >= 2 ? brightEmit : armorEmit);

            if (t >= 3)
            {
                float wingScale = headRadius * 2.35f;
                SpawnPiece("WingHornL", headBone, gearHornMesh,
                    headCenter + new Vector3(-headRadius * 0.74f, headRadius * 0.36f, -headRadius * 0.08f),
                    new Vector3(-24f, 160f, -15f),
                    Vector3.one * wingScale, secCol, brightEmit);
                SpawnPiece("WingHornR", headBone, gearHornMesh,
                    headCenter + new Vector3( headRadius * 0.74f, headRadius * 0.36f, -headRadius * 0.08f),
                    new Vector3(-24f, 20f, 15f),
                    Vector3.one * wingScale, secCol, brightEmit);
            }
        }

        // ── 4. JAGGED BATTLE-CAPE / WAR-MANTLE (Stufe II & III!) ──
        if (t >= 2)
        {
            float capeScale = unitH * (t >= 3 ? 0.72f : 0.56f);
            SpawnPiece("WarCape", chestBone, gearCapeMesh,
                backPos, new Vector3(8f, 0f, 0f),
                Vector3.one * capeScale,
                Color.Lerp(armorCol, trimCol, t >= 3 ? 0.30f : 0.15f),
                armorEmit);
        }

        // ── 5. PATH-SPECIFIC AGGRESSIVE WEAPON & SHIELD UPGRADES (Snapped to exact Weapon/Shield/Bow bounds!) ──
        if (mod == WeaponMod.Shield_Thorns || mod == WeaponMod.Shield_Fortress || mod == WeaponMod.Shield_Ember)
        {
            Transform shTarget = shieldBone ?? armL;
            if (shTarget != null)
            {
                Vector3 shCenter = TryBoneBoundsLocal(shieldBone, out var sc, out var ssBounds)
                    ? sc + new Vector3(0f, 0f, ssBounds.z * 0.42f)
                    : new Vector3(-unitH * 0.24f, unitH * 0.36f, unitH * 0.26f);

                if (mod == WeaponMod.Shield_Thorns)
                {
                    int spikeCount = t == 1 ? 3 : (t == 2 ? 5 : 6);
                    float ss = unitH * (0.20f + t * 0.06f);
                    for (int k = 0; k < spikeCount; k++)
                    {
                        float a = k * Mathf.PI * 2f / spikeCount;
                        float rad = k == 0 ? 0f : unitH * 0.11f;
                        Vector3 p = shCenter + new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, unitH * 0.03f);
                        SpawnPiece("ShieldSpike_" + k, shTarget, gearSpikeMesh, p, new Vector3(90f, 0f, 0f),
                            Vector3.one * ss, brightTrim, brightEmit);
                    }
                }
                else if (mod == WeaponMod.Shield_Fortress)
                {
                    SpawnPiece("FortressPlate", shTarget, gearBladeMesh,
                        shCenter + new Vector3(0f, -unitH * 0.14f, unitH * 0.02f),
                        Vector3.zero,
                        new Vector3(unitH * (0.78f + t * 0.14f), unitH * (0.55f + t * 0.10f), unitH * 0.42f),
                        darkSteel, armorEmit);
                    SpawnPiece("FortressCore", shTarget, gearSpikeMesh,
                        shCenter + new Vector3(0f, 0f, unitH * 0.05f),
                        new Vector3(90f, 0f, 0f),
                        Vector3.one * (unitH * (0.18f + t * 0.05f)),
                        brightTrim, brightEmit);
                }
                else if (mod == WeaponMod.Shield_Ember)
                {
                    SpawnPiece("EmberCore", shTarget, unitSphereMesh,
                        shCenter + new Vector3(0f, 0f, unitH * 0.03f),
                        Vector3.zero,
                        Vector3.one * (unitH * (0.14f + t * 0.045f)),
                        brightTrim, brightEmit, isGlowMat: true);
                    for (int k = 0; k < 4; k++)
                    {
                        float a = k * 90f;
                        SpawnPiece("EmberSpike_" + k, shTarget, gearSpikeMesh,
                            shCenter, new Vector3(0f, 0f, a),
                            Vector3.one * (unitH * (0.18f + t * 0.05f)),
                            brightTrim, brightEmit);
                    }
                }
            }
        }
        else if (mod == WeaponMod.Bow_Fire || mod == WeaponMod.Bow_Poison || mod == WeaponMod.Bow_Frost)
        {
            Transform bowTarget = bowBone ?? weaponBone ?? armL;
            if (bowTarget != null)
            {
                Vector3 bowPos = TryBoneBoundsLocal(bowBone ?? weaponBone, out var bc, out var bs)
                    ? bc
                    : new Vector3(-unitH * 0.18f, unitH * 0.42f, unitH * 0.24f);
                float halfBowH = TryBoneBoundsLocal(bowBone ?? weaponBone, out _, out var bs2)
                    ? Mathf.Clamp(bs2.y * 0.44f, unitH * 0.14f, unitH * 0.28f)
                    : unitH * 0.20f;
                float tipSc = unitH * (0.15f + t * 0.04f);
                SpawnPiece("BowTipTop", bowTarget, gearSpikeMesh,
                    bowPos + new Vector3(0f, halfBowH, 0f),
                    new Vector3(-18f, 0f, 0f),
                    Vector3.one * tipSc, brightTrim, brightEmit);
                SpawnPiece("BowTipBot", bowTarget, gearSpikeMesh,
                    bowPos + new Vector3(0f, -halfBowH, 0f),
                    new Vector3(198f, 0f, 0f),
                    Vector3.one * tipSc, brightTrim, brightEmit);
                SpawnPiece("BowElemCore", bowTarget, unitSphereMesh,
                    bowPos + new Vector3(0f, 0f, unitH * 0.05f),
                    Vector3.zero,
                    Vector3.one * (unitH * (0.09f + t * 0.03f)),
                    brightTrim, brightEmit, isGlowMat: true);
            }
        }
        else
        {
            Transform wTarget = weaponBone ?? armR;
            if (wTarget != null)
            {
                Vector3 wPos = TryBoneBoundsLocal(weaponBone, out var wc, out var ws)
                    ? wc + new Vector3(0f, ws.y * 0.18f, 0f)
                    : new Vector3(unitH * 0.24f, unitH * 0.44f, unitH * 0.22f);
                float bladeSc = unitH * (0.36f + t * 0.11f);
                Vector3 bladeScale = mod == WeaponMod.Spear_Halberd
                    ? new Vector3(bladeSc * 1.48f, bladeSc * 1.18f, bladeSc)
                    : (mod == WeaponMod.Spear_Phalanx
                        ? new Vector3(bladeSc * 0.65f, bladeSc * 1.85f, bladeSc * 0.65f)
                        : new Vector3(bladeSc * 0.94f, bladeSc * 1.28f, bladeSc * 0.85f));
                SpawnPiece("UpgradedBlade", wTarget, gearBladeMesh,
                    wPos, new Vector3(24f, 0f, -12f),
                    bladeScale, brightTrim, brightEmit);

                if (t >= 2)
                {
                    SpawnPiece("WeaponRuneCore", wTarget, unitSphereMesh,
                        wPos + new Vector3(0f, unitH * 0.08f, unitH * 0.04f),
                        Vector3.zero,
                        Vector3.one * (unitH * (0.08f + t * 0.025f)),
                        secCol, brightEmit, isGlowMat: true);
                }
            }
        }
    }
}
