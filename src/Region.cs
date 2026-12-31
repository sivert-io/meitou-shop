using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;
using Meitou.Simulation.Trading;

namespace Shop;

// One thing people want. Factor: how much of the normal price they pay. Weight: how often they ask for it. Secret: forbidden where they live
sealed record Want(string Name, Func<ItemInfo, bool> Is, float Factor, float Weight, string Why, bool Secret = false);

// A town customers come from
sealed record Home(int Site, int Faction, string Name, string Folk, People People, float Weight, List<Want> Wants);

// How a people shops. Squads: the game's own groups of ordinary people from there
sealed record People(string[] Squads, float Wealth, params Want[] Wants);

// Who lives around a shop and what they need. The game's own prices for each people count too, so mods that change those change this
static class Region
{
    const float Near = 45000;       // 4.5 km
    const int MostTowns = 3;
    const double ShortageHours = 96;

    static readonly string[] Drifter = ["2206-gamedata.base", "3950-gamedata.base"];

    static Want Item(string name, float factor, float weight, string? shown = null) => new(shown ?? name, i => i.BaseName == name, factor, weight, "");
    static Want Any(string shown, float factor, float weight, params string[] names) => new(shown, i => names.Contains(i.BaseName), factor, weight, "");
    static Want Kind(string shown, float factor, float weight, Func<ItemInfo, bool> kind) => new(shown, kind, factor, weight, "");

    static bool Weapon(ItemInfo i) => i.Type is FcsRecordType.Weapon or FcsRecordType.Crossbow;
    static bool Armour(ItemInfo i) => i.Type == FcsRecordType.Armour;
    static bool Book(ItemInfo i) => i is { Type: FcsRecordType.Item, Function: 13, TradeItem: true };
    static bool Medicine(ItemInfo i) => i is { Type: FcsRecordType.Item, Function: ItemInfo.FirstAidKitFunction or ItemInfo.SplintKitFunction };
    static bool Repair(ItemInfo i) => i is { Type: FcsRecordType.Item, Function: ItemInfo.RobotKitFunction };

    // Wanted everywhere
    static readonly Want[] Everyone =
    [
        Kind("Food", 1.1f, 5, i => i.IsFood) with { Why = "Everyone eats" },
        Kind("First aid and splint kits", 1.1f, 1.5f, Medicine) with { Why = "It's a dangerous road" },
        Kind("Clothes and armour", 1, 1, Armour) with { Why = "Everyone needs clothes" },
        Kind("Weapons", 1, .7f, Weapon) with { Why = "It's a dangerous road" },
    ];

