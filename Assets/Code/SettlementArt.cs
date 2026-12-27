using UnityEngine;

// The same atlas regions are used by the build menu, placement ghost and world.
public static class SettlementArt
{
    public enum Tile
    {
        Cottage, House, Store, Hall, Forester, Wheat, Pasture, Orchard,
        Quarry, Iron, Gold, Barracks, Tower, Pier, Crag, Summit,
        Sloop, Brig, Flagship
    }

    private static readonly Sprite[] sprites = new Sprite[(int)Tile.Flagship + 1];
    private static Sprite wallSprite;
    private static Sprite gateSprite;

    public static Sprite For(BuildingData data)
    {
        if (!data) return null;
        if (data.fortificationType == FortificationType.Wall)
            return wallSprite ? wallSprite : wallSprite = CreateFortificationSprite(false);
        if (data.fortificationType == FortificationType.Gate)
            return gateSprite ? gateSprite : gateSprite = CreateFortificationSprite(true);
        switch (data.buildingName)
        {
            case "Kleines Haus": return Get(Tile.Cottage);
            case "Großes Haus": return Get(Tile.House);
            case "Hauptlager": return Get(Tile.Hall);
            case "Lagerhaus": return Get(Tile.Store);
            case "Holzfällerhütte":
            case "Holzhütte": return Get(Tile.Forester);
            case "Farm": return Get(Tile.Wheat);
            case "Viehhof":
            case "Viehof": return Get(Tile.Pasture);
            case "Wüstenfruchtfarm": return Get(Tile.Orchard);
            case "Steinwerk": return Get(Tile.Quarry);
            case "Eisenmine":
            case "Eisenmiene": return Get(Tile.Iron);
            case "Goldmine":
            case "Goldmiene": return Get(Tile.Gold);
            case "Kaserne": return Get(Tile.Barracks);
            case "Turm": return Get(Tile.Tower);
            case "Steg": return Get(Tile.Pier);
            case "Small Ship": return Get(Tile.Sloop);
            case "Medium Ship": return Get(Tile.Brig);
            case "Big Ship":
            case "Large Ship": return Get(Tile.Flagship);
            default: return null;
        }
    }

    private static Sprite CreateFortificationSprite(bool gate)
    {
        const int size = 32;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (gate && x >= 8 && x < 24)
                {
                    pixels[y * size + x] = new Color32(131, 109, 78, (byte)(y % 5 == 0 ? 160 : 90));
                    continue;
                }

                int row = y / 6;
                bool mortar = y % 6 == 0 || (x + (row % 2) * 4) % 8 == 0;
                int shade = mortar ? 71 : 120 + ((x / 8 + row * 3) % 4) * 9;
                if (y < 3) shade -= 24;
                if (y >= 26 && (x % 8 < 5 || gate)) shade += 34;
                if (gate && (x == 7 || x == 24)) shade -= 18;
                pixels[y * size + x] = new Color32((byte)(shade + 8), (byte)shade, (byte)(shade - 9), 255);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f, size, 0, SpriteMeshType.FullRect);
    }

    public static Sprite Get(Tile tile)
    {
        int index = (int)tile;
        if (sprites[index]) return sprites[index];
        bool ship = index >= (int)Tile.Sloop;
        Texture2D tex = Resources.Load<Texture2D>(ship ? "Fleet" : "Settlement");
        if (!tex) return null;
        Rect rect;
        if (ship)
        {
            float center = tex.width * (index - (int)Tile.Sloop + .5f) / 3;
            rect = new Rect(Mathf.Round(center) - 168, 0, 336, tex.height);
        }
        else
        {
            float size = tex.width / 4f;
            float margin = tile == Tile.Cottage ? 34 : 5;
            rect = new Rect(Mathf.Round(index % 4 * size + margin),
                Mathf.Round((3 - index / 4) * size + margin),
                Mathf.Floor(size - 2*margin), Mathf.Floor(size - 2*margin));
        }
        var sprite = Sprite.Create(tex, rect, Vector2.one*.5f, rect.height, 0, SpriteMeshType.FullRect);
        sprite.name = tile.ToString();
        return sprites[index] = sprite;
    }
}
