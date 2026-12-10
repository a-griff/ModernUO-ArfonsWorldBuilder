using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Server;
using Server.Factions;
using Server.Gumps;
using Server.Items;
using Server.Mobiles;
using Server.Network;
using Server.Prompts;
using Server.Targeting;
using CatalogEntry = ModernUO.WorldBuilding.CatalogOrganization.Entry;
using AnimalPlacement = ModernUO.WorldBuilding.CatalogOrganization.AnimalPlacement;

namespace ModernUO.WorldBuilding;

public static class WorldBuilder
{
    private const AccessLevel RequiredAccess = AccessLevel.Administrator;
    private static readonly Assembly _assembly = typeof(WorldBuilder).Assembly;
    private static readonly string _title = _assembly.GetCustomAttribute<AssemblyProductAttribute>().Product;
    private static readonly string _version = _assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
        .InformationalVersion;
    private const int PageSize = 12;
    private const int PageJump = 120 / PageSize;
    private const int MaxArea = 256;
    private const int MaxBuildingComponents = 4096;
    private const int BuildingTilesPerTick = 128;
    private const int NoSelection = -1;
    private const int SearchEntry = 1;
    private const int PageEntry = 2;
    private const int SearchLimit = 64;
    private const int HelpButton = 7;
    private const int PreviousSectionPage = 8;
    private const int NextSectionPage = 9;
    private const int PreviousGroupPage = 15;
    private const int NextGroupPage = 16;
    private const int SectionButton = 1000;
    private static readonly ConditionalWeakTable<Mobile, List<(Item Item, int Amount)>> _lastPlacement = new();
    private static readonly ConditionalWeakTable<Mobile, BaseCreature> _lastAnimal = new();
    private static readonly HashSet<Mobile> _buildingInProgress = new();
    private static List<CatalogOrganization.Section> _sections;
    private static int AllArtSection => _sections.Count - 1;
    private static int SectionsPerPage => _sections.Count > 6 ? 5 : 6;
    private static readonly Dictionary<int, Func<BaseCreature>> _animalFactories = new()
    {
        [0x0005] = () => new Eagle(),
        [0x00A7] = () => new BrownBear(),
        [0x00C9] = () => new Cat(),
        [0x00CB] = () => new Pig(),
        [0x00CD] = () => new Rabbit(),
        [0x00CF] = () => new Sheep(),
        [0x00D0] = () => new Chicken(),
        [0x00D1] = () => new Goat(),
        [0x00D2] = () => new DesertOstard(),
        [0x00D3] = () => new BlackBear(),
        [0x00D4] = () => new GrizzlyBear(),
        [0x00D6] = () => new Panther(),
        [0x00D8] = () => new Cow(),
        [0x00D9] = () => new Dog(),
        [0x00DA] = () => new FrenziedOstard(),
        [0x00DB] = () => new ForestOstard(),
        [0x00DC] = () => new RidableLlama(),
        [0x00E1] = () => new TimberWolf(),
        [0x00E2] = () => new Horse(),
        [0x00EA] = () => new GreatHart(),
        [0x00ED] = () => new Hind(),
        [0x0122] = () => new Boar(),
        [0x0123] = () => new PackHorse(),
        [0x0124] = () => new PackLlama()
    };

    private enum Placement
    {
        Single,
        Repeat,
        Fill,
        Outline,
        Scatter
    }

    public static void Configure()
    {
        _sections = CatalogOrganization.Load();
        CommandSystem.Register(
            "WorldBuilder",
            RequiredAccess,
            e => Open(e.Mobile, e.ArgString, Placement.Single,
                string.IsNullOrWhiteSpace(e.ArgString) ? NoSelection : AllArtSection, 0)
        );
        CommandSystem.Register("WorldBuilderUndo", RequiredAccess, e => Undo(e.Mobile));
    }

    private static void Undo(Mobile from)
    {
        if (_lastAnimal.TryGetValue(from, out var animal))
        {
            _lastAnimal.Remove(from);
            if (!animal.Deleted && (!animal.Controlled || animal.ControlMaster == from))
            {
                animal.Delete();
                from.SendMessage("Removed your last World Builder animal.");
            }
            else
            {
                from.SendMessage("That animal was removed or belongs to another player.");
            }

            return;
        }

        if (!_lastPlacement.TryGetValue(from, out var items))
        {
            from.SendMessage("There is no World Builder placement to undo.");
            return;
        }

        _lastPlacement.Remove(from);
        _buildingInProgress.Remove(from);
        var removed = 0;
        foreach (var (item, amount) in items)
        {
            if (!item.Deleted && item.Parent == null && item.Amount == amount)
            {
                item.Delete();
                removed++;
            }
        }

        from.SendMessage($"Removed {removed} items from your last World Builder placement.");
    }

    private static void Place(List<(Item Item, int Amount)> batch, Item item, Point3D location, Map map)
    {
        batch.Add((item, item.Amount));
        item.MoveToWorld(location, map);
    }

    private static List<(Item Item, int Amount)> BeginPlacement(Mobile from)
    {
        var batch = new List<(Item, int)>();
        _lastAnimal.Remove(from);
        _lastPlacement.Remove(from);
        _lastPlacement.Add(from, batch);
        return batch;
    }