    static readonly People Holy = new(["43350-Dialogue.mod", "40559-rebirth.mod"], 1, Item("Bread", 1.3f, 2), Kind("Books", 1.6f, 1.2f, Book), Any("Lanterns", 1.5f, 1, "Lantern", "Lantern of Radiance"),
        Any("Farm goods", 1.2f, 1, "Strawflour", "Greenfruit", "Cotton"));
    static readonly People Empire = new(["54020-rebirth.mod", "54022-rebirth.mod", "1122-gamedata.base"], 1.8f, Item("Sake", 1.5f, 2), Item("Luxury Goods", 1.5f, 1.5f), Item("Fabrics", 1.3f, 1),
        Any("Fine cups and vases", 1.4f, .8f, "Pearl Cup", "Pearl Vase", "Ceramic Bowl", "Cup"), Any("Rugs", 1.4f, .5f, "Fancy Rug", "Simple Rug"));
    static readonly People Shek = new(["14867-Dialogue.mod", "51317-rebirth.mod"], 1.1f, Kind("Weapons", 1.4f, 2.5f, Weapon), Any("Meat", 1.4f, 2, "Dried Meat", "Meatwrap", "Raw Meat"), Kind("Clothes and armour", 1.2f, 1.2f, Armour),
        Any("Grog and rum", 1.3f, 1.2f, "Grog", "Cactus Rum", "Bloodrum"), Any("Horns, teeth and claws", 1.6f, .5f, "Animal Horn", "Animal Teeth", "Animal Claw"));
    static readonly People Hive = new(["47188-Dialogue.mod"], .8f, Item("Leather", 1.3f, 1.5f), Item("Animal Skin", 1.3f, 1), Item("Foodcube", 1.4f, 1.5f), Item("Copper", 1.3f, 1), Any("Tools", 1.3f, .8f, "Wrench", "Hacksaw", "Lantern"));
    static readonly People Swamp = new(["49312-Dialogue.mod", "49314-Dialogue.mod"], .9f, Item("Bread", 1.25f, 1.5f), Kind("First aid and splint kits", 1.4f, 2, Medicine), Item("Cactus Rum", 1.25f, 1.2f), Item("Building Material", 1.3f, .7f));
    static readonly People Tech = new(["42064-rebirth.mod", "2206-gamedata.base"], 1.5f, Any("Research and old science books", 1.3f, 1.2f, "Engineering Research", "Ancient Science Book"), Item("Robotics Components", 1.4f, 1.2f),
        Any("Electronics", 1.4f, 1.2f, "Electrical Components", "Generator Core", "Power Core", "CPU Unit"), Kind("Skeleton repair kits", 1.4f, 1.5f, Repair), Kind("Books", 1.3f, .8f, Book));
    static readonly People Robots = new(["42064-rebirth.mod", "49314-Dialogue.mod"], 1.2f, Kind("Skeleton repair kits", 1.6f, 3, Repair), Item("Robotics Components", 1.5f, 1.5f), Item("Fuel", 1.4f, 1), Any("Electronics", 1.4f, 1, "Electrical Components", "Generator Core", "Power Core", "CPU Unit"));
    static readonly People Nomad = new(["63537-rebirth.mod", "2206-gamedata.base"], .9f, Any("Water", 1.6f, 2, "Water", "Water Jug"), Item("Sleeping Bag", 1.4f, 1), Any("Cloth and leather", 1.3f, 1, "Fabrics", "Leather"), Item("Cactus Rum", 1.3f, .8f));
    static readonly People Outlaw = new(["16299-Dialogue.mod", "16239-Dialogue.mod", "2206-gamedata.base"], .7f, Any("Grog and rum", 1.4f, 2, "Grog", "Cactus Rum", "Bloodrum"), Item("Hashish", 1.3f, .8f), Kind("Weapons", 1.2f, 1.2f, Weapon), Any("Tools", 1.3f, .8f, "Hacksaw", "Wrench", "Lantern"));
    static readonly People Village = new(["1207-gamedata.base", "2206-gamedata.base"], .7f, Any("Building goods", 1.3f, 1.5f, "Building Material", "Steel bars", "Iron Plates"), Item("Fabrics", 1.3f, 1), Any("Tools", 1.3f, 1, "Wrench", "Hacksaw", "Lantern"));
    static readonly People Road = new(Drifter, .7f, Item("Cactus Rum", 1.2f, 1), Any("Water", 1.2f, .8f, "Water", "Water Jug"), Item("Sleeping Bag", 1.3f, .6f));

    // By their English names, which the game keeps as BaseName in every language
    static readonly Dictionary<string, People> Factions = new()
    {
        ["The Holy Nation"] = Holy, ["United Cities"] = Empire, ["Traders Guild"] = Empire, ["Slave Traders"] = Empire, ["Imperial Lords"] = Empire, ["Empire Peasants"] = Village, ["Rebel Farmers"] = Village,
        ["Shek Kingdom"] = Shek, ["Kral's Chosen"] = Shek, ["Band of Bones"] = Shek, ["Western Hive"] = Hive, ["Swampers"] = Swamp, ["Hounds"] = Swamp, ["Stone Rats"] = Swamp, ["Blackshifters"] = Swamp, ["Grayflayers"] = Swamp, ["Twinblades"] = Swamp,
        ["Tech Hunters"] = Tech, ["Machinists"] = Tech, ["Skeletons"] = Robots, ["Nomads"] = Nomad, ["Holy Nation Outlaws"] = Outlaw, ["Mongrel"] = Outlaw, ["Flotsam Ninjas"] = Outlaw, ["Shinobi Thieves"] = Outlaw, ["Black Dog"] = Outlaw,
        ["Anti-Slavers"] = Outlaw, ["Deadcat"] = Village, ["Fisher"] = Village, ["Cannibal Hunters"] = Outlaw, ["Preacher Cult"] = Village, ["United Heroes League"] = Village,
    };

