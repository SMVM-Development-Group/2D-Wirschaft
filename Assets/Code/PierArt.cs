using System;
using UnityEngine;

public static class PierArt
{
    private const int Size = 96;
    private const int Left = 1, Right = 2, Bottom = 4, Top = 8;
    private const int Reach = 44, Stride = Size + 2 * Reach;
    private static readonly Sprite[] sprites = new Sprite[256];
    private static Texture2D atlas;

    internal static int ShoreMask(Vector2Int cell)
    {
        int mask = 0;
        if (IslandManager.IsLand(cell + Vector2Int.left)) mask |= Left;
        if (IslandManager.IsLand(cell + Vector2Int.right)) mask |= Right;
        if (IslandManager.IsLand(cell + Vector2Int.down)) mask |= Bottom;
        if (IslandManager.IsLand(cell + Vector2Int.up)) mask |= Top;
        return mask;
    }

    // Extend only towards land. The opposite edge stays on the original grid line.
    internal static void ShoreFit(int shore, out Vector2 offset, out Vector2 size)
    {
        float half = Reach / (2f * Size);
        float left = (shore & Left) != 0 ? half : 0;
        float right = (shore & Right) != 0 ? half : 0;
        float bottom = (shore & Bottom) != 0 ? half : 0;
        float top = (shore & Top) != 0 ? half : 0;
        offset = new Vector2(right - left, top - bottom);
        size = new Vector2(1 + 2 * (left + right), 1 + 2 * (top + bottom));
    }

    public static Sprite ForCell(Vector2Int cell, Func<Vector2Int, bool> connected)
    {
        int mask = 0;
        if (connected(cell + Vector2Int.left)) mask |= Left;
        if (connected(cell + Vector2Int.right)) mask |= Right;
        if (connected(cell + Vector2Int.down)) mask |= Bottom;
        if (connected(cell + Vector2Int.up)) mask |= Top;
        int shore = ShoreMask(cell) & mask;
        int key = mask | (shore << 4);
        if (sprites[key]) return sprites[key];
        if (!atlas) BuildAtlas();
        int x = (shore & Left) != 0 ? Reach : 0;
        int y = (shore & Bottom) != 0 ? Reach : 0;
        int w = Size + x + ((shore & Right) != 0 ? Reach : 0);
        int h = Size + y + ((shore & Top) != 0 ? Reach : 0);
        var rect = new Rect(mask % 4 * Stride + Reach - x, mask / 4 * Stride + Reach - y, w, h);
        var pivot = new Vector2((Size * .5f + x) / w, (Size * .5f + y) / h);
        sprites[key] = Sprite.Create(atlas, rect, pivot, Size, 0, SpriteMeshType.FullRect);
        sprites[key].name = $"Pier deck {mask} shore {shore}";
        return sprites[key];
    }

    private static void BuildAtlas()
    {
        atlas = new Texture2D(Stride * 4, Stride * 4, TextureFormat.RGBA32, false)
        {
            name = "Connected pier decks",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int mask = 0; mask < 16; mask++)
            atlas.SetPixels32(mask % 4 * Stride, mask / 4 * Stride, Stride, Stride, DrawDeck(mask));
        atlas.Apply(false, true);
    }

