using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Trading;

namespace Shop;

// The people who keep the counter filled. A clerk walks to your storage, takes some goods, walks to the counter and puts them in
sealed partial class ShopSystem
{
    const float ClerkRange = 3000;          // a clerk further away than this isn't at work
    const int RestTicks = 30 * 4, SulkTicks = 30 * 30, BadTicks = 30 * 300;      // how long until they look for work again, and how long after they couldn't get somewhere

    sealed class Clerk
    {
        public string Key = "", Name = "", From = "", To = "";      // what they fetch or carry, the storage they get it from and the counter it goes in
        public int Count;                   // how many they have on them for the counter
        public Walker Walk = new();
        public long Until;
        public string Doing = "";
        public bool Away;                   // dead, in a cage or offline
        public readonly Dictionary<string, long> Bad = [];      // where they couldn't get to, until this tick
    }

    internal static volatile IReadOnlyDictionary<ulong, string> PublishedClerks = new Dictionary<ulong, string>();

    readonly SortedDictionary<ulong, Clerk> _clerks = [];

    void SetClerk(World world, CharacterId who, bool on)
    {
        if (!world.Characters.TryResolveNext(who, out int slot) || Clan.Ours(world, slot) is not { IsPlayer: true, DiedTick: < 0 } cold || SquadRegistry.IsAnimal(cold) || !Walker.Led(world, cold)) return;
        ulong id = world.LastingIds.GetOrGive(who).Value;
        if (on) _clerks.TryAdd(id, new Clerk());
        else if (_clerks.Remove(id, out var gone)) gone.Walk.Stop(world, slot, cold);
    }

    // Gear comes one or two at a time, everything else in the amount from the settings
    static int ShelfOf(string key) => key.EndsWith("|-1", StringComparison.Ordinal) ? ShopMod.Settings.Shelf : Math.Min(2, ShopMod.Settings.Shelf);

    static int CountOf(Inventory grid, string key) => grid.Items.Where(i => i.Quantity > 0 && KeyOf(i) == key).Sum(i => i.Quantity);

    static bool Fits(Inventory counter, ItemInstance item)
    {
        string section = item.Section;
        item.Section = "main";
        bool room = counter.HasRoomFor(item);
        item.Section = section;
        return room;
    }

    static List<(Inventory Grid, ItemInstance Item)> Carried(CharacterCold cold, string key)
    {
        var bag = cold.Inventory!;
        var all = bag.Items.Where(i => i.Section == "main").Select(i => (bag, i)).ToList();
        if (bag.Backpack?.Contents is { } pack) all.AddRange(pack.Items.Select(i => (pack, i)));
        return all.FindAll(c => c.i.Quantity > 0 && KeyOf(c.i) == key);
    }

    void Stock(World world)
    {
        if (_clerks.Count == 0) return;
        List<Place>? places = null;
        var people = Walker.People(world).ToList();
        foreach (var (id, c) in _clerks.ToList())
        {
            c.Away = !people.Exists(p => p.Cold.LastingId.Value == id);
            if (c.Away && world.Characters.TryResolveNext(world.LastingIds.Find(new LastingId(id)), out int gone) && (world.Characters.Cold(gone) is not { DiedTick: < 0 } there || !Clan.Mine(there))) _clerks.Remove(id);
        }
        foreach (var (slot, id, cold, at) in people)
        {
            if (!_clerks.TryGetValue(cold.LastingId.Value, out var c)) continue;
            if (Walker.Alarm || !_open || world.Hour is < OpenFrom - 1 or >= OpenTo && c.Count == 0 && !Testing)
            {
                c.Walk.Stop(world, slot, cold);
                (c.Walk, c.Doing) = (new Walker(), Walker.Alarm ? "Hiding from the alarm" : !_open ? "Free, the shop is closed" : "Free until morning");
                if (c.Count == 0) (c.Key, c.From, c.To) = ("", "", "");
                continue;
            }
            if (c.Until > world.Tick && c.Until - world.Tick <= SulkTicks) continue;
            places ??= Places(world);
            var near = places.Where(p => Walker.Flat(p.At, at) < ClerkRange).OrderBy(p => Walker.Flat(p.At, at)).ToList();
            if (c.Count > 0) Deliver(world, near, c, slot, cold);
            else if (c.From.Length > 0) Fetch(world, near, c, slot, cold);
            else Look(world, near, c, id, at);
        }
    }

