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
        materials.Add(original,m);return m;
    }
    class Proxy
    {
        public readonly GameObject root;
        public readonly string id;
        public readonly int w,d;
        public readonly BuildingInstance site;
        readonly Component owner;
        readonly BuildingInstance building;
        readonly UnitSpriteAnimation unit;
        public bool SameAnimation(UnitSpriteAnimation current)=>ReferenceEquals(unit,current);
        Vector2 previousPos;
        readonly GameObject mesh;
        readonly Animation animation;
        readonly Dictionary<string,AnimationClip> clips=new();
        readonly AnimationClip first;
        readonly bool boat,house;
        readonly Transform baseBlock;
        readonly Vector3 baseSize;
        readonly MeshRenderer foam;
        float speed;
        readonly List<(Renderer renderer,int index)> windows=new();
        int floorVersion;
        readonly MaterialPropertyBlock block=new();
        readonly Renderer[] renderers;
        readonly int angle;
        readonly Ship ship;
        readonly Transform ring;
        readonly Mesh ringMesh;
        readonly Vector3[] rim;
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
                    if(mats[i]&&mats[i].name.Contains("Window"))windows.Add((r,i));
                    mats[i]=view.Convert(mats[i],id=="Laubbaum"||id=="Nadelbaum"||id=="Obstbaum");
                }
                r.sharedMaterials=mats;
            }
            float span=Mathf.Max(.001f,bounds.size.x,bounds.size.z);
            float scale=boat?Mathf.Max(w,d)*1.12f/span:house?Mathf.Min((rotated?d:w)/Mathf.Max(.01f,bounds.size.x),(rotated?w:d)/Mathf.Max(.01f,bounds.size.z))*.96f:
                unit!=null?1.05f/Mathf.Max(.01f,bounds.size.y):.94f/span;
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
            if(unit!=null&&!site){
                ring=view.Child("Team").transform;ring.SetParent(root.transform,false);
                ring.localPosition=Vector3.up*.055f;
                ringMesh=Instantiate(view.circle);
                ringMesh.MarkDynamic();
                rim=ringMesh.vertices;
                ring.gameObject.AddComponent<MeshFilter>().sharedMesh=ringMesh;
                var disk=ring.gameObject.AddComponent<MeshRenderer>();disk.sharedMaterial=view.marker;
                int actor=owner is Soldier soldier?soldier.ownerActorNumber:((Villager)owner).ownerActorNumber;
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
            block.SetFloat("_Speed",speed);
            foam.SetPropertyBlock(block);
        }
        public void Tick(IslesView v){
            if(!owner.gameObject.activeInHierarchy||owner is SpriteRenderer {enabled:false}||owner is Soldier {isEmbarked:true}||
               (building&&!building.isLocal||owner is Soldier enemy&&!enemy.IsOwnedByLocalPlayer||owner is Villager remote&&!remote.isLocal)&&!FogProjector.IsVisible(owner.transform.position)||
               owner is Villager villager&&villager.IsOnShip()||
               unit!=null&&!site&&!unit.Visible||!ReferenceEquals(site,null)&&!site){
                if(root.activeSelf)root.SetActive(false);
                return;
            }
            if(!root.activeSelf)root.SetActive(true);
            Vector2 pos=site?site.transform.position:(Vector2)owner.transform.position+scatter;
            if(owner is Transform){
                if(!PlacementManager.Instance)return;
                bool valid=id=="Steg"?PlacementManager.Instance.ValidPierPreview(Vector2Int.RoundToInt(pos)):PlacementManager.Instance.PreviewValid;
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
                ring.gameObject.SetActive(unit.ActionName!="Death");
                float diameter=owner is Soldier soldier&&soldier.IsSelected?1.25f:.72f;
                FitRing(v,diameter);
            }
            if(id=="Steg"){
                var cell=Vector2Int.RoundToInt(pos);
                bool across=BuildingManager.JoinsPierDeck(cell+Vector2Int.left)||BuildingManager.JoinsPierDeck(cell+Vector2Int.right);
                if(owner is Transform)across|=PlacementManager.Instance.ValidPierPreview(cell+Vector2Int.left)||PlacementManager.Instance.ValidPierPreview(cell+Vector2Int.right);
                root.transform.rotation=Quaternion.Euler(0,across?90:0,0);
            }else if(house){
                float heading=owner is Transform?PlacementManager.Instance.PreviewAngle:boat?owner.transform.eulerAngles.z:angle;
                root.transform.rotation=Quaternion.Euler(0,(boat?180:0)-heading,0);
            }
            if(site)root.transform.rotation=Quaternion.Euler(0,-site.transform.eulerAngles.z,0);
            if(baseBlock){
                baseBlock.localPosition=Vector3.down*(floor+.18f)*.5f;
                float x=angle%180==0?w:d,z=angle%180==0?d:w;
                baseBlock.localScale=new Vector3(x*.94f/baseSize.x,(floor+.18f)/baseSize.y,z*.94f/baseSize.z);
            }
            if(windows.Count>0&&building){
                float n=building.IsConstructed()?v.darkness:0;
                block.SetColor("_EmissionColor",new Color(2,.8f,.14f)*Mathf.SmoothStep(0,1,Mathf.Clamp01(3*n-.2f-Mathf.Repeat(pos.x*.29f,.6f))));
                foreach(var window in windows)window.renderer.SetPropertyBlock(block,window.index);
            }
            if(!first||owner is SpriteRenderer&&finished)return;
            AnimationClip clip=first;
            float time=Time.time%Mathf.Max(.01f,clip.length);
            if(boat)time=ship&&ship.SinkProgress>0?10.2f+.8f*ship.SinkProgress:(ship&&ship.Underway?4.4f:0)+Time.time%4;
            else if(house||owner is Steg)time=first.length*(building&&!building.IsConstructed()?building.ConstructionProgress:1);
            else if(unit!=null&&!site){
                if(clips.TryGetValue(unit.ActionName??"Idle",out var action))clip=action;
                time=unit.Phase*clip.length;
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


