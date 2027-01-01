using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Photon.Pun;
using UnityEngine;

// Versioned, local-only snapshots. Never write an online match or apply a save to one.
internal static class LocalSave
{
    const int Version = 1;
    const int MaxBytes = 32 * 1024 * 1024;
    internal static Snapshot Pending;
    internal static bool Ready;
    // Starting GameScene directly in the Unity editor also creates a local solo match.
    internal static bool IsLocalSession => PhotonNetwork.OfflineMode ||
        (!PhotonNetwork.InRoom && !PhotonNetwork.IsConnected);
    internal static bool Available => IsLocalSession && Ready && !Voyage.Loading;
    [Serializable] internal class Amount { public string id; public int value; }
    [Serializable] internal class BuildingState {
        public string name; public int id, owner, originalOwner, width, height, rotation, hp, level, schedule;
        public Vector2 pos, dock; public float construction, production, growth, recruitTimer; public bool main, finished, paused, builder, sailed, autoRecruit;
        public List<Amount> stock = new(); public List<BuildingInstance.QueuedRecruitOrder> queue = new(); public BuildingInstance.QueuedRecruitOrder activeRecruit; public bool recruiting;
        public int crew; public bool exploring, moving; public Vector2 destination; public List<Cargo> cargo = new();
    }
    [Serializable] internal class Cargo { public int kind, amount, unit, type, material; public string resource; }
    [Serializable] internal class Person { public int id, owner, role, material, mod, tier, stance; public Vector2 pos; public float hp, mood, shield; public bool patrol, embarked; public Vector2 a,b; }
    [Serializable] internal class PierState { public Vector2Int pos; public int owner,hp; }
    [Serializable] internal class AIState { public int actor, population, tier, seq, raids; public float build,recruit,raid; public List<Amount> stock = new(); public int spear,shield,sword,bow; }
    [Serializable] internal class TreasureState { public int id,kind; public Vector2 pos; public float phase; }
    [Serializable] internal class Snapshot {
        public int questStage, treasureCount, treasureSequence, eventCycle, eventBuff, eventDilemma;
        public bool questCollapsed, treasureSpawned, eventPending; public float treasureTimer, eventTimer, eventRemaining;
        public string eventTitle,eventLabel; public Color eventColor;
        public List<TreasureState> treasures=new();
        public int version, seed, day, aiCount; public string timestamp, size, assignments, abundance; public float hour, speed, dayLength; public int gold, timber, workers, villagers; public bool debug;
        public List<Amount> resources = new(), forge = new(); public List<BuildingState> buildings = new(); public List<Person> people = new(), soldiers = new(); public List<PierState> piers = new(); public List<Vector2> removed = new(); public List<Vector2Int> explored = new(); public List<AIState> ais = new();
    }
#if UNITY_EDITOR
    // Only the batch smoke test supplies this isolated folder; never touch player saves.
    internal static string EditorTestFolder;
#endif
    static string Folder {
        get {
#if UNITY_EDITOR
            if (Application.isBatchMode && !string.IsNullOrEmpty(EditorTestFolder)) return EditorTestFolder;
#endif
            return Path.Combine(Application.persistentDataPath, "LocalSaves");
        }
    }
    static string Slot(bool auto) => Path.Combine(Folder, auto ? "autosave.iow" : "manual.iow");
    static string Transfer => Path.Combine(Folder, "IslesOfWealth.iow");
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] static extern void IOW_SaveSync();
    [DllImport("__Internal")] static extern void IOW_SaveExport(string path);
    [DllImport("__Internal")] static extern void IOW_SaveImport(string path);
    [DllImport("__Internal")] static extern int IOW_SaveImportStatus();
    [DllImport("__Internal")] static extern int IOW_SaveSyncStatus();
