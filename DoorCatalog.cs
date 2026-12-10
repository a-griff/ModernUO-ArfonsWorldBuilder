using System;
using Server.Items;

namespace ModernUO.WorldBuilding;

internal static class DoorCatalog
{
    private static readonly (int ClosedArt, Func<DoorFacing, BaseDoor> Create)[] _swingingDoors =
    [
        (0x00E8, facing => new SecretStoneDoor1(facing)),
        (0x0314, facing => new SecretDungeonDoor(facing)),
        (0x0324, facing => new SecretStoneDoor2(facing)),
        (0x0334, facing => new SecretWoodenDoor(facing)),
        (0x0344, facing => new SecretLightWoodDoor(facing)),
        (0x0354, facing => new SecretStoneDoor3(facing)),
        (0x0675, facing => new MetalDoor(facing)),
        (0x0685, facing => new BarredMetalDoor(facing)),
        (0x0695, facing => new RattanDoor(facing)),
        (0x06A5, facing => new DarkWoodDoor(facing)),
        (0x06B5, facing => new MediumWoodDoor(facing)),
        (0x06C5, facing => new MetalDoor2(facing)),
        (0x06D5, facing => new LightWoodDoor(facing)),
        (0x06E5, facing => new StrongWoodDoor(facing)),
        (0x0824, facing => new IronGate(facing)),
        (0x0839, facing => new LightWoodGate(facing)),
        (0x084C, facing => new IronGateShort(facing)),
        (0x0866, facing => new DarkWoodGate(facing)),
        (0x1FED, facing => new BarredMetalDoor2(facing))
    ];

    public static bool Supports(int art) => art is 0x06F5 or 0x06F6 || FindDoor(art) >= 0;

    public static int ClosedArt(int art)
    {
        var index = FindDoor(art);
        if (index < 0)
        {
            return art;
        }

        var first = _swingingDoors[index].ClosedArt;
        return first + ((art - first) & ~1);
    }

    public static BaseDoor Create(int art)
    {
        switch (art)
        {
            case 0x06F5:
                return new PortcullisNS();
            case 0x06F6:
                return new PortcullisEW();
        }

        var (first, create) = _swingingDoors[FindDoor(art)];
        return create((DoorFacing)((art - first) / 2));
    }

    private static int FindDoor(int art)
    {
        for (var i = 0; i < _swingingDoors.Length; i++)
        {
            if ((uint)(art - _swingingDoors[i].ClosedArt) < 16)
            {
                return i;
            }
        }

        return -1;
    }
}