    static readonly HashSet<string> Dry = ["Desert", "Stenn Desert", "The Great Desert", "Grey Desert", "The Black Desert", "Skimsands", "Border Zone", "Heng", "The Eye", "Bast", "Sonorous Dark", "Venge", "Bonefields", "High Bonefields", "Spine Canyon", "Stormgap Coast", "Stobe's Gamble"];
    static readonly HashSet<string> Sick = ["The Swamp", "South Wetlands", "Shem", "Vain", "Dreg", "Gut", "The Shrieking Forest", "Raptor Island", "Greenbeach", "Hidden Forest"];

    static readonly string[] Goods = ["Steel bars", "Building Material", "Fabrics", "Leather", "Copper Alloy Plates", "Electrical Components", "Medical Supplies", "Strawflour", "Fuel", "Iron Plates", "Hinge", "Gears", "Cotton", "Carbon",
        "Raw Iron", "Copper", "Greenfruit", "Wheatstraw", "Hemp", "Armour Plating", "Chainmail Sheets", "Grog", "Sake", "Cactus Rum", "Parchment", "Spring Steel", "Crossbow Parts"];

    // The same people come from the same towns every time. Only the shortages change, every few days
    public static List<Home> Around(World world, PopulationData data, Market market, Vector3 at)
    {
        int player = world.Player.Faction;
        var towns = data.Sites.Where(s => s.Town.Type is TownType.Town or TownType.Village or TownType.Outpost or TownType.Military or TownType.SlaveCamp && s.Buildings.Count > 2)
            .Select(s => (Site: s, Faction: data.FactionOfSite(s.Index), Far: Vector2.Distance(new(s.Position.X, s.Position.Z), new(at.X, at.Z))))
            .Where(t => t.Faction >= 0 && !data.IsPlayerFaction(world, t.Faction) && Factions.ContainsKey(data.FactionRecord(t.Faction).BaseName) && data.Relations.Get(t.Faction, player) > -20 && data.Relations.Get(player, t.Faction) > -20)
            .OrderBy(t => t.Far).ThenBy(t => t.Site.Index).ToList();
        var near = towns.Where(t => t.Far < Near).DistinctBy(t => t.Faction).Take(MostTowns).ToList();
        if (near.Count == 0) near = [.. towns.Take(1)];
        var climate = Climate(data, at);
        var homes = near.Select(t =>
        {
            var people = Factions[data.FactionRecord(t.Faction).BaseName];
            string folk = data.ShownFactionName(t.Faction), town = world.ShownName("place", t.Site.Town.Id, t.Site.Town.Name);
            return new Home(t.Site.Index, t.Faction, town, folk, people, Liking(data.Relations.Get(t.Faction, player)) / (t.Far + 8000), Wants(world, data, market, t.Site.Index, town, people, climate));
        }).ToList();
        // People on the road pass by whatever the towns think of you
        int drifters = data.Factions.ToList().FindIndex(f => f.BaseName == "Drifters");
        if (drifters >= 0 && towns.Count > 0 && data.Relations.Get(drifters, player) > -20)
            homes.Add(new Home(towns[0].Site.Index, drifters, "", "Travellers", Road, homes.Sum(h => h.Weight) * .35f + .000001f, Wants(world, data, market, -1, "", Road, climate)));
        return homes;
    }

    // People who like you come more often. The ones who hardly put up with you seldom do
    static float Liking(float relation) => relation < 0 ? MathF.Max(.1f, 1 + relation / 25) : 1 + relation / 100;

