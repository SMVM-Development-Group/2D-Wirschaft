using UnityEngine;
using System.Collections.Generic;

public sealed partial class IslesView
{
    static readonly string[] ids={"Kleines_Haus","Grosses_Haus","Lagerhaus","Hauptlager","Holzhuette","Farm","Viehhof","Wuestenfruchtfarm","Steinwerk","Eisenmine","Goldmine","Kaserne","Turm","Steg","SmallShip","MediumShip","LargeShip"};
    static string Model(BuildingData data){
        var sprite=SettlementArt.For(data);
        if(sprite)for(int i=0;i<ids.Length;i++)if(sprite==SettlementArt.Get((SettlementArt.Tile)i))return ids[i];
        return null;
    }
    static readonly string[] deposits={"Laubbaum","Steinhaufen","Felsen_Eisen","Felsen_Gold","Kuehe","Obstbaum","Weizenfeld"};

    readonly Dictionary<Transform,Proxy> previews=new();
    readonly List<Transform> expired=new();
    float darkness;
    void SyncPreviews(){
        var pm=PlacementManager.Instance;
        var ghost=pm&&pm.CurrentBuilding?pm.Preview:null;
        expired.Clear();
        foreach(var pair in previews){
            if(!pair.Key||!pm||(pair.Value.id=="Steg"?!pm.CurrentBuilding||pm.CurrentBuilding.placementRule!=PlacementRule.Pier:
                !ghost||pair.Key!=ghost.transform))expired.Add(pair.Key);
            else if(!pair.Key.gameObject.activeInHierarchy)pair.Value.root.SetActive(false);
        }
        foreach(var key in expired){previews[key].Dispose();previews.Remove(key);}
        if(!pm||!pm.CurrentBuilding)return;
        void Draw(GameObject obj,string id,int w,int d){
            if(!obj||!obj.activeInHierarchy||id==null)return;
            var key=obj.transform;
            if(!previews.TryGetValue(key,out var proxy)||proxy.id!=id||proxy.w!=w||proxy.d!=d){
                proxy?.Dispose();
                var asset=Resources.Load<GameObject>(Folder+id);
                if(!asset)return;
                previews[key]=proxy=new Proxy(this,asset,key,id,w,d,null,null);
            }
            proxy.Tick(this);
        }
        if(pm.CurrentBuilding.placementRule==PlacementRule.Pier){
            foreach(var pier in pm.PierPreviews)Draw(pier,"Steg",1,1);
        }else if(ghost)Draw(ghost,Model(pm.CurrentBuilding),pm.PreviewWidth,pm.PreviewDepth);
    }

