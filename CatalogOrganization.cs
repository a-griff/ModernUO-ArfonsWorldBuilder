using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Server;
using Server.Logging;

namespace ModernUO.WorldBuilding;

internal static class CatalogOrganization
{
    public const string FileName = "WorldBuilder.txt";
    private const string AllItems = "ALL ITEMS";
    private static readonly ILogger logger = LogFactory.GetLogger(typeof(CatalogOrganization));

    public enum AnimalPlacement
    {
        None,
        Wildlife,
        Tamed
    }

    public readonly record struct Entry(
        int Art, string Name, bool IsBuilding = false, bool IsMoney = false, AnimalPlacement Animal = AnimalPlacement.None
    )
    {
        public bool IsDoor { get; init; }
        public bool IsFurnishing { get; init; }
        public bool IsConsumable { get; init; }
    }

    public sealed record Group(
        string Name, bool IsBuilding = false, bool IsMoney = false, AnimalPlacement Animal = AnimalPlacement.None
    )
    {
        public bool IsDoor { get; init; }
        public bool IsFurnishing { get; init; }
        public bool IsConsumable { get; init; }
        private readonly HashSet<int> _ids = new();
        public List<Entry> Items { get; } = new();

        public void Add(Entry entry)
        {
            if (_ids.Add(entry.Art))
            {
                Items.Add(entry);
            }
        }
    }

    public sealed record Section(string Name)
    {
        public List<Group> Groups { get; } = new();
        public bool OpensDirectly => Groups is [{ Name: "" }];
    }

    public static List<Section> Load()
    {
        var path = Path.Combine(Core.BaseDirectory, "Data", FileName);
        try
        {
            if (File.Exists(path))
            {
                using var file = File.OpenText(path);
                return Read(file, line => logger.Warning("Ignoring invalid World Builder entry at {Path}:{Line}", path, line));
            }
        }
        catch (IOException ex)
        {
            logger.Error(ex, "Could not read World Builder catalog at {Path}", path);
        }
        catch (UnauthorizedAccessException ex)
        {
            logger.Error(ex, "Could not read World Builder catalog at {Path}", path);
        }

        using var defaults = typeof(CatalogOrganization).Assembly.GetManifestResourceStream(
            "ModernUO.WorldBuilding.WorldBuilder.txt"
        );
        if (defaults == null)
        {
            logger.Error("World Builder's bundled catalog is missing");
            return [new Section(AllItems)];
        }

        using var defaultReader = new StreamReader(defaults);
        return Read(defaultReader, line => logger.Warning("Ignoring invalid bundled World Builder entry at line {Line}", line));
    }

    public static List<Section> Read(TextReader reader, Action<int> invalidLine)
    {
        var sections = new List<Section>();
        Group group = null;
        var lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                var split = line.AsSpan().IndexOfAny(' ', '\t');
                var name = split >= 0 ? line.AsSpan(split).Trim() : default;
                if (group == null || split <= 2 || name.Length < 3 || name[0] != '"' || name[^1] != '"' ||
                    !ushort.TryParse(line.AsSpan(2, split - 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
                        out var art) || name[1..^1].Trim().IsEmpty)
                {
                    invalidLine(lineNumber);
                    continue;
                }

                group.Add(new Entry(art, name[1..^1].Trim().ToString(), group.IsBuilding, group.IsMoney, group.Animal)
                {
                    IsDoor = group.IsDoor,
                    IsFurnishing = group.IsFurnishing,
                    IsConsumable = group.IsConsumable
                });
                continue;
            }

            var slash = line.IndexOf('/');
            var sectionName = slash < 0 ? line : line[..slash].TrimEnd();
            var groupName = slash < 0 ? "" : line[(slash + 1)..].TrimStart();
            if (sectionName.Length == 0 || sectionName.Equals(AllItems, StringComparison.OrdinalIgnoreCase) ||
                slash >= 0 && (groupName.Length == 0 || groupName.Contains('/')) || line.Contains('"'))
            {
                group = null;
                invalidLine(lineNumber);
                continue;
            }

            var section = sections.Find(item => item.Name.Equals(sectionName, StringComparison.OrdinalIgnoreCase));
            if (section == null)
            {
                section = new Section(sectionName);
                sections.Add(section);
            }

            group = section.Groups.Find(item => item.Name.Equals(groupName, StringComparison.OrdinalIgnoreCase));
            if (group == null)
            {
                group = new Group(groupName,
                    sectionName.Equals("BUILDINGS", StringComparison.OrdinalIgnoreCase) &&
                    groupName.Equals("BUILDINGS", StringComparison.OrdinalIgnoreCase),
                    sectionName.Equals("MONEY", StringComparison.OrdinalIgnoreCase),
                    sectionName.Equals("ANIMALS", StringComparison.OrdinalIgnoreCase)
                        ? groupName.ToUpperInvariant() switch
                        {
                            "WILDLIFE" => AnimalPlacement.Wildlife,
                            "TAMED"    => AnimalPlacement.Tamed,
                            _         => AnimalPlacement.None
                        }
                        : AnimalPlacement.None)
                {
                    IsDoor = sectionName.Equals("BUILDINGS", StringComparison.OrdinalIgnoreCase) &&
                             groupName.Equals("DOORS", StringComparison.OrdinalIgnoreCase),
                    IsFurnishing = sectionName.Equals("FURNISHINGS", StringComparison.OrdinalIgnoreCase) &&
                                   (groupName.Equals("STORAGE", StringComparison.OrdinalIgnoreCase) ||
                                    groupName.Equals("LIGHTS", StringComparison.OrdinalIgnoreCase)),
                    IsConsumable = sectionName.Equals("MAGIC", StringComparison.OrdinalIgnoreCase) &&
                                   (groupName.Equals("POTIONS", StringComparison.OrdinalIgnoreCase) ||
                                    groupName.Equals("SCROLLS", StringComparison.OrdinalIgnoreCase))
                };
                section.Groups.Add(group);
            }
        }

        sections.Add(new Section(AllItems));
        return sections;
    }
}
