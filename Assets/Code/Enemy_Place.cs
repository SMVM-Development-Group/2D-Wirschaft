using UnityEngine;

/// <summary>
/// Legacy debug soldier spawner preserved for GameScene.unity serialized prefab references.
/// Hotkeys 1-4 disabled so they no longer conflict with RTS Control Groups in SelectionManager.
/// </summary>
public class Enemy_Place : MonoBehaviour
{
    [Header("Soldier Prefabs (Preserved Scene Bindings)")]
    public GameObject spearSoldierPrefab;
    public GameObject shieldSoldierPrefab;
    public GameObject swordSoldierPrefab;
    public GameObject bowSoldierPrefab;

    [Header("Settings")]
    public Team placementTeam = Team.Player;
}
