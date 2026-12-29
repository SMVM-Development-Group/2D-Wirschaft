using UnityEngine;
using System.Collections.Generic;

// Static island topology. Only changed heights invalidate colliders, never camera motion.
public sealed partial class IslesView
{
    const int ShoreSize=32;
    static Vector2Int Block(Vector2Int p,int size) =>
        new Vector2Int(Mathf.FloorToInt((float)p.x/size),Mathf.FloorToInt((float)p.y/size));

    sealed class Shore
    {
        public readonly HashSet<Vector2Int> tiles=new();
        public Mesh mesh;
        public MeshCollider collider;
    }
    readonly Dictionary<Vector2Int,Shore> shores=new();
    readonly HashSet<Vector2Int> dirtyShores=new();
    readonly Dictionary<Vector2Int,float> pads=new(),nextPads=new();
    readonly List<Vector3> terrainPoints=new(),terrainNormals=new();
    readonly List<int> terrainIndices=new();
    readonly Dictionary<Vector2Int,int> terrainVertices=new();

    void AddTile(Vector2Int p){
        var key=Block(p,ShoreSize);
        if(!shores.TryGetValue(key,out var chunk)){
            var go=Child("Shore");
            chunk=new Shore{mesh=new Mesh{name="Shore "+key}};
            go.AddComponent<MeshFilter>().sharedMesh=chunk.mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial=ground;
            chunk.collider=go.AddComponent<MeshCollider>();
            shores.Add(key,chunk);
            dirtyShores.Add(key);
        }
        chunk.tiles.Add(p);
    }
    void Dirt(Vector2Int p){
        // Neighbours share normals. Also refresh blades whose roots straddle the edge.
        var lo=Block(p-Vector2Int.one*2,ShoreSize);
        var hi=Block(p+Vector2Int.one,ShoreSize);
        for(int z=lo.y;z<=hi.y;z++)for(int x=lo.x;x<=hi.x;x++)
            dirtyShores.Add(new Vector2Int(x,z));
        InvalidateDetail(p);
    }
    void ResourceChanged(Vector2Int p){
        heights.Remove(p);
        Dirt(p);
    }
    void RefitLand(){
        if(shores.Count==0){
            foreach(var pos in IslandManager.GetAllLandCells()){
                if(IslandManager.IsLake(pos))continue;
                var cell=Vector2Int.RoundToInt(pos);
                AddTile(cell);AddTile(cell-Vector2Int.right);AddTile(cell-Vector2Int.up);AddTile(cell-Vector2Int.one);
            }
        }
        foreach(var old in pads)
            if(!nextPads.TryGetValue(old.Key,out var value)||old.Value!=value){
                heights.Remove(old.Key);Dirt(old.Key);
            }
        foreach(var entry in nextPads){
            if(!pads.TryGetValue(entry.Key,out var oldHeight)||oldHeight!=entry.Value)Dirt(entry.Key);
            heights[entry.Key]=entry.Value;
        }
        pads.Clear();
        foreach(var entry in nextPads)pads.Add(entry.Key,entry.Value);
        foreach(var key in dirtyShores)if(shores.TryGetValue(key,out var chunk))RebuildShore(chunk);
        dirtyShores.Clear();
    }
    float CachedHeight(Vector2Int p){
        if(!heights.TryGetValue(p,out float h))heights[p]=h=Base(p);
        return h;
    }
    int ShoreVertex(Vector2Int p){
        if(terrainVertices.TryGetValue(p,out int index))return index;
        index=terrainPoints.Count;
        terrainVertices.Add(p,index);
        terrainPoints.Add(XYZ(p,CachedHeight(p)));
        // Average the slopes of the six incident triangles, including across chunk seams.
        float dx=CachedHeight(p+Vector2Int.right)-CachedHeight(p+Vector2Int.left);
        float dz=CachedHeight(p+Vector2Int.up)-CachedHeight(p+Vector2Int.down);
        var diagonal=new Vector2Int(1,-1);
        float cross=CachedHeight(p+diagonal)-CachedHeight(p-diagonal);
        terrainNormals.Add(new Vector3(-2*dx-dz-cross,6,-dx-2*dz+cross).normalized);
        return index;
    }
    void RebuildShore(Shore chunk){
        terrainPoints.Clear();terrainNormals.Clear();terrainIndices.Clear();terrainVertices.Clear();
        foreach(var p in chunk.tiles){
            int a=ShoreVertex(p),b=ShoreVertex(p+Vector2Int.up),c=ShoreVertex(p+Vector2Int.right),d=ShoreVertex(p+Vector2Int.one);
            terrainIndices.Add(a);terrainIndices.Add(b);terrainIndices.Add(c);
            terrainIndices.Add(c);terrainIndices.Add(b);terrainIndices.Add(d);
        }
        chunk.collider.sharedMesh=null;
        chunk.mesh.Clear();
        chunk.mesh.SetVertices(terrainPoints);chunk.mesh.SetNormals(terrainNormals);
        chunk.mesh.SetTriangles(terrainIndices,0);
        chunk.collider.sharedMesh=chunk.mesh;
    }
    float TerrainDistance(Ray ray,float seaDistance){
        // Base and foundations are below 2.1. Test the complete ray segment above water,
        // including both sides of any block boundary, and keep the nearest positive hit.
        Vector3 bottom=ray.GetPoint(seaDistance);
        Vector3 top=ray.GetPoint(Mathf.Max(0,seaDistance-3f/Mathf.Max(.001f,-ray.direction.y)));
        var min=Vector3.Min(bottom,top)-Vector3.one*.001f;
        var max=Vector3.Max(bottom,top)+Vector3.one*.001f;
        float distance=seaDistance;
        for(int z=Mathf.FloorToInt(min.z/ShoreSize);z<=Mathf.FloorToInt(max.z/ShoreSize);z++)
        for(int x=Mathf.FloorToInt(min.x/ShoreSize);x<=Mathf.FloorToInt(max.x/ShoreSize);x++)
            if(shores.TryGetValue(new Vector2Int(x,z),out var chunk)&&chunk.collider.Raycast(ray,out var hit,distance))
                distance=hit.distance;
        return distance;
    }
    void ClearLand(){
        IslandManager.ReliefChanged-=ResourceChanged;
        foreach(var chunk in shores.Values)Release(chunk.mesh);
        shores.Clear();dirtyShores.Clear();pads.Clear();nextPads.Clear();
    }
}
