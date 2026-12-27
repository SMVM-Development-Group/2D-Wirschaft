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
    readonly List<Matrix4x4> rocks=new();
    readonly HashSet<Vector2Int> occupied=new();
    void Refresh(Vector2 center,IslandManager im,float night){
        seen.Clear();lights.Clear();
        bool Near(Vector2 p)=>Mathf.Abs(center.x-p.x)<radius&&Mathf.Abs(center.y-p.y)<radius;
        void Show(Component owner,string id,int w=1,int d=1,UnitSpriteAnimation unit=null,BuildingInstance site=null){
            if(!owner||id==null||!Near(owner.transform.position)||!seen.Add(owner))return;
            if(proxies.TryGetValue(owner,out var old)){
                if(old.id==id&&old.site==site&&old.w==w&&old.d==d)return;
                Destroy(old.root);proxies.Remove(owner);
            }
            var asset=Resources.Load<GameObject>(Folder+id);
            if(asset)proxies[owner]=new Proxy(this,asset,owner,id,w,d,unit,site);
        }
        foreach(var b in BuildingInstance.AllBuildings){
            if(!b||!b.data||!Near(b.transform.position)||(!b.isLocal&&!FogProjector.IsVisible(b.transform.position)))continue;
            Show(b,Model(b.data),b.FootprintWidth,b.FootprintHeight);
            if(b.IsConstructed()&&!b.data.shipData&&night>.05f)
                lights.Add(XYZ(b.transform.position,Height(b.transform.position)+.65f)-Vector3.forward*b.FootprintHeight*.47f);
        }
        occupied.Clear();
        foreach(var v in villagers)if(v&&v.Exposed&&(v.isLocal||FogProjector.IsVisible(v.transform.position)))
            occupied.Add(Vector2Int.RoundToInt(v.transform.position));
        foreach(var s in Soldier.ActiveSoldiers)if(s&&(s.IsOwnedByLocalPlayer||FogProjector.IsVisible(s.transform.position)))
            occupied.Add(Vector2Int.RoundToInt(s.transform.position));
        foreach(var node in im.Nodes){
            if(!node.sr||!node.sr.enabled||node.type==ResourceType.None||!Near(node.pos))continue;
            string id=deposits[(int)node.type];
            if(node.type==ResourceType.Wood&&((int)node.pos.x&1)==0)id="Nadelbaum";
            Show(node.sr,id);
            if(proxies.TryGetValue(node.sr,out var deposit)){
                var cell=Vector2Int.RoundToInt(node.pos);
                bool near=occupied.Contains(cell)||(node.type==ResourceType.Wood&&occupied.Contains(cell+Vector2Int.up));
                deposit.root.transform.localScale=Vector3.one*(near?.27f:1);
            }
        }
        rocks.Clear();
        foreach(var p in heights){
            int hash=unchecked((p.Key.x*73856093)^(p.Key.y*19349663)^im.VisualSeed)&0x7fffffff;
            if(p.Value<.4f||hash%1800>=settings.decor||IslandManager.GetResourceType(p.Key)!=ResourceType.None||
               !FogProjector.IsExplored(p.Key)||!Near(p.Key))continue;
            bool clear=true;
            foreach(var b in BuildingInstance.AllBuildings){
                if(!b)continue;
                Vector2 delta=(Vector2)b.transform.position-p.Key;
                if(Mathf.Abs(delta.x)<b.FootprintWidth*.5f+1&&Mathf.Abs(delta.y)<b.FootprintHeight*.5f+1){clear=false;break;}
            }
            if(clear)rocks.Add(Matrix4x4.TRS(XYZ(p.Key,p.Value-.06f),Quaternion.Euler(12,hash%90,18),new Vector3(.26f,.19f,.24f)));
        }
        var assigned=new HashSet<BuildingInstance>();
        foreach(var v in villagers){
            if(!v||v.IsOnShip()||(!v.isLocal&&!FogProjector.IsVisible(v.transform.position)))continue;
            var a=v.Visual;
            var site=v.AssignedBuilding;
            if(site&&v.IsAtWorkplace&&!site.IsProductionPaused&&site.IsConstructed()&&Model(site.data) is string name&&!site.data.shipData&&assigned.Add(site))
                Show(v,"Job_"+name,site.FootprintWidth,site.FootprintHeight,a,site);
            else if(a!=null&&a.Visible)Show(v,a.Model,1,1,a);
        }
        foreach(var s in Soldier.ActiveSoldiers)
            if(s&&s.Visual!=null&&s.Visual.Visible&&(s.IsOwnedByLocalPlayer||FogProjector.IsVisible(s.transform.position)))Show(s,s.Visual.Model,1,1,s.Visual);
        var pm=PlacementManager.Instance;
        foreach(var pier in BuildingManager.Piers)
            if(pier&&FogProjector.IsExplored(pier.transform.position)&&!pier.GetComponent<BuildingInstance>())Show(pier,"Steg");
        if(pm)foreach(var ghost in pm.PierPreviews)
            if(ghost&&ghost.activeInHierarchy)Show(ghost.transform,"Steg");
        if(pm&&pm.CurrentBuilding&&pm.Preview&&pm.Preview.activeInHierarchy)
            Show(pm.Preview.transform,Model(pm.CurrentBuilding),pm.PreviewWidth,pm.PreviewDepth);
        stale.Clear();
        foreach(var p in proxies)if(!p.Key||!seen.Contains(p.Key)){Destroy(p.Value.root);stale.Add(p.Key);}
        foreach(var key in stale)proxies.Remove(key);
        lights.Sort((a,b)=>(a-XYZ(center,0)).sqrMagnitude.CompareTo((b-XYZ(center,0)).sqrMagnitude));
        for(int i=0;i<lamps.Count;i++){
            lamps[i].enabled=i<lights.Count;
            if(lamps[i].enabled){lamps[i].transform.position=lights[i];lamps[i].intensity=night*3;}
        }
    }

    Material Convert(Material original){
        if(!original)return null;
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
        m.SetFloat("_Smoothness",.22f);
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
        readonly GameObject mesh;
        readonly Animation animation;
        readonly Dictionary<string,AnimationClip> clips=new();
        readonly AnimationClip first;
        readonly bool boat,house;
        readonly Transform baseBlock;
        readonly List<Renderer> windows=new();
        readonly MaterialPropertyBlock block=new();
        readonly Renderer[] renderers;
        readonly int angle;
        readonly Ship ship;
        readonly Transform ring;
        float floor;
        public Proxy(IslesView view,GameObject prefab,Component key,string name,int width,int depth,UnitSpriteAnimation anim,BuildingInstance job){
            owner=key;id=name;w=width;d=depth;site=job;unit=anim;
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
                if(first)first.SampleAnimation(model,house&&!boat?first.length:0);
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
                    if(mats[i]&&mats[i].name.Contains("Window"))windows.Add(r);
                    mats[i]=view.Convert(mats[i]);
                }
                r.sharedMaterials=mats;
            }
            float span=Mathf.Max(.001f,bounds.size.x,bounds.size.z);
            float scale=boat?Mathf.Max(w,d)*1.12f/span:house?Mathf.Min((rotated?d:w)/Mathf.Max(.01f,bounds.size.x),(rotated?w:d)/Mathf.Max(.01f,bounds.size.z))*.96f:
                unit!=null?1.05f/Mathf.Max(.01f,bounds.size.y):.94f/span;
            Vector3 offset=new Vector3(bounds.center.x,bounds.min.y,bounds.center.z);
            if(site&&view.proxies.TryGetValue(site,out var parent)){
                scale=parent.mesh.transform.localScale.x;
                offset=-parent.mesh.transform.localPosition/scale;
            }
            mesh.transform.localScale*=scale;
            mesh.transform.localPosition-=boat?Vector3.zero:offset*scale;
            if(unit!=null&&!site){
                ring=view.Child("Team").transform;ring.SetParent(root.transform,false);
                ring.localPosition=Vector3.up*.055f;
                ring.gameObject.AddComponent<MeshFilter>().sharedMesh=view.circle;
                var disk=ring.gameObject.AddComponent<MeshRenderer>();disk.sharedMaterial=view.marker;
                int actor=owner is Soldier soldier?soldier.ownerActorNumber:((Villager)owner).ownerActorNumber;
                block.SetColor("_BaseColor",PlayerColorUtility.GetColorForActor(actor,actor==NetEvents.LocalActorNumber));
                disk.SetPropertyBlock(block);
            }
            if(house&&!boat&&id!="Steg"){
                floor=view.Floor(owner.transform.position,w,d);
                var plinth=view.Child("Foundation");
                baseBlock=plinth.transform;baseBlock.SetParent(root.transform,false);
                plinth.AddComponent<MeshFilter>().sharedMesh=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                plinth.AddComponent<MeshRenderer>().sharedMaterial=view.Stone();
            }
        }
        public void Tick(IslesView v){
            Vector2 pos=site?site.transform.position:owner.transform.position;
            if(owner is Transform){
                if(!PlacementManager.Instance)return;
                floor=v.Floor(pos,w,d);
                block.SetColor("_BaseColor",PlacementManager.Instance.PreviewValid?new Color(.25f,1,.52f):new Color(1,.17f,.12f));
                foreach(var r in renderers)r.SetPropertyBlock(block);
            }
            float y=boat?0:id=="Steg"?.13f:baseBlock?floor:v.Height(pos);
            root.transform.position=XYZ(pos,y);
            if(ring){
                float diameter=owner is Soldier soldier&&soldier.IsSelected?1.25f:.72f;
                ring.localScale=new Vector3(diameter,.032f,diameter);
            }
            if(id=="Steg"){
                var cell=Vector2Int.RoundToInt(pos);
                bool across=BuildingManager.JoinsPierDeck(cell+Vector2Int.left)||BuildingManager.JoinsPierDeck(cell+Vector2Int.right);
                root.transform.rotation=Quaternion.Euler(0,across?90:0,0);
            }else if(house)root.transform.rotation=Quaternion.Euler(0,boat?180-owner.transform.eulerAngles.z:owner is Transform?-PlacementManager.Instance.PreviewAngle:-angle,0);
            if(site)root.transform.rotation=Quaternion.Euler(0,-site.transform.eulerAngles.z,0);
            if(baseBlock){
                baseBlock.localPosition=Vector3.down*(floor+.18f)*.5f;
                baseBlock.localScale=angle%180==0?new Vector3(w*.94f,floor+.18f,d*.94f):new Vector3(d*.94f,floor+.18f,w*.94f);
            }
            if(windows.Count>0){
                float n=DayNightManager.Instance?DayNightManager.Instance.NightFactor:0;
                block.SetColor("_EmissionColor",new Color(2,.8f,.14f)*Mathf.SmoothStep(0,1,Mathf.Clamp01(3*n-.2f-Mathf.Repeat(pos.x*.29f,.6f))));
                foreach(var window in windows)window.SetPropertyBlock(block);
            }
            if(!first||owner is SpriteRenderer&&finished)return;
            AnimationClip clip=first;
            float time=Time.time%Mathf.Max(.01f,clip.length);
            if(boat)time=ship&&ship.SinkProgress>0?10.2f+.8f*ship.SinkProgress:(ship&&ship.Underway?4.4f:0)+Time.time%4;
            else if(house||owner is Steg)time=first.length*(building&&!building.IsConstructed()?building.ConstructionProgress:1);
            else if(unit!=null&&!site){
                root.transform.rotation=Quaternion.Euler(0,unit.Facing switch{"Up"=>180,"Left"=>90,"Right"=>-90,_=>0},0);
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

