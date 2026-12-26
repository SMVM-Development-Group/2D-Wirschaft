using System;
using UnityEngine;

public static class PierArt
{
    private const int Size = 96;
    private const int Left = 1, Right = 2, Bottom = 4, Top = 8;
    private static readonly Sprite[] sprites = new Sprite[16];

    public static Sprite ForCell(Vector2Int cell, Func<Vector2Int, bool> connected)
    {
        int mask = 0;
        if (connected(cell + Vector2Int.left)) mask |= Left;
        if (connected(cell + Vector2Int.right)) mask |= Right;
        if (connected(cell + Vector2Int.down)) mask |= Bottom;
        if (connected(cell + Vector2Int.up)) mask |= Top;
        if (!sprites[mask]) BuildAtlas();
        return sprites[mask];
    }

    private static void BuildAtlas()
    {
        var atlas = new Texture2D(Size * 4, Size * 4, TextureFormat.RGBA32, false)
        {
            name = "Connected pier decks",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int mask = 0; mask < sprites.Length; mask++)
            atlas.SetPixels32(mask % 4 * Size, mask / 4 * Size, Size, Size, DrawDeck(mask));
        atlas.Apply(false, true);
        for (int mask = 0; mask < sprites.Length; mask++)
        {
            var rect = new Rect(mask % 4 * Size, mask / 4 * Size, Size, Size);
            sprites[mask] = Sprite.Create(atlas, rect, Vector2.one * .5f, Size, 0, SpriteMeshType.FullRect);
            sprites[mask].name = $"Pier deck {mask}";
        }
    }

    private static Color32[] DrawDeck(int mask)
    {
        int minX = (mask & Left) != 0 ? 0 : 7;
        int maxX = (mask & Right) != 0 ? Size - 1 : Size - 8;
        int minY = (mask & Bottom) != 0 ? 0 : 7;
        int maxY = (mask & Top) != 0 ? Size - 1 : Size - 8;
        var pixels = new Color32[Size * Size];
        for (int y = minY; y <= maxY; y++)
        for (int x = minX; x <= maxX; x++)
        {
            // Repeat across cell boundaries so every connected edge meets matching boards.
            int row = y % 12;
            float grain = Mathf.Sin(2 * Mathf.PI * (x / 48f + y * .44f)) * .038f
                        + Mathf.Sin(2 * Mathf.PI * (x / 96f + y * .19f)) * .025f;
            float light = .81f + .18f * Mathf.Sin(y / 12 * 2.4f) + grain;
            if (row == 0) light *= .46f;
            if (row == 1) light *= 1.2f;
            int edge = Size;
            if (minX != 0) edge = Mathf.Min(edge, x - minX);
            if (minY != 0) edge = Mathf.Min(edge, y - minY);
            if (maxX != Size - 1) edge = Mathf.Min(edge, maxX - x);
            if (maxY != Size - 1) edge = Mathf.Min(edge, maxY - y);
            if (edge < 4) light *= edge == 0 ? .50f : .76f;
            pixels[y * Size + x] = new Color(.73f * light, .46f * light, .25f * light, 1);
        }

        if (minX != 0) Post(11, 48);
        if (maxX != Size - 1) Post(Size - 12, 48);
        if (minY != 0) Post(48, 11);
        if (maxY != Size - 1) Post(48, Size - 12);

        return pixels;

        void Post(int centerX, int centerY)
        {
            for (int dy = -9; dy <= 9; dy++)
            for (int dx = -9; dx <= 9; dx++)
            {
                int distance = dx * dx + dy * dy;
                if (distance > 81) continue;
                float shade = distance > 57 ? .48f : .92f + .10f * Mathf.Sin(distance * .27f) + (dy - dx) * .012f;
                pixels[(centerY + dy) * Size + centerX + dx] =
                    new Color(.76f * shade, .52f * shade, .29f * shade, 1);
            }
        }
    }
}
