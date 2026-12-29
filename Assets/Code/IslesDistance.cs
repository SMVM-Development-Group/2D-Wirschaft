using UnityEngine;
using System.Collections.Generic;

public sealed partial class IslesView
{
    // At overview scale a character may cover fewer than ten pixels. Borrow the
    // animated art from the live unit, keeping ownership, fog and death timing.
    readonly List<(Component owner,UnitSpriteAnimation animation,string id,BuildingInstance site)> smallUnits=new();
    readonly Dictionary<Texture2D,NodeBatch> unitBatches=new();
    readonly HashSet<Component> queuedUnits=new();

    // Moving units can enter the view between the slower landscape refreshes.
    bool SoldierVisible(Soldier s)=>s&&s.gameObject.activeInHierarchy&&!s.isEmbarked&&
        s.Visual!=null&&s.Visual.Ready&&(s.IsOwnedByLocalPlayer||RenderVisible(s.Position2D));
    void EnsureMovingUnits(){
        queuedUnits.Clear();
        foreach(var entry in smallUnits)if(entry.owner)queuedUnits.Add(entry.owner);
        foreach(var s in trackedSoldiers){
            if(!s||!OnScreen(s.Position2D,2f,5f)||proxies.ContainsKey(s)||queuedUnits.Contains(s)||!SoldierVisible(s))continue;
            queuedUnits.Add(s);
            smallUnits.Add((s,s.Visual,s.Visual.Model,null));
        }
        foreach(var ship in Ship.ActiveShips){
            if(!ship||!ship.gameObject.activeInHierarchy)continue;
            var b=ship.GetComponent<BuildingInstance>();
            if(!b||!b.data||proxies.ContainsKey(b)||!OnScreen(b.transform.position,Mathf.Max(b.FootprintWidth,b.FootprintHeight)*2+2,8f)||
                (!b.isLocal&&!RenderVisible(b.transform.position)))continue;
            string id=Model(b.data)??(ship.shipLevel>=3?"LargeShip":ship.shipLevel==2?"MediumShip":"SmallShip");
            var asset=Asset(id);
            if(asset)proxies[b]=new Proxy(this,asset,b,id,b.FootprintWidth,b.FootprintHeight,null,null);
        }
    }
    readonly List<NodeBatch> activeSheets=new();
    Shader armyShader;
    readonly List<(SpriteRenderer owner,Vector2 pos,ResourceType type)> smallNodes=new();
    readonly List<(Vector2 pos,SpriteRenderer sr,ResourceType type)> iconNodes=new();
    readonly Dictionary<Texture,NodeBatch> nodeBatches=new();
    readonly Dictionary<string,GameObject> assets=new();
    readonly HashSet<BuildingInstance> assigned=new();
    readonly List<(Soldier unit,float score)> soldierRanks=new();
    readonly HashSet<Soldier> detailedSoldiers=new();
    readonly List<Vector3> renderVision=new();
    int renderVisionFrame=-1,renderExploration=-1;

    // Sample active revealers once in LateUpdate, after movement. This cache is private
    // to the display. Target selection and multiplayer still query live simulation data.
    bool RenderVisible(Vector2 p){
        if(!Application.isPlaying)return FogProjector.IsVisible(p);
        if(renderVisionFrame!=Time.frameCount){
            FogProjector.VisionChanged(renderVision,ref renderExploration);
            renderVisionFrame=Time.frameCount;
        }
        return FogProjector.VisibleIn(renderVision,p);
    }