    void Refresh(Vector2 center,IslandManager im,float night){
        darkness=night;
        seen.Clear();lights.Clear();
        bool Near(Vector2 p)=>Mathf.Abs(center.x-p.x)<reach&&Mathf.Abs(center.y-p.y)<reach;
        void Show(Component owner,string id,int w=1,int d=1,UnitSpriteAnimation unit=null,BuildingInstance site=null){
            if(!owner||id==null||!Near(owner.transform.position)||!seen.Add(owner))return;
            if(proxies.TryGetValue(owner,out var old)){
                if(old.id==id&&ReferenceEquals(old.site,site)&&old.w==w&&old.d==d&&old.SameAnimation(unit))return;
                old.Dispose();proxies.Remove(owner);
            }
            var asset=Resources.Load<GameObject>(Folder+id);
            if(asset)proxies[owner]=new Proxy(this,asset,owner,id,w,d,unit,site);
        }
        foreach(var b in BuildingInstance.AllBuildings){
            if(!b||!b.data||!Near(b.transform.position)||(!b.isLocal&&!FogProjector.IsVisible(b.transform.position)))continue;
            Show(b,Model(b.data),b.FootprintWidth,b.FootprintHeight);
            if(b.IsConstructed()&&!b.data.shipData&&night>.05f&&b.data.placementRule!=PlacementRule.Pier){
                var front=Quaternion.Euler(0,-b.transform.eulerAngles.z,0)*Vector3.back;
                float depth=Mathf.Abs(front.x)>.5f?b.FootprintWidth:b.FootprintHeight;
                lights.Add(XYZ(b.transform.position,Height(b.transform.position)+.72f)+front*(depth*.5f+.09f));
            }
        }
        nextWheat.Clear();
        foreach(var node in im.Nodes){
            if(node.type==ResourceType.Wheat){
                if(node.sr&&node.sr.enabled&&!BuildingManager.IsOccupied(node.pos)){
                    var cell=Vector2Int.RoundToInt(node.pos);
                    if((cell-origin).x>=0&&(cell-origin).y>=0&&(cell-origin).x<=radius*2&&(cell-origin).y<=radius*2)nextWheat.Add(cell);
                }
                continue;
            }
            if(!node.sr||!node.sr.enabled||node.type==ResourceType.None||!Near(node.pos)||BuildingManager.IsOccupied(node.pos))continue;
            string id=deposits[(int)node.type];
            float cluster=Mathf.PerlinNoise(node.pos.x*.32f+13,node.pos.y*.32f+35);
            if(node.type==ResourceType.Wood&&cluster>.54f)id="Nadelbaum";
            Show(node.sr,id);
            if(proxies.TryGetValue(node.sr,out var deposit)){
                var cell=Vector2Int.RoundToInt(node.pos);
                bool tree=node.type==ResourceType.Wood||node.type==ResourceType.Fruit;
                float jitter=Mathf.Repeat(cell.x*.75487766f+cell.y*.5698403f,1);
                float size=tree?1.06f+jitter*.5f:.78f+.37f*jitter;
                deposit.root.transform.localScale=Vector3.one*size;
                deposit.root.transform.localRotation=Quaternion.Euler(0,jitter*360,0);
                deposit.scatter=new Vector2(jitter-.5f,Mathf.Repeat(jitter*7,1)-.5f)*.42f;
            }
        }
        UpdateWheat(im.VisualSeed);
        var assigned=new HashSet<BuildingInstance>();
        foreach(var v in villagers){
            if(!v||v.IsOnShip()||(!v.isLocal&&!FogProjector.IsVisible(v.transform.position)))continue;
            var a=v.Visual;
            var site=v.AssignedBuilding;
            if(site&&v.IsAtWorkplace&&site.IsCurrentlyWorkTime()&&!site.IsProductionPaused&&site.IsConstructed()&&Model(site.data) is string name&&!site.data.shipData&&assigned.Add(site))
                Show(v,"Job_"+name,site.FootprintWidth,site.FootprintHeight,a,site);
            else if(a!=null&&a.Visible)Show(v,a.Model,1,1,a);
        }
        // ActiveSoldiers drops a soldier at the start of Death, before the rig has finished.
        foreach(var s in soldiers)
            if(s&&!s.isEmbarked&&s.Visual!=null&&s.Visual.Visible&&(s.IsOwnedByLocalPlayer||FogProjector.IsVisible(s.transform.position)))Show(s,s.Visual.Model,1,1,s.Visual);
        foreach(var pier in BuildingManager.Piers)
            if(pier&&FogProjector.IsExplored(pier.transform.position)&&!pier.GetComponent<BuildingInstance>())Show(pier,"Steg");
        stale.Clear();
        foreach(var p in proxies)if(!p.Key||!seen.Contains(p.Key))stale.Add(p.Key);
        foreach(var key in stale){proxies[key].Dispose();proxies.Remove(key);}
        lights.Sort((a,b)=>(a-XYZ(center,0)).sqrMagnitude.CompareTo((b-XYZ(center,0)).sqrMagnitude));
        for(int i=0;i<lamps.Count;i++){
            lamps[i].enabled=i<lights.Count;
            if(lamps[i].enabled){pools[i]=lights[i];lamps[i].transform.position=lights[i];lamps[i].intensity=night*1.35f;}
        }
        ground.SetInt("_LampCount",Mathf.Min(lamps.Count,lights.Count));
        ground.SetVectorArray("_Lanterns",pools);
    }

