using System.Collections.Generic;
using UnityEngine;

public sealed partial class IslesView
{
    // One dynamic mesh for the opaque bars and pips, one for ground rings.
    // Positions are world space so depth testing still hides markers behind terrain.
    sealed class Markers
    {
        readonly Mesh mesh;
        readonly Material mat;
        readonly List<Vector3> corners=new();
        readonly List<Color> colors=new();
        readonly List<Vector2> uv=new();
        readonly List<int> faces=new();
        readonly bool rings;
        readonly bool linear=QualitySettings.activeColorSpace==ColorSpace.Linear;

        public Markers(Shader shader,bool rings){
            this.rings=rings;
            mesh=new Mesh{name=rings?"Army rings":"Army bars",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.MarkDynamic();
            mat=new Material(shader){renderQueue=rings?3100:2010};
            mat.SetInt("_Depth",rings?0:1);
            mat.SetFloat("_Ring",rings?1:0);
        }
        public void Clear(){corners.Clear();colors.Clear();uv.Clear();faces.Clear();}
        public void Dispose(){Release(mesh);Release(mat);}
        public void Bar(Vector3 p,Quaternion rotation,float width,float height,Color color){
            Add(p,rotation*Vector3.right*(.5f*width),rotation*Vector3.up*(.5f*height),color);
        }
        public void Ring(Vector3 center,float radius,Color color){
            Add(center,Vector3.right*radius,Vector3.forward*radius,color);
        }
        void Add(Vector3 p,Vector3 x,Vector3 y,Color color){
            int i=corners.Count;
            corners.Add(p-x-y);corners.Add(p+x-y);corners.Add(p+x+y);corners.Add(p-x+y);
            if(!rings)color.a=1;
            if(linear)color=color.linear;
            colors.Add(color);colors.Add(color);colors.Add(color);colors.Add(color);
            uv.Add(new Vector2(-1,-1));uv.Add(new Vector2(1,-1));uv.Add(new Vector2(1,1));uv.Add(new Vector2(-1,1));
            faces.Add(i);faces.Add(i+1);faces.Add(i+2);faces.Add(i);faces.Add(i+2);faces.Add(i+3);
        }
        public void Submit(Camera camera){
            if(corners.Count==0)return;
            mesh.Clear();
            mesh.SetVertices(corners);mesh.SetColors(colors);mesh.SetUVs(0,uv);mesh.SetTriangles(faces,0);
            Graphics.DrawMesh(mesh,Matrix4x4.identity,mat,Layer,camera,0,null,
                UnityEngine.Rendering.ShadowCastingMode.Off,false);
        }
    }
    Markers bars3D,rings3D;
}