#endif
    static void Sync() {
#if UNITY_WEBGL && !UNITY_EDITOR
        IOW_SaveSync();
#endif
    }
    internal static string SyncStatus {
        get {
#if UNITY_WEBGL && !UNITY_EDITOR
            int result = IOW_SaveSyncStatus(); return result == -1 ? "Browser-Speicherfehler" : result == 0 ? "Speichern ..." : "Lokal gespeichert";
#else
            return "Lokal gespeichert";
#endif
        }
    }
    internal static List<Amount> Amounts(Dictionary<string,int> data) { var result = new List<Amount>(); foreach (var kv in data) result.Add(new Amount {id=kv.Key,value=kv.Value}); return result; }
    static T Setting<T>(string key,T fallback) { var props=PhotonNetwork.CurrentRoom?.CustomProperties; return props!=null && props.TryGetValue(key,out object raw) && raw!=null ? (T)Convert.ChangeType(raw,typeof(T)) : fallback; }
    internal static string Save(bool auto) {
        if (!Available || GameManager.Instance == null || GameManager.Instance.IsMatchEnded) return "Speichern gerade nicht möglich.";
        try {
            var s = new Snapshot {version=Version, timestamp=DateTime.UtcNow.ToString("o"), seed=IslandManager.Instance.VisualSeed, size=Setting(LobbySettingsKeys.WorldSize,"Standard"), assignments=Setting(LobbySettingsKeys.IslandAssignments,"1:0,99:1"), aiCount=Setting(LobbySettingsKeys.AICount,1), speed=Setting(LobbySettingsKeys.GameSpeed,1f), dayLength=Setting(LobbySettingsKeys.DayLength,90f), gold=Setting(LobbySettingsKeys.StartGold,500), timber=Setting(LobbySettingsKeys.StartTimber,100), workers=VillagerManager.GetStartingPopulation().workers, villagers=VillagerManager.GetStartingPopulation().villagers, abundance=Setting(LobbySettingsKeys.ResourceAbundance,"Normal"), debug=Setting(LobbySettingsKeys.DebugMode,false), day=DayNightManager.Instance.currentDay,hour=DayNightManager.Instance.currentHour};
            ImperialQuestTracker.Instance?.CaptureLocalState(s); OceanTreasureSystem.Instance?.CaptureLocalState(s); WorldEventSystem.Instance?.CaptureLocalState(s);
            s.resources=Player_UI.Instance.CaptureLocalResources(); s.forge=WeaponUpgradeSystem.CaptureLocalForge();
            s.explored=FogProjector.CaptureLocalExploration(); foreach(var p in IslandManager.GetRemovedResourceNodes()) if(IslandManager.GetResourceType(p)==ResourceType.None) s.removed.Add(p);
            foreach(var b in BuildingInstance.AllBuildings) {
                if (!b || b.currentHP<=0 || !b.data) continue;
                var bs = new BuildingState {name=b.data.buildingName,id=b.netId,owner=b.ownerActorNumber,originalOwner=b.netId/100000, pos=b.transform.position,width=b.FootprintWidth,height=b.FootprintHeight,rotation=Mathf.RoundToInt(b.transform.eulerAngles.z),hp=b.currentHP,level=b.houseLevel,main=b.isPreBuiltLodging,finished=b.IsConstructed(),construction=b.ConstructionProgress};
                b.CaptureLocalState(bs); var wh=b.GetComponent<Warehouse>(); if(wh) bs.stock=Amounts(wh.GetAllResources());
                var sh=b.GetComponent<Ship>(); if(sh) {bs.dock=sh.spawnOrigin; bs.sailed=sh.HasLeftDock; bs.crew=sh.assignedCrew ? sh.assignedCrew.netId : 0; bs.exploring=sh.IsExploring; bs.moving=sh.IsMoving(); bs.destination=sh.GetTargetPosition(); foreach(var slot in sh.slots) bs.cargo.Add(new Cargo {kind=(int)slot.content,amount=slot.amount,resource=slot.resourceId,unit=slot.villager ? slot.villager.netId : slot.loadedSoldierRef ? slot.loadedSoldierRef.netId : 0,type=(int)slot.soldierType,material=(int)slot.weaponMaterial}); }
                s.buildings.Add(bs);
            }
            foreach(var p in BuildingManager.GetStegPositions()) {var pier=BuildingManager.PierAt(p); if(pier && pier.HP>0) s.piers.Add(new PierState {pos=p,owner=pier.OwnerActor,hp=pier.HP});}
            foreach(var v in VillagerManager.Instance.ActiveVillagers) if(v && v.Health>0) s.people.Add(new Person {id=v.netId,owner=v.ownerActorNumber,role=(int)v.role,pos=v.transform.position,hp=v.Health,mood=v.mood});
            foreach(var u in UnityEngine.Object.FindObjectsByType<Soldier>(FindObjectsInactive.Include)) if(u && !u.IsDead && u.currentHealth>0) s.soldiers.Add(new Person {id=u.netId,owner=u.ownerActorNumber,role=(int)u.soldierType,material=(int)u.weaponMaterial,mod=(int)u.weaponMod,tier=u.weaponModTier,stance=(int)u.stance,pos=u.transform.position,hp=u.currentHealth,shield=u.currentShield,patrol=u.HasPatrolOrder,embarked=u.isEmbarked,a=u.PatrolPointA,b=u.PatrolPointB});
            foreach(var ai in IslandWarlordAI.AllWarlords) if(ai) s.ais.Add(ai.CaptureLocalState());
            Write(Slot(auto),s); return SyncStatus;
        } catch(Exception e) {Debug.LogException(e);return "Speichern fehlgeschlagen.";}
    }
    static void Write(string path, Snapshot s) { Directory.CreateDirectory(Folder); string tmp=path+".tmp"; File.WriteAllText(tmp,JsonUtility.ToJson(s)); if(new FileInfo(tmp).Length>MaxBytes) {File.Delete(tmp);throw new IOException("Save too large");} if(File.Exists(path)) {if(Read(path)!=null)File.Copy(path,path+".bak",true); File.Delete(path);} File.Move(tmp,path); Sync(); }
    static Snapshot Read(string path) {
        try { if(!File.Exists(path) || new FileInfo(path).Length>MaxBytes) return null; var s=JsonUtility.FromJson<Snapshot>(File.ReadAllText(path));
            if(s==null || s.version!=Version || s.seed<=0 || s.buildings==null || s.people==null || s.soldiers==null || s.resources==null || s.piers==null || s.explored==null || s.removed==null || s.ais==null || s.forge==null || s.aiCount<0 || s.aiCount>3 || s.day<1 || (s.size!="Standard" && s.size!="Kompakt" && s.size!="Gross")) return null;
            var ids=new HashSet<int>(); foreach(var b in s.buildings) if(b==null || b.id<=0 || !ids.Add(b.id) || string.IsNullOrEmpty(b.name) || b.hp<=0 || b.width<1 || b.width>64 || b.height<1 || b.height>64 || b.cargo==null || b.stock==null || b.queue==null) return null;
            foreach(var p in s.people) if(p==null || p.id<=0 || !ids.Add(p.id) || p.role<0 || p.role>1 || p.hp<=0) return null;
            foreach(var p in s.soldiers) if(p==null || p.id<=0 || !ids.Add(p.id) || p.role<0 || p.role>3 || p.material<0 || p.material>3 || p.hp<=0) return null;
            return s;
        } catch(Exception e) {Debug.LogWarning(e.Message);return null;}
    }
    internal static Snapshot Load(bool auto) => Read(Slot(auto)) ?? Read(Slot(auto)+".bak");
    internal static bool HasSave(bool auto) => File.Exists(Slot(auto)) || File.Exists(Slot(auto)+".bak");
    internal static string Describe(bool auto) {var s=Load(auto); if(s==null)return "Leer / nicht lesbar"; return "Tag "+s.day+" · "+(DateTime.TryParse(s.timestamp,out var dt)?dt.ToLocalTime().ToString("dd.MM. HH:mm"):"");}
    internal static string Export(bool auto) {try {var s=Load(auto);if(s==null)return "Kein Spielstand.";Write(Transfer,s);
#if UNITY_WEBGL && !UNITY_EDITOR
        IOW_SaveExport(Transfer);return "Export gestartet.";
#else
        return "Export: "+Transfer;
#endif
    }catch(Exception e){Debug.LogException(e);return "Export fehlgeschlagen.";}}
    internal static string BeginImport() {try {Directory.CreateDirectory(Folder);
#if UNITY_WEBGL && !UNITY_EDITOR
        IOW_SaveImport(Transfer+".incoming");return "Datei auswählen ...";
#else
        return ImportFile(Transfer);
#endif
    }catch(Exception e){Debug.LogException(e);return "Import fehlgeschlagen.";}}
    internal static string PollImport() {
#if UNITY_WEBGL && !UNITY_EDITOR
        int status=IOW_SaveImportStatus(); if(status==1)return ImportFile(Transfer+".incoming"); if(status==-1)return "Import fehlgeschlagen oder abgebrochen.";
#endif
        return null;
    }
    static string ImportFile(string path) {var s=Read(path);if(s==null)return "Keine gültige .iow-Datei. Am PC: "+Transfer;try{Write(Slot(false),s);return "Spielstand importiert.";}catch(Exception e){Debug.LogException(e);return "Import fehlgeschlagen.";}}
    internal static void ApplySettings(ExitGames.Client.Photon.Hashtable p,Snapshot s) {p[LobbySettingsKeys.MapSeed]=s.seed;p[LobbySettingsKeys.WorldSize]=s.size;p[LobbySettingsKeys.IslandAssignments]=s.assignments;p[LobbySettingsKeys.AICount]=s.aiCount;p[LobbySettingsKeys.GameSpeed]=s.speed;p[LobbySettingsKeys.DayLength]=s.dayLength;p[LobbySettingsKeys.StartGold]=s.gold;p[LobbySettingsKeys.StartTimber]=s.timber;p[LobbySettingsKeys.StartWorkers]=s.workers;p[LobbySettingsKeys.StartVillagers]=s.villagers;p[LobbySettingsKeys.ResourceAbundance]=s.abundance;p[LobbySettingsKeys.DebugMode]=s.debug;}
    internal static void Spawn(Snapshot s,GameManager gm) {
        foreach(var p in s.removed) IslandManager.RemoveResourceNodeAt(p,false);
        foreach(var p in s.piers) BuildingManager.Instance.PlaceStegAt(p.pos,p.owner==NetEvents.LocalActorNumber,true,p.owner,p.hp);
        foreach(var v in s.people) {var person=VillagerManager.Instance.SpawnVillagerAt(v.pos,(Villager.Role)v.role,v.owner==NetEvents.LocalActorNumber,v.owner,v.id);person.RestoreLocalHealth(v.hp,v.mood);NetEvents.ReserveLocalId(v.id);}
        foreach(var b in s.buildings) {
            BuildingInstance instance;
            if(b.main) {instance=BuildingManager.Instance.SpawnMainWarehouse(b.pos,b.originalOwner==NetEvents.LocalActorNumber,b.originalOwner);if(instance.ownerActorNumber!=b.owner)instance.RestoreLocalOwner(b.owner);}
            else {var data=BuildingManager.Instance.GetBuildingDataByName(b.name);if(!data)throw new InvalidDataException("Unknown building: "+b.name);instance=BuildingManager.Instance.SpawnBuilding(data,b.pos,b.owner==NetEvents.LocalActorNumber,b.rotation,b.width,b.height,b.owner,b.id,b.finished);}
            if(!instance)throw new InvalidDataException("Building spawn failed: "+b.name);
            instance.RestoreLocalState(b);NetEvents.ReserveLocalId(b.id);var wh=instance.GetComponent<Warehouse>(); if(wh)foreach(var a in b.stock)wh.SetResource(a.id,a.value);
            var ship=instance.GetComponent<Ship>(); if(ship){ship.spawnOrigin=Vector2Int.RoundToInt(b.dock);if(b.sailed){BuildingManager.UnregisterOccupancy(instance.transform.position,instance.FootprintWidth,instance.FootprintHeight);ship.HasLeftDock=true;} ship.isLocalAI=IslandWarlordAI.IsWarlordActor(b.owner);}
        }
        foreach(var v in s.soldiers){var u=gm.SpawnSoldierFromNetwork(v.id,(SoldierType)v.role,(WeaponMaterial)v.material,v.owner,v.pos,(WeaponMod)v.mod,v.tier);u.SetHealthDirect(v.hp);u.currentShield=v.shield;u.SetStance((SoldierStance)v.stance);u.isLocalAI=IslandWarlordAI.IsWarlordActor(v.owner);if(v.embarked)u.SetEmbarkedVisual(true);NetEvents.ReserveLocalId(v.id);}
        // A sailed hull can overlap a pier or another building; restore their occupancy after releasing hull footprints.
        foreach(var b in s.buildings) if(!b.sailed)BuildingManager.RegisterOccupancy(b.pos,b.width,b.height);
        foreach(var p in s.piers)BuildingManager.RegisterOccupancy(p.pos,1,1);
        foreach(var p in s.explored)FogProjector.RegisterSingleCell(p);
        WeaponUpgradeSystem.RestoreLocalForge(s.forge);
    }
    internal static void Finish(Snapshot s) {
        foreach(var b in s.buildings) {var instance=BuildingInstance.FindByNetId(b.id);if(!instance)continue;var sh=instance.GetComponent<Ship>();if(!sh)continue;
            if(sh.assignedCrew && sh.assignedCrew.netId!=b.crew)sh.RestoreLocalCrew(null); if(b.crew!=0)sh.RestoreLocalCrew(VillagerManager.Instance.FindByNetId(b.crew));
            for(int i=0;i<Math.Min(sh.slots.Count,b.cargo.Count);i++){var slot=sh.slots[i];var saved=b.cargo[i];slot.content=(ShipSlot.SlotContent)saved.kind;slot.amount=saved.amount;slot.resourceId=saved.resource;slot.soldierType=(SoldierType)saved.type;slot.weaponMaterial=(WeaponMaterial)saved.material;if(slot.content==ShipSlot.SlotContent.Builder){slot.villager=VillagerManager.Instance.FindByNetId(saved.unit);if(slot.villager){slot.villager.AssignToShip(sh);slot.villager.gameObject.SetActive(false);}else slot.Clear();}else if(slot.content==ShipSlot.SlotContent.Soldier){slot.loadedSoldierRef=Soldier.FindByNetId(saved.unit);if(slot.loadedSoldierRef)slot.loadedSoldierRef.gameObject.SetActive(false);else slot.Clear();}}
            if(b.exploring && sh.isLocal)sh.ToggleExploration();else if(b.moving && (sh.isLocal||sh.isLocalAI))sh.MoveTo(b.destination);
        }
        foreach(var p in s.soldiers)if(p.patrol && !p.embarked){var u=Soldier.FindByNetId(p.id);if(u && u.gameObject.activeSelf)u.IssueObserveOrder(p.a,p.b);}
        IslandWarlordAI.RestoreLocalBrains(s.aiCount,s.ais);DayNightManager.Instance.RestoreLocalClock(s.day,s.hour);
        ImperialQuestTracker.Instance?.RestoreLocalState(s); OceanTreasureSystem.Instance?.RestoreLocalState(s); WorldEventSystem.Instance?.RestoreLocalState(s);
        foreach(var a in s.resources)Player_UI.Instance.SetResource(a.id,a.value);
    }
}