    Material leafTips;
    Material Convert(Material original,bool tree){
        if(!original)return null;
        if(tree&&original.name.StartsWith("Akzente")){
            if(!leafTips)leafTips=new Material(Resources.Load<Material>(Folder+"Surface")){
                enableInstancing=true,color=new Color(.32f,.54f,.18f)};
            return leafTips;
        }
        if(materials.TryGetValue(original,out var existing))return existing;
        var m=new Material(Resources.Load<Material>(Folder+"Surface")){enableInstancing=true};
        string key=original.name;
        var map=Resources.Load<Texture2D>(Folder+"Maps/"+key+"_Albedo");
        if(map){
            m.mainTexture=map;
            var bump=Resources.Load<Texture2D>(Folder+"Maps/"+key+"_Normal");
            if(bump&&mode>1){m.SetTexture("_BumpMap",bump);m.EnableKeyword("_NORMALMAP");}
        }else{
            m.color=original.HasProperty("_Color")?original.color:Color.white;
            string fabric=key.StartsWith("Serge")?"02 Twill":key.StartsWith("Leather")?"03 Tanned hide":key.StartsWith("Canvas")?"01 Sailcloth":key.StartsWith("Alloy")?"04 Forged steel":null;
            if(fabric!=null)m.mainTexture=Resources.Load<Texture2D>(Folder+"Maps/"+fabric);
        }
        m.SetFloat("_Smoothness",.14f);
        if(key.StartsWith("Akzente"))m.color=new Color(.39f,.26f,.13f);
        if(key.Contains("Wheat")||key.Contains("Thatch"))m.color=new Color(.81f,.82f,.7f);
        if(key=="Skin"||key=="Hair")m.color=Color.Lerp(m.color,m.color.gamma,.68f);
        if(key.Contains("Foliage")||key.Contains("Needles"))m.color=new Color(.59f,.79f,.65f);
        if(key.Contains("Window"))m.EnableKeyword("_EMISSION");
        if(key.StartsWith("Alloy")||key.Contains("Steel")||key.Contains("Metal")||key.Contains("Blade"))m.SetFloat("_Smoothness",.55f);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor",Color.black);
        materials.Add(original,m);return m;
    }
    static float UnitTargetHeight(string id)=>id switch{
        "Villager"=>.52f,
        "Worker"=>.56f,
        "Shieldbearer"=>.63f,
        _=>.60f
    };
    static float EaseCombatPhase(string action,float phase){
        phase=Mathf.Clamp01(phase);
        // Shape attack clip playback: crisp anticipation hold -> fast whip strike -> smooth follow-through
        if(action=="Slash"||action=="Thrust"||action=="Bash"){
            if(phase<.26f)return phase*.72f;
            if(phase<.56f)return Mathf.Lerp(.187f,.76f,Mathf.SmoothStep(0,1,(phase-.26f)/.30f));
            return Mathf.Lerp(.76f,1f,(phase-.56f)/.44f);
        }
        if(action=="Shoot"){
            if(phase<.52f)return Mathf.Lerp(0f,.62f,phase/.52f);
            if(phase<.68f)return Mathf.Lerp(.62f,.86f,Mathf.SmoothStep(0,1,(phase-.52f)/.16f));
            return Mathf.Lerp(.86f,1f,(phase-.68f)/.32f);
        }
        return phase;
    }
    class Proxy
    {
        public readonly GameObject root;
        public readonly string id;
        public readonly int w,d;
        public readonly BuildingInstance site;
        readonly Component owner;
        readonly BuildingInstance building;
        readonly Soldier soldier;
        readonly Villager villager;
        readonly UnitSpriteAnimation unit;
        public bool SameAnimation(UnitSpriteAnimation current)=>ReferenceEquals(unit,current);
        Vector2 previousPos;
        readonly GameObject mesh;
        readonly Vector3 baseMeshPos;
        readonly Vector3 baseMeshScale;
        readonly Animation animation;
        readonly Dictionary<string,AnimationClip> clips=new();
        readonly AnimationClip first;
        readonly bool boat,house;
        readonly Transform baseBlock;
        readonly Vector3 baseSize;
        readonly MeshRenderer foam;
        float speed;
        readonly List<(Renderer renderer,int index)> windows=new();
        readonly List<(Renderer renderer,int index)> weaponMats=new();
        int floorVersion;
        readonly MaterialPropertyBlock block=new();
        readonly MaterialPropertyBlock flashBlock=new();
        readonly Renderer[] renderers;
        readonly int angle;
        readonly Ship ship;
        readonly Transform ring;
        readonly Mesh ringMesh;
        readonly Vector3[] rim;
        readonly float idleSeed;
        WeaponMod appliedWeaponMod;
        int appliedWeaponTier;
        bool hadFlash;
        Vector3 lastRingCenter=Vector3.positiveInfinity;
        float lastDiameter;
        int lastTerrain;
        public void Dispose(){
            Release(ringMesh);
            if(root){root.SetActive(false);Release(root);}
        }
        public Vector2 scatter;
        float floor;
        public Proxy(IslesView view,GameObject prefab,Component key,string name,int width,int depth,UnitSpriteAnimation anim,BuildingInstance job){
            owner=key;id=name;w=width;d=depth;site=job;unit=anim;
            previousPos=key.transform.position;
            building=owner as BuildingInstance;
            soldier=owner as Soldier;
            villager=owner as Villager;
            idleSeed=Mathf.Abs(key.GetHashCode()*0.37f)%6.283f;
            if(building)ship=building.GetComponent<Ship>();
            boat=id.EndsWith("Ship");house=building||owner is Transform;
            root=view.Child(name);mesh=view.Child("Fit");mesh.transform.SetParent(root.transform,false);
            var model=Instantiate(prefab,mesh.transform,false);
            foreach(var t in mesh.GetComponentsInChildren<Transform>(true))t.gameObject.layer=Layer;
            animation=model.GetComponent<Animation>();
            if(animation){
                animation.playAutomatically=false;animation.Stop();
                foreach(AnimationState state in animation){
                    if(!first)first=state.clip;
                    var parts=state.name.Split('_','|');
                    clips[parts[parts.Length-1]]=state.clip;
                }
                animation.enabled=false;
                if(clips.TryGetValue("Idle",out var idle))first=idle;
                if(first)first.SampleAnimation(model,(house||owner is Steg)&&!boat?first.length:0);
            }
            renderers=mesh.GetComponentsInChildren<Renderer>(true);
            angle=owner is Transform?PlacementManager.Instance.PreviewAngle:Mathf.RoundToInt(owner.transform.eulerAngles.z);
            bool rotated=angle%180!=0&&!boat;
            Bounds bounds=new Bounds();bool initial=true;
            foreach(var r in renderers){
                if(unit==null||!(r is SkinnedMeshRenderer)){
                    if(initial){bounds=r.bounds;initial=false;}else bounds.Encapsulate(r.bounds);
                }
                var mats=r.sharedMaterials;
                for(int i=0;i<mats.Length;i++){
                    string origName=mats[i]?mats[i].name:"";
                    if(origName.Contains("Window"))windows.Add((r,i));
                    if(soldier&&(origName.StartsWith("Alloy")||origName.Contains("Steel")||origName.Contains("Metal")||origName.Contains("Blade")||origName.Contains("Weapon")))
                        weaponMats.Add((r,i));
                    mats[i]=view.Convert(mats[i],id=="Laubbaum"||id=="Nadelbaum"||id=="Obstbaum");
                }
                r.sharedMaterials=mats;
            }
            float span=Mathf.Max(.001f,bounds.size.x,bounds.size.z);
            float houseFill=(w==1&&d==1&&id!="Steg")?1.04f:.97f;
            float scale=boat?Mathf.Max(w,d)*1.12f/span:house?Mathf.Min((rotated?d:w)/Mathf.Max(.01f,bounds.size.x),(rotated?w:d)/Mathf.Max(.01f,bounds.size.z))*houseFill:
                unit!=null?UnitTargetHeight(id)/Mathf.Max(.01f,bounds.size.y):.94f/span;
            Vector3 offset=new Vector3(bounds.center.x,bounds.min.y,bounds.center.z);
            if(unit!=null&&!site){
                // Weapons and backpacks skew the bounding box. The belt lies on the rig's axis.
                foreach(var r in renderers)if(r.name=="Belt"||r.name.StartsWith("Belt.")){
                    offset.x=r.bounds.center.x;
                    offset.z=r.bounds.center.z;
                    break;
                }
            }
            if(site&&view.proxies.TryGetValue(site,out var parent)){
                scale=parent.mesh.transform.localScale.x;
                offset=-parent.mesh.transform.localPosition/scale;
            }
            mesh.transform.localScale*=scale;
            mesh.transform.localPosition-=boat?Vector3.zero:offset*scale;
            baseMeshPos=mesh.transform.localPosition;
            baseMeshScale=mesh.transform.localScale;
            // Apply subtle weapon-tier & elemental Forge Mod glow on 3D soldier weaponry!
            if(soldier&&weaponMats.Count>0)ApplyWeaponAppearance();
            if(unit!=null&&!site){
                ring=view.Child("Team").transform;ring.SetParent(root.transform,false);
                ring.localPosition=Vector3.up*.048f;
                ringMesh=Instantiate(view.circle);
                ringMesh.MarkDynamic();
                rim=ringMesh.vertices;
                ring.gameObject.AddComponent<MeshFilter>().sharedMesh=ringMesh;
                var disk=ring.gameObject.AddComponent<MeshRenderer>();disk.sharedMaterial=view.marker;
                int actor=soldier?soldier.ownerActorNumber:((Villager)owner).ownerActorNumber;
                block.Clear();
                block.SetColor("_BaseColor",PlayerColorUtility.GetColorForActor(actor,actor==NetEvents.LocalActorNumber));
                disk.SetPropertyBlock(block);
            }
            if(boat&&building){
                var trail=view.Child("Wake");
                trail.transform.SetParent(root.transform,false);
                float length=Mathf.Max(w,d)*1.12f;
                trail.transform.localScale=new Vector3(length*1.35f,1,length*2);
                trail.transform.localPosition=new Vector3(0,.012f,length*.5f);
                trail.AddComponent<MeshFilter>().sharedMesh=view.seaMesh;
                foam=trail.AddComponent<MeshRenderer>();
                foam.sharedMaterial=view.wake;
                foam.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                foam.enabled=false;
            }
            if(house&&!boat&&id!="Steg"){
                floor=view.Floor(owner.transform.position,w,d);
                floorVersion=view.layoutHash;
                var plinth=view.Child("Foundation");
                baseBlock=plinth.transform;baseBlock.SetParent(root.transform,false);
                plinth.AddComponent<MeshFilter>().sharedMesh=Resources.GetBuiltinResource<Mesh>(id=="Turm"?"Cylinder.fbx":"Cube.fbx");
                baseSize=plinth.GetComponent<MeshFilter>().sharedMesh.bounds.size;
                plinth.AddComponent<MeshRenderer>().sharedMaterial=view.Stone();
            }
        }
        void FitRing(IslesView view,float diameter){
            // Cancel the rig's yaw so stationary units can turn without twisting the ground mesh.
            ring.rotation=Quaternion.identity;
            var center=root.transform.position;
            if(center==lastRingCenter&&diameter==lastDiameter&&view.layoutHash==lastTerrain)return;
            lastRingCenter=center;lastDiameter=diameter;lastTerrain=view.layoutHash;
            ring.localScale=new Vector3(diameter,1,diameter);
            for(int i=0;i<rim.Length;i++){
                Vector2 sample=new Vector2(center.x+rim[i].x*diameter,center.z+rim[i].z*diameter);
                float height=view.Height(sample);
                if(BuildingManager.IsStegAt(sample))height=Mathf.Max(height,.13f);
                rim[i].y=height-center.y;
            }
            ringMesh.vertices=rim;
            ringMesh.RecalculateBounds();
        }
        void SetWake(float target,float dt){
            speed=Mathf.MoveTowards(speed,target,dt*2);
            foam.enabled=speed>.01f;
            if(!foam.enabled)return;
            block.Clear();
            block.SetFloat("_Speed",speed);
            foam.SetPropertyBlock(block);
        }
        void ApplyUnitCombatKinematics(string action,float phase){
            Vector3 offset=Vector3.zero;
            Vector3 euler=Vector3.zero;
            Vector3 mult=Vector3.one;
            if(action=="Slash"){
                if(phase<.26f){
                    float u=Mathf.SmoothStep(0,1,phase/.26f);
                    offset.z=-.07f*u;
                    euler=new Vector3(-7f*u,28f*u,-6f*u);
                }else if(phase<.60f){
                    float u=Mathf.SmoothStep(0,1,(phase-.26f)/.34f);
                    float arch=Mathf.Sin(u*Mathf.PI);
                    offset.z=Mathf.Lerp(-.07f,.25f,u);
                    offset.y=.04f*arch;
                    euler=new Vector3(Mathf.Lerp(-7f,17f,u),Mathf.Lerp(28f,-34f,u),Mathf.Lerp(-6f,10f,u));
                    mult=new Vector3(1f+.06f*arch,1f-.05f*arch,1f+.08f*arch);
                }else{
                    float u=Mathf.SmoothStep(0,1,(phase-.60f)/.40f);
                    offset.z=Mathf.Lerp(.25f,0f,u);
                    euler=new Vector3(Mathf.Lerp(17f,0f,u),Mathf.Lerp(-34f,0f,u),Mathf.Lerp(10f,0f,u));
                }
            }else if(action=="Thrust"){
                if(phase<.22f){
                    float u=Mathf.SmoothStep(0,1,phase/.22f);
                    offset=new Vector3(0f,-.038f*u,-.09f*u);
                    euler=new Vector3(-6f*u,18f*u,0f);
                }else if(phase<.54f){
                    float u=Mathf.SmoothStep(0,1,(phase-.22f)/.32f);
                    float peak=Mathf.Sin(u*Mathf.PI);
                    offset=new Vector3(0f,Mathf.Lerp(-.038f,.02f,peak),Mathf.Lerp(-.09f,.32f,u));
                    euler=new Vector3(Mathf.Lerp(-6f,19f,u),Mathf.Lerp(18f,-12f,u),0f);
                    mult=new Vector3(1f-.04f*peak,1f-.04f*peak,1f+.12f*peak);
                }else{
                    float u=Mathf.SmoothStep(0,1,(phase-.54f)/.46f);
                    offset.z=Mathf.Lerp(.32f,0f,u);
                    euler=new Vector3(Mathf.Lerp(19f,0f,u),Mathf.Lerp(-12f,0f,u),0f);
                }
            }else if(action=="Bash"){
                if(phase<.28f){
                    float u=Mathf.SmoothStep(0,1,phase/.28f);
                    offset=new Vector3(0f,-.05f*u,-.07f*u);
                    euler=new Vector3(-10f*u,14f*u,6f*u);
                }else if(phase<.58f){
                    float u=Mathf.SmoothStep(0,1,(phase-.28f)/.30f);
                    float slam=Mathf.Sin(u*Mathf.PI);
                    offset=new Vector3(0f,.045f*slam,Mathf.Lerp(-.07f,.23f,u));
                    euler=new Vector3(Mathf.Lerp(-10f,21f,u),Mathf.Lerp(14f,-16f,u),Mathf.Lerp(6f,-10f,u));
                    mult=new Vector3(1f+.10f*slam,1f-.07f*slam,1f+.06f*slam);
                }else{
                    float u=Mathf.SmoothStep(0,1,(phase-.58f)/.42f);
                    offset.z=Mathf.Lerp(.23f,0f,u);
                    euler=new Vector3(Mathf.Lerp(21f,0f,u),Mathf.Lerp(-16f,0f,u),Mathf.Lerp(-10f,0f,u));
                }
            }else if(action=="Guard"){
                float bell=Mathf.Sin(phase*Mathf.PI);
                offset=new Vector3(0f,-.045f*bell,-.055f*bell);
                euler=new Vector3(11f*bell,-8f*bell,0f);
                mult=new Vector3(1f+.06f*bell,1f-.06f*bell,1f);
            }else if(action=="Shoot"){
                if(phase<.52f){
                    float u=Mathf.SmoothStep(0,1,phase/.52f);
                    offset.z=-.045f*u;
                    euler=new Vector3(-6f*u,18f*u,0f);
                }else if(phase<.72f){
                    float u=Mathf.Sin(((phase-.52f)/.20f)*Mathf.PI);
                    offset.z=-.045f-.065f*u;
                    euler=new Vector3(-6f-7f*u,Mathf.Lerp(18f,4f,u),0f);
                }else{
                    float u=Mathf.SmoothStep(0,1,(phase-.72f)/.28f);
                    offset.z=Mathf.Lerp(-.045f,0f,u);
                    euler=new Vector3(Mathf.Lerp(-6f,0f,u),Mathf.Lerp(4f,0f,u),0f);
                }
            }else if(action=="Walk"){
                offset.y=Mathf.Abs(Mathf.Sin(phase*Mathf.PI*2f))*.028f;
            }else if(action=="Death"){
                offset.y=-unit.DeathFade*.34f;
            }else if(action=="Idle"){
                float rate=soldier&&soldier.IsInCombat?3.8f:2.1f;
                float amp=soldier&&soldier.IsInCombat?.024f:.014f;
                float breath=Mathf.Sin(Time.time*rate+idleSeed)*amp;
                mult=new Vector3(1f-breath*.4f,1f+breath,1f-breath*.4f);
            }
            // Hit stagger & recoil when struck in combat!
            float hit=soldier?soldier.HitFlashNormalized:(villager?villager.HitFlashNormalized:0f);
            if(hit>0.01f&&action!="Death"){
                float recoil=hit*hit;
                offset.z-=.09f*recoil;
                euler.x-=14f*recoil;
            }
            mesh.transform.localPosition=baseMeshPos+offset;
            mesh.transform.localRotation=Quaternion.Euler(euler);
            mesh.transform.localScale=Vector3.Scale(baseMeshScale,mult);
        }
        void ApplyWeaponAppearance(){
            if(!soldier||weaponMats.Count==0)return;
            appliedWeaponMod=soldier.weaponMod;
            appliedWeaponTier=soldier.weaponModTier;
            Color tierCol=soldier.weaponMaterial switch{
                WeaponMaterial.Wood=>new Color(.76f,.54f,.30f),
                WeaponMaterial.Stone=>new Color(.74f,.78f,.82f),
                WeaponMaterial.Gold=>new Color(1f,.84f,.26f),
                _=>new Color(.90f,.96f,1f)
            };
            Color emit=soldier.weaponMaterial==WeaponMaterial.Gold?new Color(.18f,.13f,.01f):Color.black;
            if(appliedWeaponMod!=WeaponMod.None){
                Color modCol=WeaponUpgradeSystem.GetSpec(appliedWeaponMod).accentColor;
                float glowStrength=appliedWeaponTier>=3?1.08f:(appliedWeaponTier==2?.74f:.46f);
                tierCol=Color.Lerp(tierCol,modCol,.55f+appliedWeaponTier*.12f);
                emit=modCol*glowStrength;
            }
            block.Clear();
            block.SetColor("_BaseColor",tierCol);
            block.SetColor("_EmissionColor",emit);
            foreach(var wm in weaponMats)wm.renderer.SetPropertyBlock(block,wm.index);
        }
        void ApplyHitFlash(){
            float flash=0f;
            Color col=Color.black;
            Color tint=Color.white;
            if(soldier){
                if(soldier.ShieldFlashNormalized>0.01f){
                    flash=soldier.ShieldFlashNormalized;
                    col=new Color(.18f,.78f,1.25f)*flash;
                    tint=Color.Lerp(Color.white,new Color(.55f,.95f,1.25f),flash*.75f);
                }else if(soldier.HitFlashNormalized>0.01f){
                    flash=soldier.HitFlashNormalized;
                    col=new Color(1.15f,.22f,.14f)*flash;
                    tint=Color.Lerp(Color.white,new Color(1.25f,.42f,.32f),flash*.65f);
                }else if(soldier.IsChilled){
                    flash=.45f;
                    col=new Color(.10f,.38f,.58f);
                    tint=new Color(.68f,.92f,1.15f);
                }else if(soldier.IsPoisoned){
                    flash=.35f;
                    col=new Color(.08f,.35f,.10f);
                    tint=new Color(.76f,1.08f,.76f);
                }else if(soldier.IsBurning){
                    flash=.40f;
                    col=new Color(.55f,.20f,.02f);
                    tint=new Color(1.12f,.82f,.62f);
                }
            }else if(villager&&villager.HitFlashNormalized>0.01f){
                flash=villager.HitFlashNormalized;
                col=new Color(1.1f,.22f,.14f)*flash;
                tint=Color.Lerp(Color.white,new Color(1.25f,.42f,.32f),flash*.65f);
            }else if(building&&!boat&&building.DamageFlashNormalized>0.01f){
                flash=building.DamageFlashNormalized;
                col=new Color(.95f,.20f,.12f)*flash;
                tint=Color.Lerp(Color.white,new Color(1.25f,.42f,.32f),flash*.65f);
            }
            if(flash>0.01f){
                flashBlock.Clear();
                flashBlock.SetColor("_EmissionColor",col);
                flashBlock.SetColor("_BaseColor",tint);
                foreach(var r in renderers)r.SetPropertyBlock(flashBlock);
                hadFlash=true;
            }else if(hadFlash){
                hadFlash=false;
                foreach(var r in renderers)r.SetPropertyBlock(null);
                if(soldier&&weaponMats.Count>0)ApplyWeaponAppearance();
            }else if(soldier&&weaponMats.Count>0&&(appliedWeaponMod!=soldier.weaponMod||appliedWeaponTier!=soldier.weaponModTier)){
                ApplyWeaponAppearance();
            }
        }
        public void Tick(IslesView v){
            bool hideForBuildIcons=v.buildIconsActive&&owner is SpriteRenderer;
            if(hideForBuildIcons||!owner.gameObject.activeInHierarchy||owner is SpriteRenderer {enabled:false}||owner is Soldier {isEmbarked:true}||
               (building&&!building.isLocal||owner is Soldier enemy&&!enemy.IsOwnedByLocalPlayer||owner is Villager remote&&!remote.isLocal)&&!FogProjector.IsVisible(owner.transform.position)||
               owner is Villager vCheck&&vCheck.IsOnShip()||
               unit!=null&&!site&&!unit.Visible||!ReferenceEquals(site,null)&&!site){
                if(root.activeSelf)root.SetActive(false);
                return;
            }
            if(!root.activeSelf)root.SetActive(true);
            Vector2 pos=site?site.transform.position:(Vector2)owner.transform.position+scatter;
            if(owner is Transform){
                if(!PlacementManager.Instance)return;
                bool valid=id=="Steg"?PlacementManager.Instance.ValidPierPreview(Vector2Int.RoundToInt(pos)):PlacementManager.Instance.PreviewValid;
                block.Clear();
                block.SetColor("_BaseColor",valid?new Color(.25f,1,.52f):new Color(1,.17f,.12f));
                foreach(var r in renderers)r.SetPropertyBlock(block);
            }
            if(baseBlock&&(owner is Transform||floorVersion!=v.layoutHash)){
                floor=v.Floor(pos,w,d);floorVersion=v.layoutHash;
            }
            float y=boat?0:id=="Steg"?.13f:baseBlock?floor:site&&v.proxies.TryGetValue(site,out var workplace)?workplace.floor:v.Height(pos);
            if(unit!=null&&!site){
                Vector2 movement=pos-previousPos;
                previousPos=pos;
                bool walking=unit.ActionName=="Walk";
                Vector2 forward=walking&&movement.sqrMagnitude>1e-10f?movement.normalized:unit.Heading;
                root.transform.rotation=Quaternion.LookRotation(XYZ(forward,0),Vector3.up);
                if(BuildingManager.IsStegAt(pos))y=Mathf.Max(y,.13f);
            }
            root.transform.position=XYZ(pos,y);
            if(foam){
                float dt=Time.deltaTime;
                float target=ship&&ship.SinkProgress<=0&&dt>0?Mathf.Clamp01(Vector2.Distance(pos,previousPos)/(dt*2)):0;
                SetWake(target,dt);
                previousPos=pos;
            }
            if(ring){
                bool alive=unit.ActionName!="Death";
                ring.gameObject.SetActive(alive);
                if(alive){
                    float pulse=soldier&&soldier.IsSelected?1f+.06f*Mathf.Sin(Time.time*5.2f):1f;
                    float diameter=(soldier&&soldier.IsSelected?.68f:.42f)*pulse;
                    FitRing(v,diameter);
                }
            }
            if(id=="Steg"){
                var cell=Vector2Int.RoundToInt(pos);
                bool across=BuildingManager.JoinsPierDeck(cell+Vector2Int.left)||BuildingManager.JoinsPierDeck(cell+Vector2Int.right);
                if(owner is Transform)across|=PlacementManager.Instance.ValidPierPreview(cell+Vector2Int.left)||PlacementManager.Instance.ValidPierPreview(cell+Vector2Int.right);
                root.transform.rotation=Quaternion.Euler(0,across?90:0,0);
            }else if(house){
                float heading=owner is Transform?PlacementManager.Instance.PreviewAngle:boat?owner.transform.eulerAngles.z:angle;
                root.transform.rotation=Quaternion.Euler(0,(boat?180:0)-heading,0);
                // Expressive 3D building placement/tower-fire squash & stretch!
                if(building&&!boat){
                    float b=building.BounceNormalized;
                    if(b>0.01f){
                        float s=Mathf.Sin(b*Mathf.PI);
                        mesh.transform.localScale=Vector3.Scale(baseMeshScale,new Vector3(1f+.06f*s,1f-.07f*s,1f+.06f*s));
                    }else if(mesh.transform.localScale!=baseMeshScale){
                        mesh.transform.localScale=baseMeshScale;
                    }
                }
            }
            if(site)root.transform.rotation=Quaternion.Euler(0,-site.transform.eulerAngles.z,0);
            if(baseBlock){
                baseBlock.localPosition=Vector3.down*(floor+.18f)*.5f;
                float x=angle%180==0?w:d,z=angle%180==0?d:w;
                baseBlock.localScale=new Vector3(x*.94f/baseSize.x,(floor+.18f)/baseSize.y,z*.94f/baseSize.z);
            }
            if(!(owner is Transform))ApplyHitFlash();
            if(windows.Count>0&&building&&!hadFlash){
                float n=building.IsConstructed()?v.darkness:0;
                block.Clear();
                block.SetColor("_EmissionColor",new Color(2,.8f,.14f)*Mathf.SmoothStep(0,1,Mathf.Clamp01(3*n-.2f-Mathf.Repeat(pos.x*.29f,.6f))));
                foreach(var window in windows)window.renderer.SetPropertyBlock(block,window.index);
            }
            if(!first||owner is SpriteRenderer&&finished)return;
            AnimationClip clip=first;
            float time=Time.time%Mathf.Max(.01f,clip.length);
            if(boat)time=ship&&ship.SinkProgress>0?10.2f+.8f*ship.SinkProgress:(ship&&ship.Underway?4.4f:0)+Time.time%4;
            else if(house||owner is Steg)time=first.length*(building&&!building.IsConstructed()?building.ConstructionProgress:1);
            else if(unit!=null&&!site){
                string actionName=unit.ActionName??"Idle";
                if(clips.TryGetValue(actionName,out var action))clip=action;
                float shaped=EaseCombatPhase(actionName,unit.Phase);
                time=shaped*clip.length;
                ApplyUnitCombatKinematics(actionName,unit.Phase);
            }
            if(!house||boat||building&&!building.IsConstructed()||!finished){
                clip.SampleAnimation(animation.gameObject,time);
                finished=owner is SpriteRenderer||house&&(!building||building.IsConstructed());
            }
        }
        bool finished;
    }
    Material stone;
    Material Stone(){
        if(!stone){
            stone=new Material(Resources.Load<Material>(Folder+"Surface")){enableInstancing=true};
            stone.mainTexture=Resources.Load<Texture2D>(Folder+"Maps/Mat_Foundation_Stone_Albedo");
        }
        return stone;
    }
}