    private static Color32[] DrawDeck(int mask)
    {
        int minX = (mask & Left) != 0 ? 0 : 7;
        int maxX = (mask & Right) != 0 ? Size - 1 : Size - 8;
        int minY = (mask & Bottom) != 0 ? 0 : 7;
        int maxY = (mask & Top) != 0 ? Size - 1 : Size - 8;
        var pixels = new Color32[Stride * Stride];
        for (int y = minY == 0 ? -Reach : minY; y <= (maxY == Size - 1 ? maxY + Reach : maxY); y++)
        for (int x = minX == 0 ? -Reach : minX; x <= (maxX == Size - 1 ? maxX + Reach : maxX); x++)
        {
            // Repeat across cell boundaries so every connected edge meets matching boards.
            int row = (y + Size) % 12;
            int board = (y + Size) / 12 - Size / 12;
            float grain = Mathf.Sin(2 * Mathf.PI * (x / 48f + y * .44f)) * .038f
                        + Mathf.Sin(2 * Mathf.PI * (x / 96f + y * .19f)) * .025f;
            float light = .81f + .18f * Mathf.Sin(board * 2.4f) + grain;
            if (row == 0) light *= .46f;
            if (row == 1) light *= 1.2f;
            int edge = Size;
            if (minX != 0) edge = Mathf.Min(edge, x - minX);
            if (minY != 0) edge = Mathf.Min(edge, y - minY);
            if (maxX != Size - 1) edge = Mathf.Min(edge, maxX - x);
            if (maxY != Size - 1) edge = Mathf.Min(edge, maxY - y);
            // Staggered board joints, inset wrought iron nails and raised edge beams.
            int seam = (x + Size + (board & 1) * 24) % 48;
            if (seam == 0) light *= .48f;
            if (seam == 1 || edge == 4) light *= 1.22f;
            if ((seam == 4 || seam == 44) && (row == 3 || row == 9))
            {
                pixels[(y + Reach) * Stride + x + Reach] = new Color32(47, 42, 37, 255);
                continue;
            }
            if (edge < 4) light *= edge == 0 ? .50f : .76f;
            pixels[(y + Reach) * Stride + x + Reach] = new Color(.73f * light, .46f * light, .25f * light, 1);
        }

        if (minX != 0) Rail(true, 11, 1);
        if (maxX != Size - 1) Rail(true, Size - 12, -1);
        if (minY != 0) Rail(false, 11, 1);
        if (maxY != Size - 1) Rail(false, Size - 12, -1);
        // A shared corner post replaces overlapping ends on exposed corners.
        for (int x = 11; x <= 84; x += 73)
        for (int y = 11; y <= 84; y += 73)
        {
            bool openX = x == 11 ? minX != 0 : maxX != Size - 1;
            bool openY = y == 11 ? minY != 0 : maxY != Size - 1;
            if (openX || openY) Post(x,y);
        }
        return pixels;

        // Only exposed sides get a rope. Connected boards stay clear at bends and crossings.
        void Rail(bool vertical, int edge, int inward)
        {
            for (int i = 11; i <= 84; i++)
            {
                float t = (i - 11) / 73f;
                int curve = edge + inward * Mathf.RoundToInt(23 * t * (1 - t));
                for (int d = -2; d <= 3; d++)
                {
                    int x = vertical ? curve + d : i;
                    int y = vertical ? i : curve - d;
                    pixels[(y + Reach) * Stride + x + Reach] = d == 3 || d == -2 ? new Color32(68, 42, 26, 255)
                        : (i + d) % 5 == 0 ? new Color32(157, 107, 54, 255)
                        : d < 1 ? new Color32(245, 204, 129, 255) : new Color32(198, 143, 74, 255);
                }
            }
        }

        void Post(int centerX, int centerY)
        {
            for (int dy = -9; dy <= 9; dy++)
            for (int dx = -9; dx <= 9; dx++)
            {
                int distance = dx * dx + dy * dy;
                if (distance > 81) continue;
                float shade = distance > 57 ? .48f : .92f + .10f * Mathf.Sin(distance * .27f) + (dy - dx) * .012f;
                if (distance > 29 && distance < 50)
                {
                    pixels[(centerY + dy + Reach) * Stride + centerX + dx + Reach] = dy > dx
                        ? new Color32(126, 138, 139, 255) : new Color32(53, 57, 64, 255);
                    continue;
                }
                if (distance <= 6) shade *= .62f;
                pixels[(centerY + dy + Reach) * Stride + centerX + dx + Reach] =
                    new Color(.76f * shade, .52f * shade, .29f * shade, 1);
            }
        }
    }
}
