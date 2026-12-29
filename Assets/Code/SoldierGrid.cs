using System.Collections.Generic;
using UnityEngine;

// Main-thread broad phase. Membership follows ActiveSoldiers and movement within the
// current frame. The exact combat and separation checks stay with the caller.
internal static class SoldierGrid
{
    const float CellSize = 3f;
    static int frame = -1;
    static readonly Dictionary<Vector2Int,List<Soldier>> cells = new();
    static readonly Stack<List<Soldier>> spare = new();
    static readonly List<Soldier> matches = new();
    // Keep the delegate itself alive too. List.Sort(IComparer) can create
    // a new comparison delegate on each invocation in managed runtimes.
    static readonly System.Comparison<Soldier> order = (a,b)=>a.gridOrder.CompareTo(b.gridOrder);

    static Vector2Int Cell(Vector2 p) =>
        new Vector2Int(Mathf.FloorToInt(p.x/CellSize),Mathf.FloorToInt(p.y/CellSize));

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset(){
        cells.Clear();spare.Clear();matches.Clear();frame=-1;
    }
    internal static void Added() => frame=-1;
    internal static void Removed(Soldier unit){
        if(Soldier.ActiveSoldiers.Count==0){Reset();return;}
        if(frame==Time.frameCount&&cells.TryGetValue(Cell(unit.gridPosition),out var list))list.Remove(unit);
    }
    static void Insert(Soldier unit,Vector2Int key){
        if(!cells.TryGetValue(key,out var list)){
            list=spare.Count>0?spare.Pop():new List<Soldier>(8);
            cells.Add(key,list);
        }
        list.Add(unit);
    }
    internal static void Moved(Soldier unit,Vector2 p){
        if(frame!=Time.frameCount)return;
        var before=Cell(unit.gridPosition);
        var after=Cell(p);
        unit.gridPosition=p;
        if(before==after)return;
        if(cells.TryGetValue(before,out var list)&&list.Remove(unit))Insert(unit,after);
    }
    static void Rebuild(){
        foreach(var list in cells.Values){list.Clear();spare.Push(list);}
        cells.Clear();
        var army=Soldier.ActiveSoldiers;
        for(int i=0;i<army.Count;i++){
            var unit=army[i];
            if(!unit)continue;
            unit.gridOrder=i;unit.gridPosition=unit.Position2D;
            Insert(unit,Cell(unit.gridPosition));
        }
        frame=Time.frameCount;
    }
    // Borrowed until the next query. No callbacks or nested queries during consumption.
    // Restore the original order for tied targets, push accumulation and random overlap kicks.
    internal static List<Soldier> Nearby(Vector2 p,float radius,bool enemiesOnly=false,int owner=0){
        var army=Soldier.ActiveSoldiers;
        if(army.Count<24)return army;
        var pad=Vector2.one*(Mathf.Abs(radius)+.001f);
        var lo=Cell(p-pad);var hi=Cell(p+pad);
        if((long)(hi.x-lo.x+1)*(hi.y-lo.y+1)>army.Count)return army;
        if(frame!=Time.frameCount)Rebuild();
        matches.Clear();
        float limit=radius*radius;
        for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++){
            if(!cells.TryGetValue(new Vector2Int(x,y),out var list))continue;
            if(list.Count>army.Count/2)return army;
            for(int i=0;i<list.Count;i++){
                var unit=list[i];
                if(enemiesOnly&&unit.ownerActorNumber==owner)continue;
                if((unit.gridPosition-p).sqrMagnitude<=limit)matches.Add(unit);
            }
        }
        if(matches.Count>army.Count/2)return army;
        // Most small separation queries already follow registration order.
        for(int i=1;i<matches.Count;i++){
            if(matches[i-1].gridOrder<=matches[i].gridOrder)continue;
            if(matches.Count>16){matches.Sort(order);break;}
            var item=matches[i];
            int j=i;
            do {matches[j]=matches[j-1];j--;}
            while(j>0&&matches[j-1].gridOrder>item.gridOrder);
            matches[j]=item;
        }
        return matches;
    }
}