    // Anyone who trades with strangers, so not bandits or animals
    public static IEnumerable<int> Peaceful(World world, PopulationData data)
    {
        int player = world.Player.Faction;
        for (int f = 0; f < data.Factions.Count; f++)
            if (f != player && !data.IsPlayerFaction(world, f) && data.Factions[f].BaseName is var name && (name == "Drifters" || Factions.ContainsKey(name)) && data.Relations.Get(f, player) > -20) yield return f;
    }

    // Towns close by that won't trade with you
    public static List<string> Angry(World world, PopulationData data, Vector3 at)
    {
        int player = world.Player.Faction;
        return data.Sites.Where(s => s.Town.Type is TownType.Town or TownType.Village or TownType.Military && Vector2.Distance(new(s.Position.X, s.Position.Z), new(at.X, at.Z)) < Near)
            .Where(s => data.FactionOfSite(s.Index) is var f and >= 0 && !data.IsPlayerFaction(world, f) && Factions.ContainsKey(data.FactionRecord(f).BaseName) && data.Relations.Get(f, player) <= -20)
            .Select(s => world.ShownName("place", s.Town.Id, s.Town.Name)).Distinct().Take(2).ToList();
    }

    static List<Want> Climate(PopulationData data, Vector3 at)
    {
        string? group = data.BiomeGroupAt(new(at.X, at.Z)), name = group is null ? null : data.Db.Find(group)?.BaseName;
        if (name is null) return [];
        if (Dry.Contains(name)) return [Any("Water", 1.5f, 2, "Water", "Water Jug") with { Why = "It's dry out here" }];
        return Sick.Contains(name) ? [Kind("First aid and splint kits", 1.4f, 2.5f, Medicine) with { Why = "People get sick and hurt out here" }] : [];
    }

    static List<Want> Wants(World world, PopulationData data, Market market, int site, string town, People people, List<Want> climate)
    {
        var all = new Dictionary<string, Want>();
        void Add(Want want)
        {
            if (all.TryGetValue(want.Name, out var there)) want = want.Factor > there.Factor ? want with { Weight = Math.Max(want.Weight, there.Weight) } : there with { Weight = Math.Max(want.Weight, there.Weight) };
            all[want.Name] = want;
        }
        foreach (var want in Everyone) Add(want);
        foreach (var want in people.Wants) Add(want with { Why = site < 0 ? "Travellers pay extra" : $"People from {town} pay extra" });
        foreach (var want in climate) Add(want);
        if (site < 0) return [.. all.Values];
        var trader = new Trader(site, -1);
        var cultures = new[] { market.SiteCulture(site), market.FactionCulture(data.FactionOfSite(site)) };
        // What the game itself says is dear there. Something forbidden is wanted too, by fewer
        foreach (string record in cultures.Where(c => c is not null).SelectMany(c => c!.Prices.Keys).Distinct().Order(StringComparer.Ordinal))
        {
            float factor = market.CulturePrice(record, trader);
            if (factor <= 1.05f || market.Items.Info(record) is not { } info) continue;
            bool secret = cultures.Any(c => c?.Illegal.Contains(record) == true);
            Add(new Want(world.ShownName("item", record, info.Name), i => i.Id == record, MathF.Min(factor, 3), secret ? .5f : 1.5f, secret ? $"Forbidden in {town}, so some pay a lot for it" : $"People from {town} pay extra", secret));
        }
        // Two things they've run out of right now
        ulong key = Rng.Hash(world.Seed, (ulong)site, RngPurpose.Trade, 0x53686F70 + (ulong)(world.GameHours / ShortageHours));
        for (int i = 0; i < 2; i++)
        {
            string name = Goods[Rng.Int(key = Rng.Mix(key), Goods.Length)];
            if (cultures.Any(c => c?.Illegal.Any(r => market.Items.Info(r)?.BaseName == name) == true)) continue;
            Add(Item(name, 1.7f, 2) with { Why = $"{town} has run out for now" });
        }
        return [.. all.Values];
    }
}
