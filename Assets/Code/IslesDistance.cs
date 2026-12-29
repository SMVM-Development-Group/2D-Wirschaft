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
        // Refresh rebuilds queuedUnits. A promoted soldier stays covered by its proxy.
        foreach(var s in trackedSoldiers){
            if(!s||!OnScreen(s.Position2D,2f,5f)||queuedUnits.Contains(s)||proxies.ContainsKey(s)||!SoldierVisible(s))continue;
            queuedUnits.Add(s);
            smallUnits.Add((s,s.Visual,s.Visual.Model,null));
        }
        foreach(var ship in Ship.ActiveShips){
            if(!ship||!ship.gameObject.activeInHierarchy)continue;
            var b=ship.Building;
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
    readonly List<(Villager unit,float score)> villagerRanks=new();
    readonly HashSet<Villager> detailedVillagers=new();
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

    // Dense settlements should not instantiate sixty-part rigs for every resident.
    // Favour on-screen workers and keep existing models around the cutoff stable.
    void RankVillagers(){
        villagerRanks.Clear();detailedVillagers.Clear();
        foreach(var v in villagers){
            if(!v||!v.gameObject.activeInHierarchy||v.IsOnShip())continue;
            Vector2 p=v.transform.position;
            if(!OnScreen(p,12f,8f)||(!v.isLocal&&!RenderVisible(p)))continue;
            bool working=v.IsAtWorkplace;
            if(!working&&(v.Visual==null||!v.Visual.Visible))continue;
            float score=(p-cameraCenter).sqrMagnitude;
            if(!OnScreen(p,1.5f,4f))score+=1000000f;
            if(working)score-=10000f;
            if(proxies.ContainsKey(v))score-=25f;
            villagerRanks.Add((v,score));
        }
        if(distantUnits)return;
        int budget=mode==1?8:mode==2?16:32;
        if(villagerRanks.Count>budget)villagerRanks.Sort((a,b)=>{
            int c=a.score.CompareTo(b.score);
            return c!=0?c:a.unit.netId.CompareTo(b.unit.netId);
        });
        for(int i=0;i<Mathf.Min(villagerRanks.Count,budget);i++)detailedVillagers.Add(villagerRanks[i].unit);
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
        if(distantUnits)return;
        // Beyond the budget, keep each unit's animated, team-coloured overview art.
        int budget=mode==1?16:mode==2?32:64;
        if(soldierRanks.Count>budget)soldierRanks.Sort((a,b)=>{
            int c=a.score.CompareTo(b.score);
            return c!=0?c:a.unit.netId.CompareTo(b.unit.netId);
        });
        for(int i=0;i<Mathf.Min(soldierRanks.Count,budget);i++)detailedSoldiers.Add(soldierRanks[i].unit);
    }
    bool UseSprite(Component owner)=>distantUnits||
        (owner is Soldier soldier&&!detailedSoldiers.Contains(soldier))||
        (owner is Villager villager&&!detailedVillagers.Contains(villager));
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
        resourceInstances.Clear();rigBatches.Clear();
        unitBatches.Clear();activeSheets.Clear();
        nodeBatches.Clear();smallUnits.Clear();smallNodes.Clear();queuedUnits.Clear();
        iconNodes.Clear();assigned.Clear();assets.Clear();seen.Clear();stale.Clear();expired.Clear();
        batchesDirty=false;
        villagerRanks.Clear();detailedVillagers.Clear();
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
    static void DrawInstances(Camera camera,Mesh mesh,Material material,int submesh,List<Matrix4x4> transforms,int count,bool shadows=true){
        var rp=new RenderParams(material){
            camera=camera,layer=Layer,receiveShadows=true,
            shadowCastingMode=shadows?UnityEngine.Rendering.ShadowCastingMode.On:UnityEngine.Rendering.ShadowCastingMode.Off
        };
        for(int start=0;start<count;start+=250)
            Graphics.RenderMeshInstanced(rp,mesh,submesh,transforms,Mathf.Min(250,count-start),start);
    }

    // Rigid parts of the animated figures share meshes. Each pose still comes
    // from its own rig. Skinned parts, custom equipment and flashes render normally.
    readonly Dictionary<(Mesh mesh,Material material,bool shadows),List<Matrix4x4>> rigBatches=new();
    List<Matrix4x4> RigBatch(Mesh mesh,Material material,bool shadows){
        var key=(mesh,material,shadows);
        if(!rigBatches.TryGetValue(key,out var batch))rigBatches.Add(key,batch=new());
        return batch;
    }
    void DrawRigBatches(){
        foreach(var pair in rigBatches){
            var batch=pair.Value;
            if(batch.Count==0)continue;
            DrawInstances(view,pair.Key.mesh,pair.Key.material,0,batch,batch.Count,pair.Key.shadows);
            batch.Clear();
        }
    }

    // Resource props keep their initial pose in the regular proxy path too. Sample
    // one fitted model per species and reuse its parts across all visible cells.
    sealed class ResourceInstances
    {
        sealed class Part
        {
            public Mesh mesh;
            public Material[] materials;
            public Matrix4x4 local;
            public readonly List<Matrix4x4> transforms=new();
        }
        readonly List<Part> parts=new();
        readonly List<Vector2> cells=new();
        readonly List<int> visible=new();
        readonly List<Matrix4x4> drawMatrices=new();
        int layout,count;

        public static ResourceInstances Create(IslesView view,SpriteRenderer owner,string id){
            var prefab=view.Asset(id);
            if(!prefab)return null;
            var model=new Proxy(view,prefab,owner,id,1,1,null,null);
            try{
                model.Tick(view);
                var result=new ResourceInstances();
                var inverse=model.root.transform.worldToLocalMatrix;
                foreach(var renderer in model.root.GetComponentsInChildren<Renderer>()){
                    if(!renderer.enabled)continue;
                    if(renderer is not MeshRenderer||!renderer.TryGetComponent(out MeshFilter filter))return null;
                    var mesh=filter.sharedMesh;
                    var materials=renderer.sharedMaterials;
                    if(!mesh||materials.Length!=mesh.subMeshCount)return null;
                    foreach(var material in materials)if(!material||!material.enableInstancing)return null;
                    result.parts.Add(new Part{mesh=mesh,materials=materials,
                        local=inverse*renderer.transform.localToWorldMatrix});
                }
                return result.parts.Count>0?result:null;
            }finally{model.Dispose();}
        }

        public void Begin(int currentLayout){
            count=0;
            if(layout==currentLayout)return;
            layout=currentLayout;
            cells.Clear();
            foreach(var part in parts)part.transforms.Clear();
        }
        public void Add(IslesView view,Vector2 cell,ResourceType type){
            int index=count++;
            if(index<cells.Count&&cells[index]==cell)return;
            float jitter=Jitter(cell);
            Vector2 p=cell+Scatter(jitter);
            var matrix=Matrix4x4.TRS(XYZ(p,view.Height(p)),Quaternion.Euler(0,jitter*360,0),
                Vector3.one*Scale(type,jitter));
            if(index==cells.Count)cells.Add(cell);
            else cells[index]=cell;
            foreach(var part in parts){
                var transform=matrix*part.local;
                if(index==part.transforms.Count)part.transforms.Add(transform);
                else part.transforms[index]=transform;
            }
        }
        public void Draw(IslesView scene){
            // Unity culls an entire instance group together. Keep the 12-tile
            // prefetch ring cached but submit only models close to the viewport.
            if(count==0)return;
            visible.Clear();
            for(int i=0;i<count;i++)if(scene.OnScreen(cells[i],2f,5f))visible.Add(i);
            if(visible.Count==0)return;
            foreach(var part in parts){
                drawMatrices.Clear();
                foreach(int i in visible)drawMatrices.Add(part.transforms[i]);
                for(int i=0;i<part.materials.Length;i++)
                    DrawInstances(scene.view,part.mesh,part.materials[i],i,drawMatrices,visible.Count);
            }
        }
    }
    readonly Dictionary<string,ResourceInstances> resourceInstances=new();
    static string NodeModel(Vector2 p,ResourceType type){
        if(type==ResourceType.Wood&&Mathf.PerlinNoise(p.x*.32f+13,p.y*.32f+35)>.54f)return "Nadelbaum";
        return deposits[(int)type];
    }
    bool InstanceNode(SpriteRenderer owner,Vector2 p,ResourceType type){
        string id=NodeModel(p,type);
        if(!resourceInstances.TryGetValue(id,out var group)){
            group=ResourceInstances.Create(this,owner,id);
            resourceInstances.Add(id,group);
            group?.Begin(layoutHash);
        }
        if(group==null)return false;
        group.Add(this,p,type);
        return true;
    }
    void ShowNode(SpriteRenderer owner,Vector2 p,ResourceType type){
        if(proxies.ContainsKey(owner))return;
        string id=NodeModel(p,type);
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
            if(!owner||!animation.Ready||!(owner is Soldier soldier?SoldierVisible(soldier):animation.Visible)||(!ReferenceEquals(site,null)&&!site))continue;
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
            foreach(var group in resourceInstances.Values)group?.Draw(this);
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