    void Look(World world, List<Place> near, Clerk c, CharacterId who, Vector3 at)
    {
        c.Until = world.Tick + RestTicks;
        c.Doing = near.Count == 0 ? "Too far from the counter" : "Nothing to bring right now";
        foreach (var place in near)
        {
            (string Key, float Fill, ItemInstance Item)? best = null;
            var open = place.Other.FindAll(o => !Shut(world, c, o.Site) && MayTake(world, who, o.Site));
            foreach (var (grid, _) in open)
                foreach (var item in grid.Items)
                {
                    if (!Always(item)) continue;
                    string key = KeyOf(item);
                    if (best?.Key == key) continue;
                    int shelf = ShelfOf(key), have = place.Stock.Sum(s => CountOf(s.Grid, key)) + _clerks.Values.Where(o => o != c && !o.Away && o.Key == key).Sum(o => Math.Max(o.Count, shelf));
                    // Not for every single thing that's sold: they go when half of it is gone
                    if (have * 2 > shelf || Spare(place, key) <= 0) continue;
                    float fill = (float)have / shelf;
                    if (best is { } b && (fill > b.Fill || fill == b.Fill && string.CompareOrdinal(key, b.Key) >= 0) || !place.Stock.Exists(s => Fits(s.Grid, item))) continue;
                    best = (key, fill, item);
                }
            if (best is not { } goods) continue;
            var from = open.Where(o => ToSell(o.Grid, goods.Key) > 0).MinBy(o => Walker.Flat(o.Site.Position, at)).Site;
            (c.Key, c.Name, c.From, c.To, c.Walk, c.Until) = (goods.Key, goods.Item.ShownName(), from.Id, ShelfFor(place, goods.Key, goods.Item).Id, new Walker(), 0);
            c.Doing = $"Getting {c.Name}";
            return;
        }
    }

    // The counter that already has some of it, else the one with the least in it, so every counter gets something
    static BuildSite ShelfFor(Place place, string key, ItemInstance item) =>
        place.Stock.Where(s => Fits(s.Grid, item)).OrderByDescending(s => CountOf(s.Grid, key) > 0).ThenBy(s => s.Grid.Items.Count).ThenBy(s => s.Site.Id, StringComparer.Ordinal).First().Site;

    // Storage set to Forbidden for taking is left alone
    static bool MayTake(World world, CharacterId who, BuildSite site) => world.StorageRank(who, site.Id, StorageUse.Take, null) != StoragePriority.Forbidden;

    // How many of it the clerks may take. A backpack with something in it isn't for sale
    int ToSell(Inventory grid, string key) => grid.Items.Where(i => KeyOf(i) == key && Always(i)).Sum(i => i.Quantity);

    // Somewhere they couldn't get to. They try it again after a while
    static bool Shut(World world, Clerk c, BuildSite site) => c.Bad.TryGetValue(site.Id, out long until) && until > world.Tick;

    // How many may go to the counter and still leave what you want to keep
    int Spare(Place place, string key) => place.Other.Sum(o => ToSell(o.Grid, key)) - _goods.GetValueOrDefault(key);

