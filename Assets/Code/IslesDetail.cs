using UnityEngine;
using System.Collections.Generic;

public sealed partial class IslesView
{
    const int DetailSize=8;
    sealed class Detail
    {
        public Mesh mesh;
        public MeshRenderer renderer;
        public bool dirty=true,crop;
        public Vector2Int key;
    }
    readonly Dictionary<Vector2Int,Detail> grassTiles=new(),cropTiles=new();
    readonly HashSet<Vector2Int> grassAreas=new(),cropAreas=new();
    readonly List<Vector2Int> evict=new();
    readonly Stack<Detail> spareTiles=new();
    readonly List<Detail> pending=new();
    readonly List<Vector3> points=new();
    readonly List<Color32> tint=new();
    readonly List<int> indices=new();
    bool showGrass,showWheat;
    int detailSeed;
    bool detailDirty=true;
    Vector2 detailCenter;
    float detailYaw,detailPitch,detailWidth,detailHeight;

    void InvalidateDetail(Vector2Int p){
        detailDirty=true;
        var min=Block(p-Vector2Int.one*3,DetailSize);
        var max=Block(p+Vector2Int.one*3,DetailSize);
        for(int x=min.x;x<=max.x;x++)for(int z=min.y;z<=max.y;z++){
            var key=new Vector2Int(x,z);
            if(grassTiles.TryGetValue(key,out var grass))grass.dirty=true;
            if(cropTiles.TryGetValue(key,out var crop))crop.dirty=true;
        }
    }
    void ClearDetail(){
        detailDirty=true;
        foreach(var tile in grassTiles.Values)Release(tile.mesh);
        foreach(var tile in cropTiles.Values)Release(tile.mesh);
        foreach(var tile in spareTiles)Release(tile.mesh);
        spareTiles.Clear();pending.Clear();grassTiles.Clear();cropTiles.Clear();
        grassAreas.Clear();cropAreas.Clear();showGrass=showWheat=false;
    }
    bool Lit(Vector2Int key){
        var start=key*DetailSize-origin;
        int n=radius*2+1;
        for(int z=Mathf.Max(0,start.y-2);z<=Mathf.Min(n-1,start.y+DetailSize+2);z++)
        for(int x=Mathf.Max(0,start.x-2);x<=Mathf.Min(n-1,start.x+DetailSize+2);x++)
            if(sight[z*n+x]>=51)return true;
        return false;
    }
    void CollectDetail(Dictionary<Vector2Int,Detail> tiles,HashSet<Vector2Int> areas,bool show,bool crop){
        evict.Clear();
        foreach(var pair in tiles){
            var tile=pair.Value;
            bool keep=show&&areas.Contains(pair.Key)&&OnScreen(TileCenter(pair.Key),DetailSize*2.5f);
            if(!keep){
                if(tile.renderer)tile.renderer.enabled=false;
                evict.Add(pair.Key);
                if(!tile.mesh)continue;
                if(spareTiles.Count<16)spareTiles.Push(tile);
                else{Release(tile.mesh);Release(tile.renderer.gameObject);}
            }else{
                bool visible=OnScreen(TileCenter(pair.Key),DetailSize+3)&&Lit(pair.Key);
                if(tile.renderer)tile.renderer.enabled=visible&&!tile.dirty&&tile.mesh.vertexCount!=0&&(!crop||!buildIconsActive);
                if(visible&&tile.dirty)pending.Add(tile);
            }
        }
        foreach(var key in evict)tiles.Remove(key);
        if(!show)return;
        foreach(var key in areas){
            if(!OnScreen(TileCenter(key),DetailSize+3)||tiles.ContainsKey(key)||!Lit(key))continue;
            var tile=spareTiles.Count>0?spareTiles.Pop():new Detail();
            tile.dirty=true;tile.key=key;tile.crop=crop;
            tiles.Add(key,tile);
            pending.Add(tile);
        }
    }
    static Vector2 TileCenter(Vector2Int key)=>(Vector2)(key*DetailSize)+Vector2.one*(DetailSize*.5f);
    void StreamDetail(){
        if(!showGrass&&!showWheat&&grassTiles.Count==0&&cropTiles.Count==0)return;
        float delta=(cameraCenter-detailCenter).magnitude+Mathf.Abs(detailWidth-halfWidth)+2*Mathf.Abs(detailHeight-halfHeight)
            +(halfWidth+2*halfHeight)*Mathf.Deg2Rad*(Mathf.Abs(Mathf.DeltaAngle(detailYaw,yaw))+2*Mathf.Abs(detailPitch-pitch));
        if(detailDirty||delta>2){
            detailDirty=false;detailCenter=cameraCenter;detailWidth=halfWidth;detailHeight=halfHeight;
            detailYaw=yaw;detailPitch=pitch;
            pending.Clear();
            CollectDetail(cropTiles,cropAreas,showWheat,true);
            CollectDetail(grassTiles,grassAreas,showGrass,false);
        }
        if(pending.Count==0)return;
        // Keep a short, nearest-first work queue. Ground colour remains while blades fill in.
        double until=Time.realtimeSinceStartupAsDouble+.0015;
        int made=0;
        while(pending.Count>0){
            int best=0;
            float cost=float.MaxValue;
            for(int i=0;i<pending.Count;i++){
                float d=(TileCenter(pending[i].key)-cameraCenter).sqrMagnitude;
                if(d<cost){best=i;cost=d;}
            }
            var tile=pending[best];
            int last=pending.Count-1;
            pending[best]=pending[last];pending.RemoveAt(last);
            bool crop=tile.crop;
            if(!tile.mesh){
                var go=Child("Vegetation");
                tile.mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
                go.AddComponent<MeshFilter>().sharedMesh=tile.mesh;
                tile.renderer=go.AddComponent<MeshRenderer>();
                tile.renderer.sharedMaterial=leaves;
                tile.renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            tile.renderer.name=crop?"Weizenfeld":"Wildflowers";
            points.Clear();tint.Clear();indices.Clear();tile.mesh.Clear();
            if(crop)GrowWheat(tile.key,detailSeed);
            else Plant(tile.key,detailSeed);
            if(points.Count>0){
                tile.mesh.SetVertices(points);tile.mesh.SetColors(tint);tile.mesh.SetTriangles(indices,0);
                var bounds=tile.mesh.bounds;
                bounds.Expand(.25f);tile.mesh.bounds=bounds;
            }
            tile.dirty=false;
            tile.renderer.enabled=points.Count>0&&(!crop||!buildIconsActive);
            if(Application.isPlaying&&(++made>=5||Time.realtimeSinceStartupAsDouble>=until))break;
        }
    }
}
