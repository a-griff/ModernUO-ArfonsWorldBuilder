using System;
using Server;
using Server.Items;

namespace ModernUO.WorldBuilding;

internal static class InteractiveFurnishings
{
    private static Func<Container> ContainerFactory(int art) => art switch
    {
        0x0990           => () => new Basket(),
        0x09A8 or 0x0E80 => () => new MetalBox(),
        0x09A9 or 0x0E7E => () => new SmallCrate(),
        0x09AA or 0x0E7D => () => new WoodenBox(),
        0x09AB or 0x0E7C => () => new MetalChest(),
        0x0A2C or 0x0A34 => () => new Drawer(),
        0x0A30 or 0x0A38 => () => new FancyDrawer(),
        0x0A4D or 0x0A51 => () => new FancyArmoire(),
        0x0A4F or 0x0A53 => () => new Armoire(),
        >= 0x0A97 and <= 0x0A9C => () => new FullBookcase(),
        0x0A9D or 0x0A9E => () => new EmptyBookcase(),
        0x0E3C or 0x0E3D => () => new LargeCrate(),
        0x0E3E or 0x0E3F => () => new MediumCrate(),
        0x0E40 or 0x0E41 => () => new MetalGoldenChest(),
        0x0E42 or 0x0E43 => () => new WoodenChest(),
        0x0E76           => () => new Bag(),
        0x0E77           => () => new Barrel(),
        0x0E7A           => () => new PicnicBasket(),
        0x0E7F           => () => new Keg(),
        0x280B or 0x280C => () => new PlainWoodenChest(),
        0x280D or 0x280E => () => new OrnateWoodenChest(),
        0x280F or 0x2810 => () => new GildedWoodenChest(),
        0x2811 or 0x2812 => () => new WoodenFootLocker(),
        0x2813 or 0x2814 => () => new FinishedWoodenChest(),
        _                => null
    };

    private static (int Unlit, Func<BaseLight> Create) LightFactory(int art) => art switch
    {
        0x09FB or 0x09FD => (0x09FB, () => new WallSconce()),
        0x0A00 or 0x0A02 => (0x0A00, () => new WallSconce { Light = LightType.NorthBig }),
        0x0A05 or 0x0A07 => (0x0A05, () => new WallTorch()),
        0x0A0A or 0x0A0C => (0x0A0A, () => new WallTorch { Light = LightType.NorthBig }),
        0x0A0F or 0x0A28 => (0x0A28, () => new Candle()),
        0x0A12 or 0x0F6B => (0x0F6B, () => new Torch()),
        0x0A1A or 0x0A1D => (0x0A1D, () => new HangingLantern()),
        0x0A22 or 0x0A25 => (0x0A25, () => new Lantern()),
        0x0A26 or 0x0B1A => (0x0A26, () => new CandleLarge()),
        0x0A27 or 0x0B1D => (0x0A27, () => new Candelabra()),
        0x0A29 or 0x0B26 => (0x0A29, () => new CandelabraStand()),
        0x0B20 or 0x0B21 => (0x0B21, () => new LampPost1()),
        0x0B22 or 0x0B23 => (0x0B23, () => new LampPost2()),
        0x0B24 or 0x0B25 => (0x0B25, () => new LampPost3()),
        0x142C or 0x142F => (0x142F, () => new CandleShort()),
        0x1430 or 0x1433 => (0x1433, () => new CandleLong()),
        0x1849 or 0x184A => (0x1849, () => new HeatingStand()),
        0x1857 or 0x1858 => (0x1857, () => new CandleSkull()),
        0x24BB or 0x24BC => (0x24BC, () => new ShojiLantern()),
        0x24BD or 0x24BE => (0x24BE, () => new PaperLantern()),
        0x24C1 or 0x24C2 => (0x24C2, () => new RedHangingLantern()),
        0x24C3 or 0x24C4 => (0x24C4, () => new RedHangingLantern()),
        0x24C5 or 0x24C6 => (0x24C6, () => new WhiteHangingLantern()),
        0x24C7 or 0x24C8 => (0x24C8, () => new WhiteHangingLantern()),
        0x24C9 or 0x24CA => (0x24CA, () => new RoundPaperLantern()),
        _                => default
    };

    public static bool Supports(int art) => ContainerFactory(art) != null || LightFactory(art).Create != null;

    public static Item Create(int art)
    {
        var container = ContainerFactory(art)?.Invoke();
        if (container != null)
        {
            container.ItemID = art;
            container.Movable = false;
            return container;
        }

        var (unlit, create) = LightFactory(art);
        if (create == null)
        {
            return new Static(art);
        }

        var light = create();
        light.ItemID = unlit;
        light.Movable = false;
        if (art != unlit)
        {
            light.Ignite();
        }

        return light;
    }
}