    void Fetch(World world, List<Place> near, Clerk c, int slot, CharacterCold cold)
    {
        var place = near.Find(p => p.Other.Exists(o => o.Site.Id == c.From) && p.Stock.Exists(s => s.Site.Id == c.To));
        if (place is null || !MayTake(world, world.Characters.IdOf(slot), place.Other.Find(o => o.Site.Id == c.From).Site) || Spare(place, c.Key) <= 0 || place.Other.Find(o => o.Site.Id == c.From).Grid is not { } grid || grid.Items.Find(i => KeyOf(i) == c.Key && Always(i)) is null)
        {
            Drop(world, c, slot, cold);
            return;
        }
        switch (c.Walk.Reach(world, slot, cold, place.Other.Find(o => o.Site.Id == c.From).Site.Position, c.From))
        {
            case Walk.Going: return;
            case Walk.Failed:
                Log(world, $"CLERK {cold.Name} can't get to storage {c.From}: {c.Walk.Why}");
                c.Bad[c.From] = world.Tick + BadTicks;
                Drop(world, c, slot, cold);
                (c.Until, c.Doing) = (world.Tick + SulkTicks, "Couldn't get to the storage");
                return;
        }
        int want = Math.Min(ShelfOf(c.Key) - place.Stock.Sum(s => CountOf(s.Grid, c.Key)), Spare(place, c.Key));
        foreach (var item in grid.Items.Where(i => KeyOf(i) == c.Key && Always(i)).ToList())
        {
            if (c.Count >= want) break;
            c.Count += InventoryCommands.MoveUnits(grid, item, Math.Min(want - c.Count, item.Quantity), cold.Inventory!);
        }
        world.Machines.Touch();
        (c.From, c.Walk) = ("", new Walker());
        Log(world, $"CLERK {cold.Name} took {c.Count} {c.Name}, {Spare(place, c.Key)} to spare left");
        if (c.Count == 0)
        {
            Drop(world, c, slot, cold);
            (c.Until, c.Doing) = (world.Tick + SulkTicks, "Has no room in their bag");
            return;
        }
        // Off at once, or their other jobs may put it back
        Deliver(world, near, c, slot, cold);
    }

    void Deliver(World world, List<Place> near, Clerk c, int slot, CharacterCold cold)
    {
        var goods = Carried(cold, c.Key);
        c.Count = Math.Min(c.Count, goods.Sum(g => g.Item.Quantity));
        if (c.Count == 0)
        {
            Drop(world, c, slot, cold);
            return;
        }
        // To a counter with room, or back to the storage when they have all filled up
        var stops = near.SelectMany(p => p.Stock).Where(s => Fits(s.Grid, goods[0].Item)).ToList();
        bool back = stops.Count == 0;
        if (back) stops = [.. near.SelectMany(p => p.Other).Where(o => world.Machines.Find(o.Site.Id) is { Closed: false } m && m.Data.TakesLoot(goods[0].Item.Record, goods[0].Item.Type) && Fits(o.Grid, goods[0].Item))];
        if (stops.Count == 0)
        {
            (c.Until, c.Doing) = (world.Tick + RestTicks, $"Nowhere to put {c.Name} x{c.Count}");
            return;
        }
        if (stops.Exists(s => !Shut(world, c, s.Site))) stops.RemoveAll(s => Shut(world, c, s.Site));
        int at = stops.FindIndex(s => s.Site.Id == c.To);
        if (at < 0) (at, c.Walk) = (0, new Walker());
        var (grid, site) = stops[at];
        c.To = site.Id;
        c.Doing = back ? $"Taking {c.Name} x{c.Count} back" : $"Bringing {c.Name} x{c.Count}";
        switch (c.Walk.Reach(world, slot, cold, site.Position, site.Id))
        {
            case Walk.Going: return;
            case Walk.Failed:
                Log(world, $"CLERK {cold.Name} can't get to {site.Name}: {c.Walk.Why}");
                c.Bad[site.Id] = world.Tick + BadTicks;
                (c.Walk, c.Until, c.Doing) = (new Walker(), world.Tick + SulkTicks, back ? "Couldn't get to the storage" : "Couldn't get to the counter");
                return;
        }
        int put = 0;
        foreach (var (bag, item) in goods)
            if (put < c.Count) put += InventoryCommands.MoveUnits(bag, item, Math.Min(c.Count - put, item.Quantity), grid);
        c.Count -= put;
        world.Machines.Touch();
        c.Walk = new Walker();
        Log(world, $"CLERK {cold.Name} put {put} {c.Name} in {site.Name}, {c.Count} left on them");
        if (c.Count == 0) Drop(world, c, slot, cold);
    }

    static void Drop(World world, Clerk c, int slot, CharacterCold cold)
    {
        c.Walk.Stop(world, slot, cold);
        (c.Key, c.Name, c.From, c.To, c.Count, c.Walk, c.Doing) = ("", "", "", "", 0, new Walker(), "Nothing to bring right now");
    }
}
