using System;
using System.Collections.Generic;
using Server;
using Server.Items;

namespace ModernUO.WorldBuilding;

internal static class PlacementCollision
{
    private const int DefaultTreeHeight = 20;
    private const int DefaultRockHeight = 5;
    private const TileFlag SolidFlags = TileFlag.Surface | TileFlag.Impassable | TileFlag.Wall | TileFlag.Roof | TileFlag.Door;

    public static bool CanPlace(Map map, Point3D location, int art, HashSet<Item> sameBuilding = null) =>
        CanOccupy(map, location, Math.Max(1, TileData.ItemTable[art].CalcHeight), art, sameBuilding);

    public static bool CanSpawn(Map map, Point3D location) =>
        CanOccupy(map, location, 16, -1, null) && map.CanSpawnMobile(location);

    private static bool CanOccupy(Map map, Point3D location, int height, int art, HashSet<Item> sameBuilding)
    {
        if (map == null || map == Map.Internal || (uint)location.X >= (uint)map.Width ||
            (uint)location.Y >= (uint)map.Height || location.Z is < sbyte.MinValue or > sbyte.MaxValue)
        {
            return false;
        }

        var x = location.X;
        var y = location.Y;
        var bottom = location.Z;
        var itemTable = TileData.ItemTable;
        var top = bottom + height;

        var land = map.Tiles.GetLandTile(x, y);
        if ((TileData.LandTable[land.ID & TileData.MaxLandValue].Flags & TileFlag.Impassable) != 0)
        {
            map.GetAverageZ(x, y, out var lowZ, out var averageZ, out _);
            if (averageZ > bottom && top > lowZ)
            {
                return false;
            }
        }

        foreach (var tile in map.Tiles.GetStaticAndMultiTiles(x, y))
        {
            var tileArt = tile.ID & TileData.MaxItemValue;
            if (Overlaps(itemTable[tileArt], tile.Z, bottom, top, tileArt == art))
            {
                return false;
            }
        }

        foreach (var item in map.GetItemsAt(x, y))
        {
            if (item is BaseMulti || (uint)item.ItemID >= (uint)itemTable.Length ||
                sameBuilding?.Contains(item) == true)
            {
                continue;
            }

            if (Overlaps(item.ItemData, item.Z, bottom, top, item.ItemID == art, item.BlocksFit))
            {
                return false;
            }
        }

        foreach (var mobile in map.GetMobilesAt(x, y))
        {
            if ((mobile.AccessLevel == AccessLevel.Player || !mobile.Hidden) && mobile.Z + 16 > bottom && top > mobile.Z)
            {
                return false;
            }
        }

        return true;
    }

    private static bool Overlaps(ItemData data, int existingZ, int bottom, int top, bool sameArt, bool blocksFit = false)
    {
        if (existingZ >= top)
        {
            return false;
        }

        if (sameArt && existingZ == bottom)
        {
            return true;
        }

        if (existingZ + Math.Max(DefaultTreeHeight, data.Height) < bottom)
        {
            return false;
        }

        var naturalHeight = NaturalHeight(data);
        if (naturalHeight > 0 && existingZ + naturalHeight >= bottom)
        {
            return true;
        }

        // Zero-height floor art can support walls and furniture at its own Z.
        var height = data.Impassable || blocksFit ? Math.Max(1, data.CalcHeight) : data.CalcHeight;
        return ((data.Flags & SolidFlags) != 0 || blocksFit) && existingZ + height > bottom;
    }

    private static int NaturalHeight(ItemData data)
    {
        if ((data.Flags & TileFlag.Foliage) != 0 && data.Height > 0)
        {
            return data.Height;
        }

        var name = data.Name.AsSpan();
        foreach (var word in name.Split(' '))
        {
            var token = name[word];
            if (token.Equals("tree", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("trees", StringComparison.OrdinalIgnoreCase))
            {
                return data.Height > 0 ? data.Height : DefaultTreeHeight;
            }

            if (token.Equals("stump", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("rock", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("rocks", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("boulder", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("boulders", StringComparison.OrdinalIgnoreCase))
            {
                return data.Height > 0 ? data.Height : DefaultRockHeight;
            }
        }

        return 0;
    }
}