    void RankSoldiers(){
        soldierRanks.Clear();detailedSoldiers.Clear();
        foreach(var s in soldiers){
            if(!s)continue;
            Vector2 p=s.Position2D;
            if(!OnScreen(p,12f,8f)||!SoldierVisible(s))continue;
            float score=(p-cameraCenter).sqrMagnitude;
            if(!OnScreen(p,1.5f,4f))score+=1000000f;
            if(s.IsSelected)score-=100000f;
            if(s.IsInCombat)score-=10000f;
            // Favour already visible rigs so a tiny pan doesn't replace a whole formation.
            if(proxies.ContainsKey(s))score-=9f;
            soldierRanks.Add((s,score));
        }
        if(distantUnits||mode==3)return;
        int budget=mode==1?24:56;
        if(soldierRanks.Count>budget)soldierRanks.Sort((a,b)=>{
            int c=a.score.CompareTo(b.score);
            return c!=0?c:a.unit.netId.CompareTo(b.unit.netId);
        });
        for(int i=0;i<Mathf.Min(soldierRanks.Count,budget);i++)detailedSoldiers.Add(soldierRanks[i].unit);
    }
    bool UseSprite(Component owner)=>distantUnits||
        (mode<3&&owner is Soldier soldier&&!detailedSoldiers.Contains(soldier));
    Shader distantShader;
    int nodeVersion,batchLayout;
    bool batchesDirty;
    GameObject Asset(string id){
        if(!assets.TryGetValue(id,out var prefab))assets[id]=prefab=Resources.Load<GameObject>(Folder+id);
        return prefab;
    }
    void ClearDistant(){
        foreach(var batch in nodeBatches.Values){Release(batch.mesh);Release(batch.material);}
        foreach(var batch in unitBatches.Values){Release(batch.mesh);Release(batch.material);}
        unitBatches.Clear();activeSheets.Clear();
        nodeBatches.Clear();smallUnits.Clear();smallNodes.Clear();queuedUnits.Clear();
        iconNodes.Clear();assigned.Clear();assets.Clear();seen.Clear();stale.Clear();expired.Clear();
        batchesDirty=false;
        soldierRanks.Clear();detailedSoldiers.Clear();renderVision.Clear();renderVisionFrame=-1;
    }
    // One cutout draw per source atlas or canopy texture. Corners are expanded in view space.
    sealed class NodeBatch
    {
        public readonly Mesh mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
        public Material material;
        public readonly List<Vector3> anchors=new();
        readonly List<Vector2> uv=new(),corners=new();
        readonly List<int> triangles=new();
        readonly List<Color> tints=new();
        readonly List<Vector4> teams=new();
        public void Clear(){teams.Clear();tints.Clear();anchors.Clear();uv.Clear();corners.Clear();triangles.Clear();}
        public void Add(Sprite sprite,Vector3 position,float size){
            var rect=sprite.rect;
            var tex=sprite.texture;
            float u0=(rect.xMin+.5f)/tex.width,u1=(rect.xMax-.5f)/tex.width;
            float v0=(rect.yMin+.5f)/tex.height,v1=(rect.yMax-.5f)/tex.height;
            Quad(position,size,u0,v0,u1,v1);
        }
        public void AddUnit(Vector4 rect,Vector3 position,float size,Color team,Color tint){
            Quad(position,size,rect.x,rect.y,rect.z,rect.w);
            for(int j=0;j<4;j++){teams.Add(team);tints.Add(tint);}
        }
        void Quad(Vector3 position,float size,float u0,float v0,float u1,float v1){
            int i=anchors.Count;
            uv.Add(new Vector2(u0,v0));uv.Add(new Vector2(u1,v0));uv.Add(new Vector2(u1,v1));uv.Add(new Vector2(u0,v1));
            for(int j=0;j<4;j++)anchors.Add(position);
            float r=size*.5f;
            corners.Add(new Vector2(-r,-r));corners.Add(new Vector2(r,-r));
            corners.Add(new Vector2(r,r));corners.Add(new Vector2(-r,r));
            triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);
            triangles.Add(i);triangles.Add(i+2);triangles.Add(i+3);
        }
        public void Upload(){
            mesh.Clear();
            if(anchors.Count==0)return;
            mesh.SetVertices(anchors);mesh.SetUVs(0,uv);mesh.SetUVs(1,corners);
            if(teams.Count>0){mesh.SetUVs(2,teams);mesh.SetColors(tints);}
            mesh.SetTriangles(triangles,0);
            var b=mesh.bounds;b.Expand(4f);mesh.bounds=b;
        }
    }
    static float Jitter(Vector2 cell)=>Mathf.Repeat(cell.x*.75487766f+cell.y*.5698403f,1);
    static Vector2 Scatter(float jitter)=>new Vector2(jitter-.5f,Mathf.Repeat(jitter*7,1)-.5f)*.42f;
    static float Scale(ResourceType type,float jitter)=>
        type==ResourceType.Wood||type==ResourceType.Fruit?1.06f+jitter*.5f:.78f+.37f*jitter;
    void Rebatch(){
        batchesDirty=false;
        if(!distantShader&&smallNodes.Count>0)distantShader=Resources.Load<Shader>(Folder+"Distant");
        foreach(var batch in nodeBatches.Values)batch.Clear();
        foreach(var node in smallNodes){
            if(!node.owner||!node.owner.enabled||!node.owner.gameObject.activeInHierarchy||
                !FogProjector.IsExplored(node.pos)||BuildingManager.IsOccupied(node.pos))continue;
            Sprite art=IslandManager.Instance.DistanceArt(node.pos,node.type);
            if(!art)continue;
            if(!nodeBatches.TryGetValue(art.texture,out var batch)){
                batch=new NodeBatch{material=new Material(distantShader){mainTexture=art.texture}};
                nodeBatches.Add(art.texture,batch);
            }
            float jitter=Jitter(node.pos);
            Vector2 p=node.pos+Scatter(jitter);
            float size=Scale(node.type,jitter);
            batch.Add(art,XYZ(p,Height(p)+size*.34f),size*1.14f);
        }
        foreach(var batch in nodeBatches.Values)batch.Upload();
    }
    void ShowNode(SpriteRenderer owner,Vector2 p,ResourceType type){
        if(proxies.ContainsKey(owner))return;
        string id=deposits[(int)type];
        if(type==ResourceType.Wood&&Mathf.PerlinNoise(p.x*.32f+13,p.y*.32f+35)>.54f)id="Nadelbaum";
        var prefab=Asset(id);
        if(!prefab)return;
        var proxy=new Proxy(this,prefab,owner,id,1,1,null,null);
        float jitter=Jitter(p);
        proxy.root.transform.localScale=Vector3.one*Scale(type,jitter);
        proxy.root.transform.localRotation=Quaternion.Euler(0,jitter*360,0);
        proxy.scatter=Scatter(jitter);
        proxies.Add(owner,proxy);
    }
    void DrawDistant(float night){
        // Amortize instantiation on zoom-in. The original sprites cover the transition.
        int created=0;
        activeSheets.Clear();
        bool linear=QualitySettings.activeColorSpace==ColorSpace.Linear;
        double until=Time.realtimeSinceStartupAsDouble+.002;
        Vector3 offset=view.transform.forward*.18f;
        Color lighting=Color.Lerp(Color.white,new Color(.47f,.59f,.83f),night);
        for(int i=smallUnits.Count-1;i>=0;i--){
            var (owner,animation,id,site)=smallUnits[i];
            if(!owner||!(owner is Soldier soldier?SoldierVisible(soldier):animation.Visible)||(!ReferenceEquals(site,null)&&!site))continue;
            Vector2 p=owner.transform.position;
            if(!OnScreen(p,2f,5f))continue;
            if(owner is Villager v&&(v.IsOnShip()||!v.isLocal&&!RenderVisible(p)))continue;
            if(!UseSprite(owner)&&created<3&&(created==0||Time.realtimeSinceStartupAsDouble<until)){
                var prefab=Asset(id);
                if(prefab){
                    proxies[owner]=new Proxy(this,prefab,owner,id,site?site.FootprintWidth:1,
                        site?site.FootprintHeight:1,animation,site);
                    smallUnits.RemoveAt(i);created++;continue;
                }
            }
            var frame=animation.ProjectFrame(cameraRight,lighting);
            if(!unitBatches.TryGetValue(frame.sheet,out var batch)){
                if(!armyShader)armyShader=Resources.Load<Shader>(Folder+"Army");
                batch=new NodeBatch{material=new Material(armyShader){mainTexture=frame.sheet}};
                batch.material.SetTexture("_TeamMask",frame.mask?frame.mask:Texture2D.blackTexture);
                batch.mesh.MarkDynamic();
                unitBatches.Add(frame.sheet,batch);
            }
            if(batch.anchors.Count==0)activeSheets.Add(batch);
            float h=Height(p);
            if(BuildingManager.IsStegAt(p))h=Mathf.Max(h,.13f);
            batch.AddUnit(frame.uv,XYZ(p,h+.31f)-offset,UnitTargetHeight(animation.Model)*1.55f,
                linear?frame.team.linear:frame.team,linear?frame.tint.linear:frame.tint);
        }
        foreach(var sheet in activeSheets){
            sheet.Upload();
            Graphics.DrawMesh(sheet.mesh,Matrix4x4.identity,sheet.material,Layer,view,0,null,
                UnityEngine.Rendering.ShadowCastingMode.Off,false);
            sheet.Clear();
        }
        if(buildIconsActive)return;
        if(!distantNodes){
            while(smallNodes.Count>0&&created<10&&(created==0||Time.realtimeSinceStartupAsDouble<until)){
                int i=smallNodes.Count-1;
                var node=smallNodes[i];smallNodes.RemoveAt(i);
                batchesDirty=true;
                if(!node.owner||!node.owner.enabled||BuildingManager.IsOccupied(node.pos))continue;
                ShowNode(node.owner,node.pos,node.type);
                created++;
            }
        }
        if(batchesDirty)Rebatch();
        foreach(var batch in nodeBatches.Values){
            if(batch.anchors.Count==0)continue;
            batch.material.SetFloat("_Night",night);
            Graphics.DrawMesh(batch.mesh,Matrix4x4.identity,batch.material,Layer,view,0,null,
                UnityEngine.Rendering.ShadowCastingMode.Off,false);
        }
    }
}