    private static bool IsCatalogItem(string name)
    {
        var trimmed = name.AsSpan().Trim();
        return !trimmed.IsEmpty &&
               !trimmed.Equals("no draw", StringComparison.OrdinalIgnoreCase) &&
               !trimmed.Equals("no_draw", StringComparison.OrdinalIgnoreCase) &&
               !trimmed.Equals("missing name", StringComparison.OrdinalIgnoreCase) &&
               !trimmed.Equals("missing_name", StringComparison.OrdinalIgnoreCase) &&
               !trimmed.Equals("unused", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasBuildingArt(int id) => (uint)id <= 0x3FFF && MultiData.GetComponents(id).List.Length > 0;

    private static bool HasMoneyItem(int art) => art is >= 0x0EEA and <= 0x0EF2 or 0x14F0 or 0x1BEB;

    private static bool IsBankCheck(CatalogEntry entry) => entry.IsMoney && entry.Art == 0x14F0;

    private static Item CreateMoney(int art, int worth)
    {
        if (art is >= 0x0EEA and <= 0x0EF2)
        {
            var amount = ((art - 0x0EEA) % 3) switch
            {
                0 => 1,
                1 => art <= 0x0EEC ? 2 : 5,
                _ => art <= 0x0EEC ? 6 : 100
            };
            return art switch
            {
                <= 0x0EEC => new Item(0x0EEA) { Name = "copper coin", Stackable = true, Amount = amount },
                <= 0x0EEF => new Gold(amount),
                _         => new Silver(amount)
            };
        }

        return art == 0x14F0 ? new BankCheck(worth) : new GoldBricks();
    }

    private static void Open(Mobile from, string search, Placement mode, int section, int subsection,
        int sectionPage = NoSelection, int groupPage = 0)
    {
        if (sectionPage == NoSelection)
        {
            sectionPage = section == NoSelection ? 0 : section / SectionsPerPage;
        }

        if (section == NoSelection || subsection == NoSelection)
        {
            from.SendGump(new Catalog("", [], 0, mode, section, NoSelection, sectionPage, groupPage));
            return;
        }

        search = search.Trim();
        if (search.Length > SearchLimit)
        {
            search = search[..SearchLimit];
        }

        var results = new List<CatalogEntry>();
        var tiles = TileData.ItemTable;
        var selectedGroup = section == AllArtSection ? null : _sections[section].Groups[subsection];
        if (selectedGroup is { IsBuilding: true } or { IsMoney: true } or { IsDoor: true } or { IsConsumable: true } or
            { Animal: not AnimalPlacement.None })
        {
            var isId = TryParseId(search, out var catalogId);
            var doorArts = selectedGroup.IsDoor ? new HashSet<int>() : null;
            foreach (var entry in selectedGroup.Items)
            {
                if (!(isId ? entry.Art == catalogId : entry.Name.Contains(search, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (entry.IsDoor && DoorCatalog.Supports(entry.Art))
                {
                    var closedArt = DoorCatalog.ClosedArt(entry.Art);
                    if (doorArts.Add(closedArt))
                    {
                        results.Add(entry with { Art = closedArt });
                    }
                }
                else if (entry.IsConsumable && MagicCatalog.Supports(entry.Art))
                {
                    results.Add(entry);
                }
                else if (!entry.IsDoor && !entry.IsConsumable && (entry.IsBuilding ? HasBuildingArt(entry.Art) :
                    entry.IsMoney ? HasMoneyItem(entry.Art) : _animalFactories.ContainsKey(entry.Art)))
                {
                    results.Add(entry);
                }
            }
        }
        else if (TryParseId(search, out var id))
        {
            section = AllArtSection;
            subsection = 0;
            sectionPage = AllArtSection / SectionsPerPage;
            groupPage = 0;
            if ((uint)id < (uint)tiles.Length && IsCatalogItem(tiles[id].Name))
            {
                results.Add(new CatalogEntry(id, tiles[id].Name) { IsConsumable = MagicCatalog.Supports(id) });
            }
        }
        else if (section == AllArtSection)
        {
            var matchingAliases = new Dictionary<int, CatalogEntry>();
            var matchingBuildings = new HashSet<int>();
            var matchingAnimals = new HashSet<(int, AnimalPlacement)>();
            foreach (var configuredSection in _sections)
            {
                foreach (var group in configuredSection.Groups)
                {
                    foreach (var entry in group.Items)
                    {
                        if (entry.IsBuilding)
                        {
                            if (entry.Name.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                                HasBuildingArt(entry.Art) && matchingBuildings.Add(entry.Art))
                            {
                                results.Add(entry);
                            }
                        }
                        else if (entry.Animal != AnimalPlacement.None)
                        {
                            if (search.Length > 0 && entry.Name.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                                _animalFactories.ContainsKey(entry.Art) && matchingAnimals.Add((entry.Art, entry.Animal)))
                            {
                                var groupName = entry.Animal == AnimalPlacement.Tamed ? "tamed" : "wild";
                                results.Add(entry with { Name = $"{entry.Name} ({groupName})" });
                            }
                        }
                        else if (entry.IsDoor)
                        {
                            if (search.Length > 0 && entry.Name.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                                DoorCatalog.Supports(entry.Art))
                            {
                                var closedArt = DoorCatalog.ClosedArt(entry.Art);
                                matchingAliases[closedArt] = entry with { Art = closedArt };
                            }
                        }
                        else if (search.Length > 0 && entry.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
                        {
                            if (entry.IsMoney && HasMoneyItem(entry.Art) ||
                                entry.IsFurnishing && InteractiveFurnishings.Supports(entry.Art) ||
                                entry.IsConsumable && MagicCatalog.Supports(entry.Art))
                            {
                                matchingAliases[entry.Art] = entry;
                            }
                            else if (!entry.IsMoney && !entry.IsConsumable)
                            {
                                matchingAliases.TryAdd(entry.Art, entry);
                            }
                        }
                    }
                }
            }

            for (var i = 0; i < tiles.Length; i++)
            {
                var name = tiles[i].Name;
                if (!IsCatalogItem(name))
                {
                    continue;
                }

                if (matchingAliases.TryGetValue(i, out var entry))
                {
                    results.Add(entry);
                }
                else if (name.Contains(search, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(new CatalogEntry(i, name) { IsConsumable = MagicCatalog.Supports(i) });
                }
            }
        }
        else
        {
            foreach (var entry in selectedGroup.Items)
            {
                if ((uint)entry.Art < (uint)tiles.Length && IsCatalogItem(tiles[entry.Art].Name) &&
                    (entry.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                     tiles[entry.Art].Name.Contains(search, StringComparison.OrdinalIgnoreCase)))
                {
                    results.Add(entry with { IsConsumable = MagicCatalog.Supports(entry.Art) });
                }
            }
        }

        from.SendGump(new Catalog(search, results, 0, mode, section, subsection, sectionPage, groupPage));
    }

    private static bool TryParseId(string search, out int id)
    {
        var hex = search.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        return int.TryParse(
            hex ? search.AsSpan(2) : search.AsSpan(),
            hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
            CultureInfo.InvariantCulture,
            out id
        );
    }

    private sealed class Catalog(
        string search, List<CatalogEntry> results, int page, Placement mode, int section, int subsection,
        int sectionPage, int groupPage
    ) : DynamicGump(45, 30)
    {
        public override bool Singleton => true;
        private int PageCount => Math.Max(1, (results.Count + PageSize - 1) / PageSize);
        private int SectionPageCount => (_sections.Count + SectionsPerPage - 1) / SectionsPerPage;
        private int GroupCount => section == NoSelection || _sections[section].OpensDirectly ? 0 : _sections[section].Groups.Count;
        private int GroupsPerPage => GroupCount > 10 ? 9 : 10;
        private int GroupPageCount => (GroupCount + GroupsPerPage - 1) / GroupsPerPage;

        protected override void BuildLayout(ref DynamicGumpBuilder builder)
        {
            builder.AddPage();
            var subcategories = section == NoSelection || _sections[section].OpensDirectly
                ? null : _sections[section].Groups;
            const int groupsY = 61;
            var groupRows = (Math.Min(GroupCount, 10) + 4) / 5;
            var dividerY = groupsY + groupRows * 22 + 5;
            var sectionStart = sectionPage * SectionsPerPage;
            var sectionEnd = Math.Min(_sections.Count, sectionStart + SectionsPerPage);
            var groupStart = groupPage * GroupsPerPage;
            var groupEnd = Math.Min(GroupCount, groupStart + GroupsPerPage);
            var searchY = subsection == NoSelection ? dividerY + 3 : dividerY + 35;
            var resultsY = searchY + 32;
            var start = page * PageSize;
            var end = Math.Min(results.Count, start + PageSize);

            // The background covers the button graphics while the buttons retain their click bounds.
            CategoryTarget(ref builder, 574, 12, 56, HelpButton);
            for (var i = sectionStart; i < sectionEnd; i++)
            {
                CategoryTarget(ref builder, 20 + (i - sectionStart) * 100, 37, 100, SectionButton + i * 2);
            }

            if (subcategories != null)
            {
                for (var i = groupStart; i < groupEnd; i++)
                {
                    var slot = i - groupStart;
                    CategoryTarget(ref builder, 20 + slot % 5 * 120, groupsY + slot / 5 * 22, 120, SectionButton + i * 2 + 1);
                }
            }

            if (subsection != NoSelection)
            {
                for (var i = 0; i <= (int)Placement.Scatter; i++)
                {
                    CategoryTarget(ref builder, 20 + i * 120, dividerY + 10, 120, 10 + i);
                }
            }

            for (var i = start; i < end; i++)
            {
                var slot = i - start;
                var x = 35 + slot % 4 * 153;
                var y = resultsY + slot / 4 * 98;
                builder.AddButton(x, y, 0x918, 0x919, 100 + slot);
                builder.AddButton(x, y + 19, 0x918, 0x919, 100 + slot);
            }

            var height = subsection == NoSelection ? searchY + 36 : resultsY + 348;
            builder.AddBackground(0, 0, 640, height, 5054);
            builder.AddLabel(20, 12, 0x480, _title);
            CategoryLabel(ref builder, 580, 12, 48, "Help", false);

            for (var i = sectionStart; i < sectionEnd; i++)
            {
                CategoryLabel(ref builder, 20 + (i - sectionStart) * 100, 37, 100,
                    _sections[i].Name, i == section);
            }

            if (SectionPageCount > 1)
            {
                CategoryPager(ref builder, 520, 37, sectionPage, SectionPageCount, PreviousSectionPage, NextSectionPage);
            }

            if (subcategories != null)
            {
                for (var i = groupStart; i < groupEnd; i++)
                {
                    var label = subcategories[i].Name;
                    var slot = i - groupStart;
                    CategoryLabel(ref builder, 20 + slot % 5 * 120, groupsY + slot / 5 * 22, 120,
                        label.Length == 0 ? "General" : label, i == subsection);
                }
            }

            if (GroupPageCount > 1)
            {
                CategoryPager(ref builder, 500, groupsY + 22, groupPage, GroupPageCount, PreviousGroupPage, NextGroupPage);
            }

            TextField(ref builder, 20, searchY, 285, SearchEntry, search, SearchLimit);
            Button(ref builder, 318, searchY + 3, 1, "Search by name or art ID");

            if (subsection == NoSelection)
            {
                return;
            }

            builder.AddImageTiled(20, dividerY, 600, 2, 0xBBC);
            for (var i = 0; i <= (int)Placement.Scatter; i++)
            {
                var option = (Placement)i;
                var selected = option == mode;
                CategoryLabel(ref builder, 20 + i * 120, dividerY + 10, 120,
                    selected ? $"[{option}]" : option.ToString(), selected);
            }

            var artBounds = ItemBounds.Bounds;
            for (var i = start; i < end; i++)
            {
                var slot = i - start;
                var x = 20 + slot % 4 * 153;
                var y = resultsY + slot / 4 * 98;
                var entry = results[i];
                var id = entry.Art;
                var previewArt = entry.IsBuilding ? 0x14F0 : entry.Animal != AnimalPlacement.None ? ShrinkTable.Lookup(id) : id;
                var bounds = artBounds != null && previewArt < artBounds.Length ? artBounds[previewArt] : default;
                builder.AddItem(x + 55 - bounds.Width / 2 - bounds.X,
                    y + Math.Max(0, 25 - bounds.Height / 2) - bounds.Y, previewArt,
                    IsBankCheck(entry) ? 0x34 : entry.IsConsumable ? MagicCatalog.PreviewHue(id) : 0);
                builder.AddHtml(x + 20, y + 56, 110, 17, $"<BASEFONT size=1 color=#BBBBBB>0x{id:X4}</BASEFONT>");
                builder.AddLabelCropped(x + 20, y + 73, 133, 20, 0x480, entry.Name);
            }

            if (results.Count == 0)
            {
                builder.AddLabel(20, resultsY, 0x480, "No matching item art in this category.");
            }

            var footerY = resultsY + 314;
            if (page > 0)
            {
                builder.AddButton(20, footerY, 0xFAE, 0xFB0, 5);
                builder.AddButton(38, footerY, 0xFAE, 0xFB0, 5);
                builder.AddButton(82, footerY, 0xFAE, 0xFB0, 2);
            }

            if (PageCount > 1)
            {
                TextField(ref builder, 141, footerY - 3, 74, PageEntry, (page + 1).ToString(), 4, 24);
                builder.AddButton(194, footerY, 0xD3, 0xD2, 4);
            }

            if (end < results.Count)
            {
                builder.AddButton(248, footerY, 0xFA5, 0xFA7, 3);
                builder.AddButton(292, footerY, 0xFA5, 0xFA7, 6);
                builder.AddButton(310, footerY, 0xFA5, 0xFA7, 6);
            }

            builder.AddLabel(376, footerY, 0x480, $"P{page + 1}/{PageCount}");
            builder.AddLabel(485, footerY, 0x480, $"{results.Count} ITEMS");
        }

        public override void OnResponse(NetState sender, in RelayInfo info)
        {
            var from = sender.Mobile;
            if (from == null || from.AccessLevel < RequiredAccess)
            {
                return;
            }

            var button = info.ButtonID;
            switch (button)
            {
                case 1:
                    var query = info.GetTextEntry(SearchEntry)?.Trim() ?? "";
                    if (subsection == NoSelection && query.Length > 0)
                    {
                        Open(from, query, mode, AllArtSection, 0, AllArtSection / SectionsPerPage);
                    }
                    else
                    {
                        Open(from, query, mode, section, subsection, sectionPage, groupPage);
                    }

                    break;
                case 2 when page > 0:
                    from.SendGump(WithPage(page - 1));
                    break;
                case 3 when page + 1 < PageCount:
                    from.SendGump(WithPage(page + 1));
                    break;
                case 4 when PageCount > 1:
                    if (!int.TryParse(info.GetTextEntry(PageEntry), out var destination) ||
                        destination < 1 || destination > PageCount)
                    {
                        from.SendMessage($"Enter a page from 1 to {PageCount}.");
                        destination = page + 1;
                    }

                    from.SendGump(WithPage(destination - 1));
                    break;
                case 5 when page > 0:
                    from.SendGump(WithPage(Math.Max(0, page - PageJump)));
                    break;
                case 6 when page + 1 < PageCount:
                    from.SendGump(WithPage(Math.Min(PageCount - 1, page + PageJump)));
                    break;
                case HelpButton:
                    from.SendGump(new HelpMenu(this));
                    break;
                case PreviousSectionPage when sectionPage > 0:
                    from.SendGump(new Catalog(search, results, page, mode, section, subsection, sectionPage - 1, groupPage));
                    break;
                case NextSectionPage when sectionPage + 1 < SectionPageCount:
                    from.SendGump(new Catalog(search, results, page, mode, section, subsection, sectionPage + 1, groupPage));
                    break;
                case PreviousGroupPage when groupPage > 0:
                    from.SendGump(new Catalog(search, results, page, mode, section, subsection, sectionPage, groupPage - 1));
                    break;
                case NextGroupPage when groupPage + 1 < GroupPageCount:
                    from.SendGump(new Catalog(search, results, page, mode, section, subsection, sectionPage, groupPage + 1));
                    break;
                case >= 10 and <= 14:
                    var selectedMode = (Placement)(button - 10);
                    from.SendMessage($"Placement mode: {selectedMode}.");
                    from.SendGump(new Catalog(search, results, page, selectedMode, section, subsection,
                        sectionPage, groupPage));
                    break;
                case >= SectionButton when (button - SectionButton) % 2 == 0:
                    var nextSection = (button - SectionButton) / 2;
                    if (nextSection < _sections.Count)
                    {
                        var direct = nextSection == AllArtSection || _sections[nextSection].OpensDirectly;
                        Open(from, "", mode, nextSection, direct ? 0 : NoSelection, nextSection / SectionsPerPage);
                    }

                    break;
                case >= SectionButton when section != NoSelection:
                    var nextGroup = (button - SectionButton) / 2;
                    if (nextGroup < _sections[section].Groups.Count)
                    {
                        Open(from, "", mode, section, nextGroup, sectionPage, nextGroup / GroupsPerPage);
                    }

                    break;
                case >= 100 and < 100 + PageSize when page * PageSize + button - 100 < results.Count:
                    if (_buildingInProgress.Contains(from))
                    {
                        from.SendMessage("Wait for your current building to finish or use WorldBuilderUndo.");
                        from.SendGump(Reopen());
                        break;
                    }

                    var entry = results[page * PageSize + button - 100];
                    if (entry.IsConsumable && mode != Placement.Single)
                    {
                        from.SendMessage("Potions and scrolls are placed one at a time. Select Single.");
                        from.SendGump(Reopen());
                        break;
                    }

                    if (entry.IsDoor && mode > Placement.Repeat)
                    {
                        from.SendMessage("Choose Single or Repeat to place a working door.");
                        from.SendGump(Reopen());
                        break;
                    }

                    if (mode > Placement.Repeat &&
                        (entry.IsBuilding || entry.IsMoney || entry.Animal != AnimalPlacement.None))
                    {
                        from.SendMessage("Buildings, money, and animals are placed one at a time. Select Single.");
                        from.SendGump(Reopen());
                        break;
                    }

                    if (entry.Animal != AnimalPlacement.None)
                    {
                        from.SendMessage("Choose where to place the animal.");
                        from.Target = new AnimalTarget(this, entry);
                        break;
                    }

                    if (entry.IsBuilding)
                    {
                        from.SendMessage("Choose where to place the whole building.");
                        from.Target = new BuildingTarget(this, entry.Art);
                        break;
                    }

                    if (IsBankCheck(entry))
                    {
                        from.SendMessage("Enter the bank check's value in gold.");
                        from.Prompt = new CheckWorthPrompt(this, entry);
                        break;
                    }

                    var placement = entry.IsMoney ? Placement.Single : mode;
                    from.SendMessage(placement <= Placement.Repeat
                        ? "Choose where to place the item."
                        : $"{placement}: Click the first corner, then the opposite corner.");
                    from.Target = new PlaceTarget(this, entry, placement);
                    break;
            }
        }

        public Catalog Reopen() => WithPage(page);

        private Catalog WithPage(int nextPage) => new(search, results, nextPage, mode, section, subsection, sectionPage, groupPage);

        private static void CategoryPager(ref DynamicGumpBuilder builder, int x, int y, int current, int count,
            int previous, int next)
        {
            if (current > 0)
            {
                builder.AddButton(x, y, 0xFAE, 0xFB0, previous);
            }

            builder.AddLabel(x + 28, y, 0x480, $"{current + 1}/{count}");
            if (current + 1 < count)
            {
                builder.AddButton(x + 72, y, 0xFA5, 0xFA7, next);
            }
        }

        private static void TextField(
            ref DynamicGumpBuilder builder, int x, int y, int width, int id, string text, int limit, int buttonSpace = 0
        )
        {
            builder.AddImageTiled(x, y, width, 25, 0xBBC);
            builder.AddImageTiled(x + 1, y + 1, width - 2, 23, 2624);
            builder.AddTextEntryLimited(x + 5, y + 3, width - 10 - buttonSpace, 20, 0x480, id, text, limit);
        }

        private static void Button(ref DynamicGumpBuilder builder, int x, int y, int id, string label, bool selected = false)
        {
            builder.AddButton(x, y, 4005, 4007, id);
            builder.AddLabel(x + 34, y, selected ? 0x35 : 0x480, label);
        }

        private static void CategoryTarget(ref DynamicGumpBuilder builder, int x, int y, int width, int id)
        {
            for (var offset = 0; offset <= width - 32; offset += 22)
            {
                builder.AddButton(x + offset, y, 0xFA5, 0xFA7, id);
            }
        }

        private static void CategoryLabel(
            ref DynamicGumpBuilder builder, int x, int y, int width, string label, bool selected
        )
        {
            builder.AddLabelCropped(x, y, width - 10, 20, selected ? 0x35 : 0x480, label);
        }
    }

    private sealed class HelpMenu(Catalog catalog) : DynamicGump(45, 30)
    {
        public override bool Singleton => true;

        protected override void BuildLayout(ref DynamicGumpBuilder builder)
        {
            builder.AddPage();
            builder.AddBackground(0, 0, 640, 490, 5054);
            builder.AddLabel(20, 13, 0x480, $"{_title} {_version}");
            builder.AddButton(548, 13, 0xFAE, 0xFB0, 1);
            builder.AddLabel(580, 13, 0x480, "Back");
            builder.AddImageTiled(20, 42, 600, 2, 0xBBC);

            builder.AddLabel(20, 54, 0x35, "Find and place an item");
            HelpText(ref builder, 20, 76, 600, 42,
                "Choose a category or search by name or art ID. Click an item picture, then target where it goes. " +
                "Use the arrows beside long category lists to view more categories. The footer arrows page through " +
                "items, and the page box jumps directly to a page.");

            builder.AddLabel(20, 126, 0x35, "Placement modes");
            HelpRow(ref builder, 153, "Single", "Place one item and return to the catalog.");
            HelpRow(ref builder, 183, "Repeat", "Keep placing copies with each target. Press Esc to stop.");
            HelpRow(ref builder, 213, "Fill", "Choose two corners to fill the rectangle at the first corner's elevation.");
            HelpRow(ref builder, 243, "Outline", "Choose two corners to place items along the edges at the first corner's elevation.");
            HelpRow(ref builder, 273, "Scatter", "Choose two corners to place items on about one in four tiles, following the terrain.");
            HelpText(ref builder, 20, 305, 600, 24, "Click two different corner tiles. Area modes accept up to 256 tiles.");

            builder.AddLabel(20, 338, 0x35, "Buildings, money, animals, and magic");
            HelpText(ref builder, 20, 361, 600, 50,
                "These place one at a time. A building previews its footprint before placement. Bank checks ask for a " +
                "value in gold. Tamed animals become your pets. Pick up potions and scrolls to use them.");

            builder.AddLabel(20, 422, 0x35, "Undo");
            HelpText(ref builder, 20, 446, 600, 25, "Use [WorldBuilderUndo to remove your last placement.");
        }

        public override void OnResponse(NetState sender, in RelayInfo info)
        {
            if (info.ButtonID == 1 && sender.Mobile is { AccessLevel: >= RequiredAccess } from)
            {
                from.SendGump(catalog.Reopen());
            }
        }

        private static void HelpRow(ref DynamicGumpBuilder builder, int y, string label, string description)
        {
            builder.AddLabel(20, y, 0x480, label);
            HelpText(ref builder, 108, y, 512, 29, description);
        }

        private static void HelpText(ref DynamicGumpBuilder builder, int x, int y, int width, int height, string text) =>
            builder.AddHtml(x, y, width, height, $"<BASEFONT COLOR=#E8E8E8>{text}</BASEFONT>");
    }

    private sealed class AnimalTarget(Catalog catalog, CatalogEntry entry) : Target(18, true, TargetFlags.None)
    {
        protected override void OnTarget(Mobile from, object targeted)
        {
            if (from.AccessLevel < RequiredAccess)
            {
                return;
            }

            var map = from.Map;
            if (map == null || map == Map.Internal || targeted is not IPoint3D point ||
                targeted is Mobile || targeted is Item { Parent: not null })
            {
                from.SendMessage("Target a tile or an item on the ground.");
                from.SendGump(catalog.Reopen());
                return;
            }

            var location = targeted is Item item ? item.GetWorldTop() : new Point3D(point);
            if (!PlacementCollision.CanSpawn(map, location))
            {
                from.SendMessage("The animal needs a clear spot where creatures can spawn.");
                from.SendGump(catalog.Reopen());
                return;
            }

            var animal = _animalFactories[entry.Art]();
            if (entry.Animal == AnimalPlacement.Tamed)
            {
                if (!animal.Tamable || !animal.SetControlMaster(from))
                {
                    animal.Delete();
                    from.SendGump(catalog.Reopen());
                    return;
                }

                animal.AddOwner(from);
                animal.ControlTarget = from;
                animal.ControlOrder = OrderType.Follow;
            }
            else
            {
                animal.OnBeforeSpawn(location, map);
            }

            animal.MoveToWorld(location, map);
            animal.OnAfterSpawn();
            _lastPlacement.Remove(from);
            _lastAnimal.Remove(from);
            _lastAnimal.Add(from, animal);
            from.SendGump(catalog.Reopen());
        }

        protected override void OnTargetCancel(Mobile from, TargetCancelType cancelType)
        {
            if (cancelType == TargetCancelType.Canceled && from.AccessLevel >= RequiredAccess)
            {
                from.SendGump(catalog.Reopen());
            }
        }
    }

    private static List<(int Art, Point3D Location)> PlanBuilding(int id, Point3D origin, int width, int height)
    {
        var components = MultiData.GetComponents(id).List;
        if (components.Length == 0 || components.Length > MaxBuildingComponents)
        {
            return null;
        }

        var plan = new List<(int, Point3D)>(components.Length);
        var tiles = TileData.ItemTable;
        foreach (var component in components)
        {
            var art = component.ItemId;
            if (art >= tiles.Length || !IsCatalogItem(tiles[art].Name))
            {
                continue;
            }

            var location = new Point3D(origin.X + component.OffsetX, origin.Y + component.OffsetY,
                origin.Z + component.OffsetZ);
            if ((uint)location.X >= (uint)width || (uint)location.Y >= (uint)height ||
                location.Z is < sbyte.MinValue or > sbyte.MaxValue)
            {
                return null;
            }

            plan.Add((art, location));
        }

        return plan.Count > 0 ? plan : null;
    }

    private sealed class BuildingTarget(Catalog catalog, int id) : MultiTarget(id, Point3D.Zero, 18)
    {
        protected override void OnTarget(Mobile from, object targeted)
        {
            if (from.AccessLevel < RequiredAccess)
            {
                return;
            }

            var map = from.Map;
            if (map == null || map == Map.Internal || targeted is not IPoint3D point ||
                targeted is Mobile || targeted is Item { Parent: not null })
            {
                from.SendMessage("Target a tile or an item on the ground.");
                from.SendGump(catalog.Reopen());
                return;
            }

            var origin = targeted is Item item ? item.GetWorldTop() : new Point3D(point);
            var plan = PlanBuilding(MultiID, origin, map.Width, map.Height);
            if (plan == null)
            {
                from.SendMessage("The building does not fit at that location or its components are unavailable.");
                from.SendGump(catalog.Reopen());
                return;
            }

            foreach (var (art, location) in plan)
            {
                if (!PlacementCollision.CanPlace(map, location, art))
                {
                    from.SendMessage($"The building is blocked at {location}. Choose a clear footprint.");
                    from.SendGump(catalog.Reopen());
                    return;
                }
            }

            var batch = BeginPlacement(from);
            var sameBuilding = new HashSet<Item>();
            _buildingInProgress.Add(from);
            var next = 0;
            void PlaceChunk()
            {
                if (!_lastPlacement.TryGetValue(from, out var current) || current != batch)
                {
                    return;
                }

                if (from.AccessLevel < RequiredAccess)
                {
                    _buildingInProgress.Remove(from);
                    return;
                }

                var end = Math.Min(plan.Count, next + BuildingTilesPerTick);
                while (next < end)
                {
                    var (art, location) = plan[next++];
                    if (!PlacementCollision.CanPlace(map, location, art, sameBuilding))
                    {
                        _buildingInProgress.Remove(from);
                        from.SendMessage($"Building stopped at {location}. Use [WorldBuilderUndo to remove the partial placement.");
                        from.SendGump(catalog.Reopen());
                        return;
                    }

                    var itemToPlace = CreateBuildingComponent(art);
                    Place(batch, itemToPlace, location, map);
                    sameBuilding.Add(itemToPlace);
                }

                if (next < plan.Count)
                {
                    Timer.DelayCall(TimeSpan.FromMilliseconds(25), PlaceChunk);
                    return;
                }

                _buildingInProgress.Remove(from);
                from.SendMessage($"Placed the building ({batch.Count} components).");
                from.SendGump(catalog.Reopen());
            }

            PlaceChunk();
        }

        protected override void OnTargetCancel(Mobile from, TargetCancelType cancelType)
        {
            if (cancelType == TargetCancelType.Canceled && from.AccessLevel >= RequiredAccess)
            {
                from.SendGump(catalog.Reopen());
            }
        }
    }

    private sealed class CheckWorthPrompt(Catalog catalog, CatalogEntry entry) : Prompt
    {
        public override void OnResponse(Mobile from, string text)
        {
            if (from.AccessLevel < RequiredAccess)
            {
                return;
            }

            if (!int.TryParse(text.AsSpan().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var worth) || worth <= 0)
            {
                from.SendMessage("Enter a positive whole number for the check's value.");
                from.Prompt = new CheckWorthPrompt(catalog, entry);
                return;
            }

            from.SendMessage("Choose where to place the bank check.");
            from.Target = new PlaceTarget(catalog, entry, Placement.Single, worth: worth);
        }

        public override void OnCancel(Mobile from)
        {
            if (from.AccessLevel >= RequiredAccess)
            {
                from.SendGump(catalog.Reopen());
            }
        }
    }

    private sealed class PlaceTarget(
        Catalog catalog, CatalogEntry entry, Placement mode, Map firstMap = null, Point3D first = default, int worth = 0
    ) : Target(mode <= Placement.Repeat ? 18 : -1, true, TargetFlags.None)
    {
        protected override void OnTarget(Mobile from, object targeted)
        {
            if (from.AccessLevel < RequiredAccess)
            {
                return;
            }

            var map = from.Map;
            if (map == null || map == Map.Internal || targeted is not IPoint3D point ||
                targeted is Mobile || targeted is Item { Parent: not null })
            {
                from.SendMessage("Target a tile or an item on the ground.");
                from.SendGump(catalog.Reopen());
                return;
            }

            var location = targeted is Item item ? item.GetWorldTop() : new Point3D(point);
            if ((uint)location.X >= (uint)map.Width || (uint)location.Y >= (uint)map.Height)
            {
                from.SendMessage("That location is outside the map.");
                from.SendGump(catalog.Reopen());
                return;
            }

            if (mode <= Placement.Repeat)
            {
                if (!PlacementCollision.CanPlace(map, location, entry.Art))
                {
                    from.SendMessage("That spot is blocked. Choose a clear tile.");
                    from.Target = new PlaceTarget(catalog, entry, mode, worth: worth);
                    return;
                }

                var itemToPlace = entry.IsMoney ? CreateMoney(entry.Art, worth) :
                    entry.IsDoor ? DoorCatalog.Create(entry.Art) : CreateDecoration(entry);
                Place(BeginPlacement(from), itemToPlace, location, map);
                if (mode == Placement.Repeat)
                {
                    from.Target = new PlaceTarget(catalog, entry, mode);
                }
                else
                {
                    from.SendGump(catalog.Reopen());
                }

                return;
            }

            if (firstMap == null)
            {
                from.SendMessage("Choose the opposite corner.");
                from.Target = new PlaceTarget(catalog, entry, mode, map, location);
                return;
            }

            if (map != firstMap)
            {
                from.SendMessage("Both corners must be on the same map.");
                from.SendGump(catalog.Reopen());
                return;
            }

            if (location.X == first.X && location.Y == first.Y)
            {
                from.SendMessage("Choose a different tile for the opposite corner.");
                from.Target = new PlaceTarget(catalog, entry, mode, firstMap, first);
                return;
            }

            var left = Math.Min(first.X, location.X);
            var right = Math.Max(first.X, location.X);
            var top = Math.Min(first.Y, location.Y);
            var bottom = Math.Max(first.Y, location.Y);
            if ((long)(right - left + 1) * (bottom - top + 1) > MaxArea)
            {
                from.SendMessage($"Choose an opposite corner that keeps the area within {MaxArea} tiles.");
                from.Target = new PlaceTarget(catalog, entry, mode, firstMap, first);
                return;
            }

            var batch = new List<(Item, int)>();
            var blocked = 0;
            for (var x = left; x <= right; x++)
            {
                for (var y = top; y <= bottom; y++)
                {
                    if (mode == Placement.Outline && x != left && x != right && y != top && y != bottom ||
                        mode == Placement.Scatter && Utility.Random(4) != 0)
                    {
                        continue;
                    }

                    var z = mode == Placement.Scatter ? map.GetAverageZ(x, y) : first.Z;
                    var pointToPlace = new Point3D(x, y, z);
                    if (!PlacementCollision.CanPlace(map, pointToPlace, entry.Art))
                    {
                        blocked++;
                        continue;
                    }

                    if (batch.Count == 0)
                    {
                        batch = BeginPlacement(from);
                    }

                    Place(batch, CreateDecoration(entry), pointToPlace, map);
                }
            }

            from.SendMessage(blocked == 0
                ? $"Placed {batch.Count} items."
                : $"Placed {batch.Count} items and skipped {blocked} blocked tiles.");
            from.SendGump(catalog.Reopen());
        }

        protected override void OnTargetCancel(Mobile from, TargetCancelType cancelType)
        {
            if (cancelType == TargetCancelType.Canceled && from.AccessLevel >= RequiredAccess)
            {
                from.SendGump(catalog.Reopen());
            }
        }
    }

    private static Item CreateDecoration(CatalogEntry entry) => entry.IsConsumable
        ? MagicCatalog.Create(entry.Art)
        : entry.IsFurnishing ? InteractiveFurnishings.Create(entry.Art) : new Static(entry.Art);

    private static Item CreateBuildingComponent(int art)
    {
        if ((TileData.ItemTable[art].Flags & TileFlag.Door) != 0 &&
            DoorCatalog.Supports(art) && DoorCatalog.ClosedArt(art) == art)
        {
            return DoorCatalog.Create(art);
        }

        return InteractiveFurnishings.Create(art);
    }
}
