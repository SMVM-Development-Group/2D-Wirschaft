using UnityEngine;

// One shared atlas. Drawing uses local seeds so it never consumes map RNG.
internal static class IslandArt
{
    const int N = 64;
    static readonly Sprite[] tiles = new Sprite[32];
    public static Sprite Deposit(ResourceType type, int phase) => Tile((int)type * 4 + phase);
    public static Sprite Fence => Tile(28);
    public static Sprite Dust => Tile(29);

    static Sprite Tile(int index)
    {
        if (tiles[index]) return tiles[index];
        var atlas = new Texture2D(8*N, 4*N, TextureFormat.RGBA32, false)
            { name = "Island life", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        for (int i = 0; i < tiles.Length; i++)
        {
            var tile = new Canvas(i);
            if (i < 28) tile.Land((ResourceType)(i/4), i%4);
            else if (i == 28) tile.Barricade();
            else if (i == 29) tile.Cloud();
            atlas.SetPixels32(i%8*N, i/8*N, N, N, tile.pixels);
        }
        atlas.Apply(false,true);
        for (int i=0; i<tiles.Length; i++)
            tiles[i] = Sprite.Create(atlas,new Rect(i%8*N,i/8*N,N,N),Vector2.one*.5f,N,0,SpriteMeshType.FullRect);
        return tiles[index];
    }

    sealed class Canvas
    {
        public readonly Color32[] pixels = new Color32[N*N];
        readonly System.Random rng;
        public Canvas(int seed) { rng = new System.Random(seed); }
        const int Ink=0x291e24, Leather=0x754028, Gold=0xefad44, Light=0xe6f4f3;
        void Dot(int x,int y,int c,byte a=255)
        {
            if ((uint)x<N && (uint)y<N) pixels[x+y*N]=new Color32((byte)(c>>16),(byte)(c>>8),(byte)c,a);
        }
        void Oval(int x,int y,int w,int h,int c,byte a=255)
        {
            for(int j=-h;j<=h;j++)
            for(int i=-w;i<=w;i++)
                if(i*i*h*h+j*j*w*w<=w*w*h*h) Dot(x+i,y+j,c,a);
        }
        void Line(int x,int y,int u,int v,int r,int c)
        {
            int steps = Mathf.Max(1,Mathf.Max(Mathf.Abs(x-u),Mathf.Abs(y-v)));
            for(int i=0;i<=steps;i++) Oval(x+(u-x)*i/steps,y+(v-y)*i/steps,r,r,c);
        }
        public void Land(ResourceType type,int phase)
        {
            Oval(33,21,28,12,0x151d15,95);
            if(type==ResourceType.Wheat)
            {
                for(int y=7;y<55;y++)
                for(int x=3;x<61;x++)
                    Dot(x,y,(x+y/4)%10<3?0x543520:0x976438);
                for(int y=51;y>5;y-=5)
                for(int x=7;x<60;x+=10)
                {
                    int u=x+5-y/4%10;
                    for(int i=-2;i<=2;i++)
                    {
                        int h=y+rng.Next(5,11);
                        Line(u+i,y,u+i+1,h,0,0xbaa337);
                        Oval(u+i+1,h,1,2,i<0?0xffdc69:0xd49729);
                    }
                }
            }
            else if(type==ResourceType.Animal)
            {
                int nod = phase==2?7:phase==0?0:3;
                for(int x=17;x<=41;x+=8) Line(x,28,x-1,15,2,Ink);
                Oval(28,32,21,13,Ink);
                Oval(28,33,20,11,0xd4bea0);
                for(int i=0;i<6;i++) Oval(14+i*5,36+(i%2)*2,6,6,0xffefd0);
                Oval(47,32-nod,8,9,0x48302a);
                Oval(42,38-nod,5,2,Ink);
                Oval(51,34-nod,1,1,Light);
                Oval(51,26-nod,5,3,0xbf8467);
            }
            else if(type==ResourceType.Fruit)
            {
                for(int i=0;i<24;i++)
                {
                    int x=rng.Next(13,52), y=rng.Next(19,46);
                    Oval(x,y,10,9,0x153f29);
                    Oval(x-1,y+3,8,6,0x418233);
                    Oval(x-3,y+6,4,2,0x98b73d);
                }
                for(int i=0;i<12;i++)
                {
                    int x=rng.Next(12,53), y=rng.Next(21,46);
                    Oval(x,y,3,3,0x822536);
                    Oval(x-1,y+1,2,2,0xff6040);
                }
            }
            else
            {
                for(int i=0;i<6;i++)
                {
                    int x=rng.Next(14,50), y=41-i*4;
                    Oval(x,y,13,10,0x373439);
                    Oval(x-1,y+2,11,8,0x6a6561);
                    Oval(x-4,y+5,7,4,0xa39c89);
                    if(type!=ResourceType.Stone)
                        Line(x-3,y+4,x+4,y-2,1,type==ResourceType.Gold?Gold:0x98452c);
                }
            }
        }
        public void Barricade()
        {
            for(int y=2;y<62;y++)
            for(int x=2;x<62;x++)
            {
                int edge=Mathf.Min(Mathf.Min(x,63-x),Mathf.Min(y,63-y));
                if(edge<8) Dot(x,y,edge==2||edge==7?Ink:((x+y)/6%2==0?Gold:Leather));
                else Dot(x,y,0x503321,100);
            }
            foreach(int x in new[]{5,58})
            foreach(int y in new[]{5,58}) { Oval(x,y,5,5,Ink); Oval(x,y+1,4,3,0xcb9058); }
        }
        public void Cloud()
        {
            for(int y=0;y<N;y++)
            for(int x=0;x<N;x++)
            {
                float n=Mathf.PerlinNoise(x*.11f,y*.11f);
                float r=Mathf.Sqrt((x-32)*(x-32)+(y-32)*(y-32));
                float a=Mathf.Clamp01((26+5*n-r)*.18f);
                int l = Mathf.Clamp((int)(149 + y * .86f + 42 * n), 25, 255);
                Dot(x, y, (l << 16) + ((l - 9) << 8) + (l - 25), (byte)(255 * a));
            }
        }
    }
}