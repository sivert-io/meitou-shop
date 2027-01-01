using System.Numerics;
using System.Text;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Construction;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;
using Meitou.Simulation.Trading;

namespace Shop;

// One simulation side for each clan
sealed class ShopClans(Func<ShopSystem> make) : PerClan<(ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn)>(make), ICharacterDeathObserver, IRelationChangeObserver, IModSaveData, IPausedCommandHandler
{
    protected override object Send(List<(int Clan, (ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn) View)> all) => Coop<(ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn)>.Send(all);

    public void Died(World world, in CharacterDeath death)
    {
        var copy = death;
        Each(world, brain => ((ShopSystem)brain).Died(world, copy));
    }

    public void RelationChanged(World world, in RelationChange change)
    {
        var copy = change;
        Each(world, brain => ((ShopSystem)brain).RelationChanged(world, copy));
    }
}

// Brings customers to your shop. They walk in from outside, look for what people want where they live, pay with their own money and go home
sealed partial class ShopSystem(PopulationSystem? population, string mod, string folder) : IModSaveData, ICharacterDeathObserver, IRelationChangeObserver, IClanBrain<(ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn)>
{
    const long ShowEveryMs = 500;
    const int LookEvery = 60, KnowFor = 30 * 60;            // how often new customers are thought about, and how long the wants are remembered
    const int OpenFrom = 7, OpenTo = 21;
    const float Near = 1200, Far = 2000, Detour = 4500;     // how far away customers show up: 120 to 200 metres, and the longest way in
    const double Longest = 5;                               // hours a visit may take before they go home anyway
    const int MostSales = 40;

    internal static volatile bool Wanted;
    internal static volatile ShopView Published = ShopView.Empty;

    // Somewhere you sell: an outpost, or a house in a town
    sealed class Place
    {
        public required string Key, Name;
        public readonly List<BuildSite> Sites = [];         // the shop counters
        public readonly List<(Inventory Grid, BuildSite Site)> Stock = [];              // what's in the counters. Customers buy from nothing else
        public readonly List<(Inventory Grid, BuildSite Site)> Other = [];      // your own storage, where only the clerks go
        public List<Home> Homes = [];
        public required Vector3 At;
    }

    sealed class Customer
    {
        public required CharacterId Id;
        public Walker Walk = new();
        public int Looks = 3;               // how many different things they still look for
        public long Until;                  // standing at the counter until this tick
        public bool Leaving, Gone;
        public string? Counter;             // the one they walk to
        public Want? After;                 // what they saw at another counter
    }

    sealed class Group
    {
        public required int Platoon;
        public required string Place;
        public required Home Home;
        public Vector2 From;
        public long Purse;
        public Vector3? Meet;               // how far they get when the way to the counter is locked: your gate or the door
        public double Since;
        public List<Customer>? People;
        public readonly SortedDictionary<string, int> Bought = new(StringComparer.Ordinal);
        public long Paid;
        public readonly HashSet<string> Missed = [];
        public bool Reached;
    }

    readonly record struct Sale(double Hour, string Record, string Name, int Count, long Price, string Who);

    readonly List<Group> _groups = [];
    readonly List<Sale> _sales = [];
    readonly SortedDictionary<string, int> _missed = new(StringComparer.Ordinal);      // what people asked for and didn't get, lately
    readonly Dictionary<string, (long Tick, List<Home> Homes)> _homes = [], _shownHomes = [];       // the window has its own, so looking at it changes nothing for the customers
    bool _open = true, _cleaned, _told, _toldStock, _toldShut;
    int _price;                     // -1 cheap, 0 normal, 1 dear
    float _fame = 25;               // 0 to 100. People come more often when the last ones went home happy
    long _total, _today, _day = -1;
    double _nextVisit = -1;
    int _roll, _lost;

    // Goods the clerks bring to the counter, and how many of them stay in storage. The key is the record and the grade
    readonly SortedDictionary<string, int> _goods = new(StringComparer.Ordinal);
    int _weapons = -1, _armour = -1;        // weapons and armour of this grade or worse go to the counter too. -1 is none

    // What people think of you after you hurt someone who only came by
    const double GrudgeHours = 30 * 24;     // for a killing. Half of it for knocking someone out
    float _fear;                            // 0 to 100. At 80 nobody dares to come
    readonly SortedDictionary<string, double> _grudges = new(StringComparer.Ordinal);       // faction to the hour it's over
    readonly HashSet<int> _peaceful = [], _before = [];         // who wasn't your enemy, this hour and the one before
    readonly Dictionary<CharacterId, bool> _hurt = [];          // who you knocked out, and whether it was a customer
    double _asked = -1;
    string _news = "";
    double _lastNews = -100;
    long _next;

    public (ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn) Shown => (Published, PublishedClerks, Walker.OnTheirOwn);

    object IClanBrain<(ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn)>.Blank => ((ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn))(ShopView.Empty, new Dictionary<ulong, string>(), new HashSet<CharacterId>());

    object IClanBrain<(ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn)>.Screen
    {
        get => Shown;
        set => Put(((ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn))value);
    }

    // On a player's side of a shared game
    internal static void Receive(WorldSnapshot snapshot) => Coop<(ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn)>.Receive(snapshot, Put);

    static void Put((ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn) got) => (Published, PublishedClerks, Walker.OnTheirOwn) = got;

    public void Ready(World world, bool fromSave)
    {
        if (!fromSave) Reset();
        _groups.Clear();
        _homes.Clear();
        _shownHomes.Clear();
        _peaceful.Clear();
        _before.Clear();
        _hurt.Clear();
        _toldStock = _toldShut = false;
        (_asked, _news, _lastNews) = (-1, "", -100);
        _cleaned = _told = false;
        _lost = 0;
        // The first look at the towns around you is slow, so it's done while the game loads and not when you open the window
        try { Publish(world); }
        catch (Exception) { }       // the window asks again when it opens
        _next = 0;
        Published = ShopView.Empty;
    }

    void Reset()
    {
        _sales.Clear();
        _missed.Clear();
        _goods.Clear();
        _clerks.Clear();
        _grudges.Clear();
        (_weapons, _armour, _fear) = (-1, -1, 0);
        (_open, _price, _fame, _total, _today, _day, _nextVisit, _roll) = (true, 0, 25, 0, 0, -1, -1, 0);
    }

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        bool ours = false;
        foreach (var command in commands)
        {
            if (command is ClerkCommand clerk)
            {
                SetClerk(world, clerk.Who, clerk.On);
                ours = true;
                continue;
            }
            if (command is not ShopCommand shop) continue;
            if (shop.What == Do.Refresh) Coop.Ask(world);
            ours = true;
            switch (shop.What)
            {
                case Do.Open: _open = true; break;
                case Do.Close: _open = false; break;
                case Do.Cheap: _price = -1; break;
                case Do.Normal: _price = 0; break;
                case Do.Dear: _price = 1; break;
                case Do.Always: _goods[shop.Site] = Math.Max(0, shop.Amount); break;
                case Do.Never: _goods.Remove(shop.Site); break;
                case Do.Weapons: _weapons = shop.Amount; break;
                case Do.Armour: _armour = shop.Amount; break;
            }
        }
        if (ours) Publish(world);
    }

    public void SlowWorld(World world)
    {
        if (world.Tick % 60 == 0) Walker.Note(world);
        if (population?._data is not { } data || world.SystemOf<TradeSystem>() is not { } trade) return;
        Test(world);
        if (!_cleaned) Clean(world);
        Reputation(world, data);
        if (world.Tick % Walker.StepTicks == 0)
        {
            var market = trade.Market(world);
            if (world.Tick % LookEvery == 0) KeepStorage(world);
            Stock(world);
            for (int i = _groups.Count - 1; i >= 0; i--)
                if (!Step(world, market, _groups[i])) _groups.RemoveAt(i);
            if (world.Tick % LookEvery == 0 && Clan.First) Forget(world);
            if (world.Tick % LookEvery == 0) Invite(world, data, market);
        }
        if ((Wanted || Coop.Asked) && Environment.TickCount64 >= _next) Publish(world);
    }

    // Customers from before a load have lost their thread, so new ones come instead
    void Clean(World world)
    {
        _cleaned = true;
        if (!Clan.First) return;     // the first clan does it for everyone
        foreach (var platoon in world.Platoons.All.Where(p => p.ModTags.TryGetValue(mod, out string? tag) && tag != Released).ToList())
            if (!population!.DespawnPlatoon(world, platoon.Id)) _cleaned = false;
    }

    const string Released = "released";

    // Customers who were let go walk around like anyone else, and are gone once nobody is near them anymore
    void Forget(World world)
    {
        foreach (var platoon in world.Platoons.All.Where(p => p.State == PlatoonState.Unloaded && p.ModTags.TryGetValue(mod, out string? tag) && tag == Released).ToList())
            population!.DespawnPlatoon(world, platoon.Id);
    }

    // ---- The shop

    // The game can sell straight from storage when "Shop stock" is on. With this mod nobody goes through your storage, so that stays off
    void KeepStorage(World world)
    {
        foreach (var machine in world.Machines.All)
        {
            if (!machine.ShopStock || world.Buildings.Find(machine.Site)?.Owner != Clan.Faction) continue;
            machine.ShopStock = false;
            if (_toldStock) continue;
            _toldStock = true;
            Clan.Post(world, "Shop: customers only buy from the counter now, so \"Shop stock\" on your storage is off.");
        }
    }

    List<Place> Places(World world)
    {
        int me = Clan.Faction;
        var places = new SortedDictionary<string, Place>(StringComparer.Ordinal);
        var storage = new List<(Inventory Grid, BuildSite Site, int Town)>();
        // A counter that a townsperson of the Fiefdom mod runs has its own goods and customers, and a box it burns things in isn't storage
        var theirs = Town.Shops(world);
        theirs.UnionWith(Town.Burning(world));
        foreach (var site in world.Buildings.All)
        {
            if (site.Owner != me || theirs.Contains(site.Id)) continue;
            int town = TownLookup.MemberKey(world.Buildings, site);
            if (PlayerShops.CounterOf(world, site, me) is not { } counter)
            {
                if (OwnStorage(world, site, me) is { } own) storage.Add((own, site, town));
                continue;
            }
            string? house = town > 0 ? null : PlayerShops.BuildingOf(world, site);
            string key = town > 0 ? "town " + town : house!;
            if (!places.TryGetValue(key, out var place))
                places[key] = place = new Place { At = site.Position, Key = key, Name = town > 0 ? world.Buildings.FindTown(town)?.Name ?? "Your outpost" : PlayerShops.NameOf(world, house!) };
            place.Sites.Add(site);
            place.Stock.Add((counter, site));
        }
        foreach (var (grid, site, town) in storage)
            if (places.Values.Where(p => town > 0 && p.Key == "town " + town || Walker.Flat(p.At, site.Position) < StorageNear).MinBy(p => Walker.Flat(p.At, site.Position)) is { } place) place.Other.Add((grid, site));
        return [.. places.Values];
    }

    const float StorageNear = 1500;         // storage outside the outpost still belongs to the shop when it's this close

    List<Home> HomesOf(World world, PopulationData data, Market market, Place place, bool shown = false)
    {
        var cache = shown ? _shownHomes : _homes;
        if (cache.TryGetValue(place.Key, out var known) && world.Tick - known.Tick < KnowFor && world.Tick >= known.Tick) return known.Homes;
        var homes = Region.Around(world, data, market, place.At);
        cache[place.Key] = (world.Tick, homes);
        return homes;
    }

    static bool ForSale(ItemInstance item) => !item.Unique && item.Quantity > 0 && item.Contents is not { Items.Count: > 0 };

    // Storage that's yours. Only clerks take from it
    static Inventory? OwnStorage(World world, BuildSite site, int me) =>
        site.Owner == me && site.Complete && !site.Destroyed && !site.Hibernated && world.Machines.Find(site.Id) is { Data.IsStorage: true, Storage: { } storage } && PlayerShops.CounterOf(world, site, me) is null ? storage : null;

    static string KeyOf(ItemInstance item) => item.Record + "|" + (ShopQuality.HasQuality(item.Type) ? ShopQuality.GradeOf(item.Type, item.GearLevel) : -1);

    bool Old(ItemInstance item) => item.Type switch
    {
        FcsRecordType.Weapon or FcsRecordType.Crossbow => ShopQuality.GradeOf(item.Type, item.GearLevel) <= _weapons,
        FcsRecordType.Armour => ShopQuality.GradeOf(item.Type, item.GearLevel) <= _armour,
        _ => false,
    };

    bool Always(ItemInstance item) => ForSale(item) && !item.LockedOn && !item.IsLocked && (Old(item) || _goods.ContainsKey(KeyOf(item)));

    // What's in the counters, or in just one of them
    static IEnumerable<(Inventory Grid, BuildSite Site, ItemInstance Item, ItemInfo Info)> Find(Market market, Place place, Want want, string? counter = null)
    {
        foreach (var (grid, site) in place.Stock)
        {
            if (counter is not null && site.Id != counter) continue;
            foreach (var item in grid.Items)
                if (ForSale(item) && market.Items.Info(item.Record) is { } info && want.Is(info)) yield return (grid, site, item, info);
        }
    }

    static readonly Want Anything = new("", _ => true, 1, 1, "");

    static bool Stocked(Market market, Place place) => Find(market, place, Anything).Any();

    // ---- New customers

    float Roll(World world) => Rng.Float(Rng.Hash(world.Seed, 0x53686F70, RngPurpose.Trade, (ulong)++_roll));

    void Invite(World world, PopulationData data, Market market)
    {
        long day = (long)(world.GameHours / 24);
        if (day != _day)
        {
            if (_day >= 0)
                foreach (string name in _missed.Keys.ToList()) if ((_missed[name] /= 2) == 0) _missed.Remove(name);
            (_day, _today) = (day, 0);
        }
        if (!_open || world.Hour is < OpenFrom or >= OpenTo && !Testing || Walker.Alarm) return;
        if (_nextVisit < 0) _nextVisit = world.GameHours + (Testing ? 0 : .4 + Roll(world));
        if (world.GameHours < _nextVisit) return;

        var places = Places(world).Where(p => Stocked(market, p)).ToList();
        int busy = ShopMod.Settings.Busy;
        if (_fear >= 80 && !Testing) { _nextVisit = world.GameHours + 1; return; }
        if (places.Count == 0 || _groups.Count > busy / 2) { _nextVisit = world.GameHours + .3; return; }

        var place = places[Math.Min((int)(Roll(world) * places.Count), places.Count - 1)];
        place.Homes = [.. HomesOf(world, data, market, place).Where(h => !Grudge(world, data, h.Faction))];
        // More people come to a shop that has what they need
        float fit = 0, all = 0;
        foreach (var home in place.Homes)
            foreach (var want in home.Wants)
            {
                all += want.Weight * home.Weight;
                if (Find(market, place, want).Any()) fit += want.Weight * home.Weight;
            }
        float pull = (.4f + .6f * (all > 0 ? fit / all : 0)) * (.6f + _fame / 100) * (_price < 0 ? 1.25f : _price > 0 ? .75f : 1);
        _nextVisit = world.GameHours + (Testing ? 1 : 3.0 / busy * 1.6 / Math.Max(pull, .2f) / Math.Max(1 - _fear / 100, .1f) * (.6 + .8 * Roll(world)));
        if (place.Homes.Count > 0) Bring(world, place);
    }

    void Bring(World world, Place place)
    {
        float roll = Roll(world) * place.Homes.Sum(h => h.Weight);
        var home = place.Homes[^1];
        foreach (var h in place.Homes) if ((roll -= h.Weight) < 0) { home = h; break; }
        var at = place.At;
        int most = 1 + (int)(Roll(world) * 3);
        float purse = (500 + 1100 * Roll(world)) * most * home.People.Wealth * ShopMod.Settings.Rich / 100;
        if (Roll(world) < .15f) purse *= 4;         // now and then someone with real money
        string[] squads = home.People.Squads;
        for (int i = 0; i < 6; i++)
        {
            string squad = squads[Math.Min((int)(Roll(world) * squads.Length), squads.Length - 1)];
            float turn = Roll(world) * MathF.Tau, far = Near + Roll(world) * (Far - Near);
            var spot = new Vector2(at.X + MathF.Cos(turn) * far, at.Z + MathF.Sin(turn) * far);
            if (!world.Walkability.IsWalkable(spot.X, spot.Y)) continue;
            var from = new Vector3(spot.X, world.Walkability.GroundHeight(spot.X, spot.Y, at.Y), spot.Y);
            if (!Way(world, place, from, out var meet))
            {
                Log(world, $"no way from {from}");
                continue;
            }
            int id = population!.SpawnPlatoon(world, home.Faction, squad, home.Site, spot, 0, 60, new SpawnOptions { Money = (long)purse, MaxMembers = most });
            if (id < 0) { Log(world, $"no {squad}"); continue; }
            var platoon = world.Platoons.Find(id)!;
            platoon.ModTags[mod] = "customer";
            PopulationSystem.HoldPlatoon(world, id, mod, true);
            _lost = 0;
            _groups.Add(new Group { Platoon = id, Place = place.Key, Home = home, From = platoon.Position, Purse = (long)purse, Meet = meet, Since = world.GameHours });
            Log(world, $"{home.Folk} from {home.Name}: {squad} x{platoon.Size} with {purse:0} at {spot}, meet {meet}");
            return;
        }
        if (!_told && ++_lost >= 3)
        {
            _told = true;
            Clan.Post(world, $"Shop: customers can't find a way to {place.Name}.");
        }
    }

    // Can they walk to the shop from here? If not, maybe to a locked gate or door of yours. meet is null when they can come all the way
    static bool Way(World world, Place place, Vector3 from, out Vector3? meet)
    {
        meet = null;
        var goal = GoalOf(world, place, from);
        if (Reaches(world, from, goal, 150, out var end)) return true;
        foreach (var gate in GatesOf(world, place).OrderBy(g => Walker.Flat(g, from)))
            if (Reaches(world, from, gate, 170, out var spot))
            {
                meet = spot;
                return true;
            }
        if (end is not { } door || Walker.Flat(door, goal) > 300) return false;
        meet = door;
        return true;
    }

    static bool Reaches(World world, Vector3 from, Vector3 to, float within, out Vector3? end)
    {
        end = null;
        if (world.Walkability.FindPath(from, to) is not { Found: true } path || path.Points.Count == 0) return false;
        float length = Walker.Flat(from, path.Points[0]);
        for (int i = 1; i < path.Points.Count; i++) length += Walker.Flat(path.Points[i - 1], path.Points[i]);
        if (length > Detour) return false;
        end = path.Points[^1];
        return end is { } last && Walker.Flat(last, to) < within;
    }

    static IEnumerable<Vector3> GatesOf(World world, Place place)
    {
        foreach (var site in world.Buildings.All)
            if (site.Owner == Clan.Faction && site.Complete && !site.Destroyed && Walker.Flat(site.Position, place.At) < Far && LockSystem.FirstDoor(world, site.Id) is { IsGate: true }) yield return site.Position;
    }

    static Vector3 GoalOf(World world, Place place, Vector3 from) => world.SystemOf<ProductionSystem>()?.MachineGoal(world, place.Sites[0].Id, from) ?? place.At;

    // ---- A visit

    // False when it's over
    bool Step(World world, Market market, Group g)
    {
        if (world.Platoons.Find(g.Platoon) is not { } platoon) return false;
        double spent = world.GameHours - g.Since;
        if (platoon.SquadId < 0 || world.Squads.Find(platoon.SquadId) is not { } squad)
        {
            if (spent < .5) return true;
            // Nobody's near enough to see them, so there's nobody to serve them either
            End(world, g, gone: true);
            return false;
        }
        if (g.People is null)
        {
            g.People = [.. squad.Members.Where(id => world.Characters.TryResolveNext(id, out int s) && world.Characters.Cold(s) is { Inventory: not null } c && !SquadRegistry.IsAnimal(c)).Select(id => new Customer { Id = id })];
            if (g.People.Count == 0) { End(world, g, gone: true); return false; }
            Log(world, $"here: {string.Join(", ", g.People.Select(c => c.Id))} with {squad.Money}");
            
        }
        var place = Places(world).Find(p => p.Key == g.Place);
        bool goHome = place is null || !_open || population?._data is { } data && Grudge(world, data, g.Home.Faction) || Walker.Alarm || spent > Longest;
        foreach (var c in g.People.ToList())
        {
            if (c.Gone) continue;
            // Somebody hired them: they're no customer anymore, and nobody sends them around
            if (world.Characters.TryResolveNext(c.Id, out int hired) && world.Characters.Cold(hired) is { } own && own.SquadId != platoon.SquadId)
            {
                c.Walk.Stop(world, hired, own);
                g.People.Remove(c);
                continue;
            }
            if (!world.Characters.TryResolveNext(c.Id, out int slot) || world.Characters.Cold(slot) is not { DiedTick: < 0, Medical: not { Incapacitated: true } } cold)
            {
                // One of them went down. The rest are on their own from here, like any other people out there
                Release(world, g);
                return false;
            }
            if (c.Leaving || goHome)
            {
                if (!c.Leaving) (c.Leaving, c.Walk) = (true, new Walker());
                var to = new Vector3(g.From.X, world.Walkability.GroundHeight(g.From.X, g.From.Y, world.Characters.Next[slot].Position.Y), g.From.Y);
                if (c.Walk.Reach(world, slot, cold, to, arm: 150) != Walk.Going) c.Gone = true;
                continue;
            }
            if (c.Until > world.Tick) continue;
            switch (g.Meet is { } meet ? c.Walk.Reach(world, slot, cold, meet, arm: 90) : c.Walk.Reach(world, slot, cold, CounterFor(world, market, place!, c).Position, c.Counter))
            {
                case Walk.There when g.Meet is not null:
                    // At a locked gate or door. They wait a moment for someone to open it, but nobody sells through a wall
                    if (Way(world, place!, world.Characters.Next[slot].Position, out var still) && still is null)
                    {
                        (g.Meet, c.Walk, c.Until) = (null, new Walker(), 0);
                        break;
                    }
                    if (c.Looks-- > 0) { (c.Until, c.Walk) = (world.Tick + 150, new Walker()); break; }
                    Say(world, c.Id, Roll(world) < .5f ? "It's locked. Pity." : "Closed? I walked all this way.");
                    if (!_toldShut)
                    {
                        _toldShut = true;
                        Clan.Post(world, $"Shop: customers can't get to the counter in {place!.Name}. Unlock the gate or the door during the day.");
                    }
                    (c.Leaving, c.Walk) = (true, new Walker());
                    break;
                case Walk.There:
                    g.Reached = true;
                    if (c.Until == 0) { c.Until = world.Tick + 90 + c.Id.Slot % 5 * 30; break; }        // has a look around first
                    if (c.Looks-- <= 0) { (c.Leaving, c.Walk) = (true, new Walker()); break; }
                    c.Until = world.Tick + 120;
                    Shopping(world, market, place!, g, c, squad, slot, cold);
                    c.Walk = new Walker();
                    break;
                case Walk.Failed:
                    // Somebody may have locked the gate just now
                    if (g.Meet is null && Way(world, place!, world.Characters.Next[slot].Position, out var other) && other is not null)
                    {
                        (g.Meet, c.Walk) = (other, new Walker());
                        break;
                    }
                    Log(world, $"{cold.Name} gives up: {c.Walk.Why}");
                    (c.Leaving, c.Walk) = (true, new Walker());
                    break;
            }
        }
        if (!g.People.TrueForAll(c => c.Gone)) return true;
        End(world, g, gone: true);
        return false;
    }

    BuildSite CounterFor(World world, Market market, Place place, Customer c)
    {
        if (place.Sites.Find(s => s.Id == c.Counter) is { } known) return known;
        var full = place.Sites.Where(s => Find(market, place, Anything, s.Id).Any()).ToList();
        if (full.Count == 0) full = place.Sites;
        var site = full[Math.Min((int)(Roll(world) * full.Count), full.Count - 1)];
        c.Counter = site.Id;
        return site;
    }

    // They stand at one counter and buy only what's in it. When another counter has what they want they walk over there
    void Shopping(World world, Market market, Place place, Group g, Customer c, Squad squad, int slot, CharacterCold cold)
    {
        // Something they want. After one disappointment they settle for what's there
        var wants = g.Home.Wants;
        if (g.Missed.Count > 0 && wants.Where(w => Find(market, place, w).Any()).ToList() is { Count: > 0 } here) wants = here;
        float roll = Roll(world) * wants.Sum(w => w.Weight);
        var want = wants[^1];
        foreach (var w in wants) if ((roll -= w.Weight) < 0) { want = w; break; }
        if (c.After is { } after) (want, c.After) = (after, null);
        var id = world.Characters.IdOf(slot);
        var found = Find(market, place, want, c.Counter).ToList();
        if (found.Count == 0 && Find(market, place, want).FirstOrDefault().Site is { } other)
        {
            (c.Counter, c.After, c.Looks) = (other.Id, want, c.Looks + 1);
            return;
        }
        if (found.Count == 0)
        {
            if (g.Missed.Add(want.Name)) _missed[want.Name] = _missed.GetValueOrDefault(want.Name) + 1;
            Say(world, id, Roll(world) < .5f ? $"No {want.Name.ToLowerInvariant()}? Pity." : $"I was hoping for {want.Name.ToLowerInvariant()}.");
            return;
        }
        var (grid, site, item, info) = found[Math.Min((int)(Roll(world) * found.Count), found.Count - 1)];
        var unit = item.WithQuantity(1);
        long normal = market.StackPrice(unit, false, Trader.None, Clan.Faction);
        double most = Math.Max(normal * want.Factor, 1);
        long price;
        if (world.Players.Exchange.CounterOf(site) is { } counter && counter.TryGetSalePrice(unit, out int own)) price = own;       // the price you put on it yourself
        else price = Math.Max(1, (long)(most * (_price < 0 ? .8 : _price > 0 ? 1.25 : 1)));
        double chance = price <= most * 1.02 ? 1 : price <= most * 1.3 ? .5 : 0;
        if (Roll(world) > chance)
        {
            Say(world, id, $"c.{price:N0} for that? Too much for me.");
            _fame = MathF.Max(0, _fame - .3f);
            return;
        }
        int count = info.IsFood ? 1 + (int)(Roll(world) * 4) : ShopQuality.HasQuality(item.Type) || normal > 1000 ? 1 : 1 + (int)(Roll(world) * 4);
        count = Math.Min(count, item.Quantity);
        int got = 0;
        string name = item.ShownName();
        while (got < count && item.Quantity > 0 && grid.Items.Contains(item) && g.Purse >= price)
        {
            unit = item.WithQuantity(1);
            TradeSystem.Place(cold.Inventory!, unit, 1);        // with no room in the bag they carry it off some other way
            TradeSystem.Take(grid, item, 1);
            g.Purse -= price;
            world.Players.Upkeep.Accounts.SettleSale(world, site, Clan.Me, price);
            got++;
        }
        if (got == 0)
        {
            Say(world, id, "I can't afford that.");
            return;
        }
        squad.Money = g.Purse;          // the game likes to give them its own idea of money, so the mod keeps count itself
        long paid = price * got;
        var at = world.Characters.Next[slot].Position;
        world.Floaters?.Enqueue(Floater.Price(id, at, paid));
        world.EmitSound(SoundKind.NpcBought, slot, at);
        if (want.Factor >= 1.25f && Roll(world) < .5f) Say(world, id, Roll(world) < .5f ? $"{name}! Hard to find back home." : $"Finally, {name.ToLowerInvariant()}.");
        g.Paid += paid;
        g.Bought[name] = g.Bought.GetValueOrDefault(name) + got;
        _total += paid;
        _today += paid;
        _sales.Insert(0, new Sale(world.GameHours, item.Record, name, got, paid, g.Home.Folk));
        if (_sales.Count > MostSales) _sales.RemoveRange(MostSales, _sales.Count - MostSales);
        Log(world, $"{cold.Name} buys {got} {name} for {paid} at {site.Name} {site.Id}, wanted {want.Name}, normal {normal}, {g.Purse} left");
    }

    void Say(World world, CharacterId who, string text)
    {
        Log(world, $"{who} says {text}");
        world.SystemOf<DialogueSystem>()?.Say(world, who, text, 4);
    }

    void End(World world, Group g, bool gone)
    {
        if (g.Reached)
        {
            _fame = Math.Clamp(_fame + (g.Bought.Count > 0 ? 3 : -4) - g.Missed.Count * .5f, 0, 100);
            if (ShopMod.Settings.Tell && g.Paid > 0)
                Clan.Post(world, $"Shop: {g.Home.Folk} bought {string.Join(", ", g.Bought.Select(b => b.Value > 1 ? $"{b.Key} x{b.Value}" : b.Key))} for c.{g.Paid:N0}.");
        }
        Log(world, $"over: {g.Home.Folk} reached {g.Reached} paid {g.Paid} missed {string.Join(", ", g.Missed)} fame {_fame:0}");
        if (gone && population!.DespawnPlatoon(world, g.Platoon)) return;
        Release(world, g);
    }

    void Release(World world, Group g)
    {
        Log(world, $"let go: {g.Home.Folk}");
        PopulationSystem.HoldPlatoon(world, g.Platoon, mod, false);
        if (world.Platoons.Find(g.Platoon) is { } platoon) platoon.ModTags[mod] = Released;
    }

    // ---- For the window

    void Publish(World world)
    {
        _next = Environment.TickCount64 + ShowEveryMs;
        if (population?._data is not { } data || world.SystemOf<TradeSystem>() is not { } trade) return;
        var market = trade.Market(world);
        int me = Clan.Faction;
        var places = new List<PlaceView>();
        var shown = Places(world);
        // What people want is good to know before there's a shop
        if (shown.Count == 0)
            foreach (var town in world.Buildings.Towns.Where(t => t.Owner == me).OrderBy(t => t.Number))
            {
                var place = new Place { Key = "town " + town.Number, Name = town.Name, At = town.Position };
                foreach (var site in world.Buildings.All)
                    if (site.Owner == me && TownLookup.MemberKey(world.Buildings, site) == town.Number && OwnStorage(world, site, me) is { } own) place.Other.Add((own, site));
                shown.Add(place);
            }
        foreach (var place in shown)
        {
            place.Homes = HomesOf(world, data, market, place, shown: true);
            var lines = new List<(float Order, WantLine Line)>();
            foreach (var same in place.Homes.SelectMany(h => h.Wants.Select(w => (Home: h, Want: w))).GroupBy(w => w.Want.Name))
            {
                var best = same.OrderByDescending(w => w.Want.Factor).First().Want;
                lines.Add((best.Factor * same.Max(w => w.Want.Weight * w.Home.Weight), new WantLine(best.Name, (int)MathF.Round((best.Factor - 1) * 100), Find(market, place, best).Sum(f => f.Item.Quantity), place.Other.SelectMany(o => o.Grid.Items).Where(i => ForSale(i) && market.Items.Info(i.Record) is { } info && best.Is(info)).Sum(i => i.Quantity), best.Why)));
            }
            int here = _groups.Where(g => g.Place == place.Key).Sum(g => g.People?.Count(c => !c.Gone) ?? 0);
            bool any = Stocked(market, place);
            bool gate = _groups.Exists(g => g.Place == place.Key && g.Meet is not null);
            string status = !_open ? "Closed" : place.Sites.Count == 0 ? "build a shop counter inside one of your buildings" : !any ? _clerks.Count == 0 ? "the counter is empty. Fill it, or pick a clerk" : "the counter is empty" : here > 0 && gate ? "Customers are stuck at a locked gate or door"
                : here > 0 ? here == 1 ? "1 customer right now" : $"{here} customers right now" : world.Hour is < OpenFrom or >= OpenTo ? $"Customers come from {OpenFrom}:00 to {OpenTo}:00" : "Waiting for customers";
            string from = string.Join(", ", place.Homes.Where(h => h.Name.Length > 0 && !Grudge(world, data, h.Faction)).Select(h => $"{h.Name} ({h.Folk})"));
            if (Region.Angry(world, data, place.At) is { Count: > 0 } angry) from += (from.Length > 0 ? ". " : "") + $"{string.Join(" and ", angry)} won't trade with you";
            places.Add(new PlaceView(place.Name, from, status, [.. lines.OrderByDescending(l => l.Order).Select(l => l.Line)]));
        }
        Published = new ShopView(places, [.. _sales.Select(s => new SaleLine(When(world, s.Hour), s.Name, s.Count, s.Price, s.Who))], [.. Stores(world, market, me)], Goods(world, market, shown), People(world), _weapons, _armour,
            string.Join(", ", _missed.OrderByDescending(m => m.Value).Take(4).Select(m => m.Key)),
            _fame < 15 ? "Hardly anyone knows your shop" : _fame < 40 ? "A few people know your shop" : _fame < 70 ? "People talk about your shop" : "Everyone around knows your shop", Trouble(world, data), _today, _total, _open, _price);
    }

    static string When(World world, double hour) => (long)(world.GameHours / 24) - (long)(hour / 24) is var days && days <= 0 ? $"{(int)(hour % 24):00}:{(int)(hour * 60 % 60):00}" : days == 1 ? "Yesterday" : $"{days} days ago";

    static IEnumerable<StoreLine> Stores(World world, Market market, int me)
    {
        foreach (var site in world.Buildings.All)
        {
            if (site.Owner != me || PlayerShops.CounterOf(world, site, me) is not { } counter) continue;
            string holds = string.Join(", ", counter.Items.GroupBy(i => i.ShownName()).Select(i => (Name: i.Key, Count: i.Sum(x => x.Quantity))).OrderByDescending(i => i.Count).ThenBy(i => i.Name, StringComparer.Ordinal).Select(i => i.Count > 1 ? $"{i.Name} x{i.Count}" : i.Name));
            yield return new StoreLine(site.CustomName ?? world.ShownName("place", site.Record, site.Name), holds);
        }
    }

    // Your people, the clerks first
    List<ClerkLine> People(World world)
    {
        PublishedClerks = _clerks.ToDictionary(c => c.Key, c => c.Value.Doing);
        return [.. Walker.People(world).Select(p => _clerks.TryGetValue(p.Cold.LastingId.Value, out var c) ? new ClerkLine(p.Id, p.Cold.Name, true, c.Doing) : new ClerkLine(p.Id, p.Cold.Name, false, ""))
            .OrderByDescending(l => l.On).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)];
    }

    List<GoodLine> Goods(World world, Market market, List<Place> places)
    {
        var lines = new Dictionary<string, GoodLine>();
        foreach (var (grid, counter) in places.SelectMany(p => p.Other.Select(o => (o.Grid, false)).Concat(p.Stock.Select(s => (s.Grid, true)))))
            foreach (var item in grid.Items)
            {
                if (!ForSale(item) || item.LockedOn || item.IsLocked) continue;
                string key = KeyOf(item);
                if (!lines.TryGetValue(key, out var line)) line = new GoodLine(key, ShopQuality.LabelWithGrade(item).Trim(), 0, 0, _goods.ContainsKey(key), _goods.GetValueOrDefault(key), Old(item));
                lines[key] = counter ? line with { Shelf = line.Shelf + item.Quantity } : line with { Count = line.Count + item.Quantity };
            }
        // Sold out, but still on the list
        foreach (var (key, keep) in _goods)
            if (!lines.ContainsKey(key) && key.LastIndexOf('|') is var cut and > 0 && market.Items.Info(key[..cut]) is { } info)
                lines[key] = new GoodLine(key, world.ShownName("item", info.Id, info.Name), 0, 0, true, keep, false);
        return [.. lines.Values.OrderByDescending(l => l.On || l.Old).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)];
    }

    // ---- What people think of you

    // The English name, so a grudge lasts when the game's language changes
    static string NameOf(PopulationData data, int faction) => data.FactionRecord(faction).BaseName;

    // Saves from before 0.1.2 have the translated name
    bool Grudge(World world, PopulationData data, int faction) =>
        Math.Max(_grudges.GetValueOrDefault(NameOf(data, faction)), _grudges.GetValueOrDefault(data.FactionRecord(faction).Name)) > world.GameHours;

    // The game's own relations count as well: a town that dislikes you sends nobody
    void Reputation(World world, PopulationData data)
    {
        if (world.GameHours >= _asked || _asked - world.GameHours > 2)
        {
            if (_asked >= 0) _fear = MathF.Max(0, _fear - .05f);
            _asked = world.GameHours + 1;
            _before.Clear();
            _before.UnionWith(_peaceful);
            _peaceful.Clear();
            _peaceful.UnionWith(Region.Peaceful(world, data));
            foreach (string over in _grudges.Where(g => g.Value <= world.GameHours).Select(g => g.Key).ToList()) _grudges.Remove(over);
            // Whoever is back on their feet got away with it. What happens to them later isn't on you
            foreach (var up in _hurt.Keys.Where(id => !world.Characters.TryResolveNext(id, out int s) || world.Characters.Cold(s)?.Medical is not { Incapacitated: true }).ToList()) _hurt.Remove(up);
        }
        if (_news.Length == 0) return;
        if (world.GameHours - _lastNews > 6)
        {
            Clan.Post(world, _news);
            _lastNews = world.GameHours;
        }
        _news = "";
    }

    bool IsCustomer(CharacterId who) => _groups.Exists(g => g.People?.Exists(c => c.Id == who) == true);

    public void Died(World world, in CharacterDeath death)
    {
        int me = Clan.Faction;
        var who = death.Victim;
        if (death.Faction == me || death.Faction < 0) return;
        // Bleeding to death after you knocked them out is on you too
        bool hurt = _hurt.Remove(who, out bool wasCustomer), customer = wasCustomer || IsCustomer(who);
        if (death.KillerFaction == me || hurt) Blame(world, death.Faction, customer, killed: true);
        else if (customer)
        {
            // Not your fault, but nobody likes to walk to a shop where people die
            _fear = MathF.Min(100, _fear + 8);
            _news = "Shop: a customer died on the way to you. People are a bit more careful now.";
            Log(world, $"customer died, fear {_fear:0}");
        }
    }

    public void RelationChanged(World world, in RelationChange change)
    {
        var cause = change.Cause;
        if (cause.Type != RelationCauseType.Deed || cause.Deed is not (RelationEventKind.Knockout or RelationEventKind.KnockoutMinor) || change.Towards != Clan.Faction) return;
        if (!world.Characters.TryResolveNext(cause.Actor, out int slot) || world.Characters.Cold(slot)?.Faction != Clan.Faction) return;
        bool customer = IsCustomer(cause.Target);
        if (_hurt.TryAdd(cause.Target, customer)) Blame(world, change.Faction, customer, killed: false);
    }

    void Blame(World world, int faction, bool customer, bool killed)
    {
        // Whoever was your enemy already had it coming, as far as other people care
        if (population?._data is not { } data || !_peaceful.Contains(faction) && !_before.Contains(faction)) return;
        float much = (killed ? 20 : 8) * (customer ? 1.5f : 1);
        _fear = MathF.Min(100, _fear + much);
        _fame = MathF.Max(0, _fame - much / 2);
        string name = NameOf(data, faction);
        _grudges[name] = Math.Max(_grudges.GetValueOrDefault(name), world.GameHours + (killed ? GrudgeHours : GrudgeHours / 2));
        _news = $"Shop: people heard {(killed ? "you killed" : "you attacked")} {(customer ? "a customer" : "someone who did nothing to you")}. {data.ShownFactionName(faction)} won't come for {(killed ? "a month" : "two weeks")}.";
        Log(world, $"blame {name} customer {customer} killed {killed} fear {_fear:0} fame {_fame:0}");
    }

    string Trouble(World world, PopulationData data)
    {
        string fear = _fear >= 80 ? "People are afraid of you, so nobody comes" : _fear >= 40 ? "Word is out that you're dangerous. A lot of people stay away" : _fear >= 10 ? "Some people have heard you're dangerous" : "";
        var angry = _grudges.Where(g => g.Value > world.GameHours).Select(g => (Faction: data.Factions.ToList().FindIndex(f => f.BaseName == g.Key || f.Name == g.Key), Days: (int)Math.Ceiling((g.Value - world.GameHours) / 24))).Where(g => g.Faction >= 0).Take(2)
            .Select(g => $"{data.ShownFactionName(g.Faction)} won't come for {(g.Days == 1 ? "another day" : $"{g.Days} days")}");
        return string.Join(". ", new[] { fear, string.Join(". ", angry) }.Where(s => s.Length > 0));
    }

    // ---- Saving

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(3);
        w.Write(_open);
        w.Write(_price);
        w.Write(_fame);
        w.Write(_total);
        w.Write(_today);
        w.Write(_day);
        w.Write(_nextVisit);
        w.Write(_roll);
        w.Write(_missed.Count);
        foreach (var (name, count) in _missed) { w.Write(name); w.Write(count); }
        w.Write(_sales.Count);
        foreach (var s in _sales) { w.Write(s.Hour); w.Write(s.Record); w.Write(s.Name); w.Write(s.Count); w.Write(s.Price); w.Write(s.Who); }
        w.Write(_weapons);
        w.Write(_armour);
        w.Write(_goods.Count);
        foreach (var (key, keep) in _goods) { w.Write(key); w.Write(keep); }
        w.Write(_fear);
        w.Write(_grudges.Count);
        foreach (var (name, until) in _grudges) { w.Write(name); w.Write(until); }
        w.Write(_clerks.Count);
        foreach (var (id, c) in _clerks)
        {
            w.Write(id);
            w.Write(c.Count > 0 ? c.Key : "");
            w.Write(c.Name);
            w.Write(c.Count);
            w.Write(c.To);
        }
    }

    public void Read(Stream stream)
    {
        using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        Reset();
        int version = r.ReadInt32();
        if (version is < 1 or > 3) return;
        _open = r.ReadBoolean();
        _price = Math.Clamp(r.ReadInt32(), -1, 1);
        _fame = r.ReadSingle();
        _total = r.ReadInt64();
        _today = r.ReadInt64();
        _day = r.ReadInt64();
        _nextVisit = r.ReadDouble();
        _roll = r.ReadInt32();
        for (int i = r.ReadInt32(); i > 0; i--) { string name = r.ReadString(); _missed[name] = r.ReadInt32(); }
        for (int i = r.ReadInt32(); i > 0; i--) _sales.Add(new Sale(r.ReadDouble(), r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt64(), r.ReadString()));
        if (version < 2) return;
        _weapons = r.ReadInt32();
        _armour = r.ReadInt32();
        for (int i = r.ReadInt32(); i > 0; i--) { string key = r.ReadString(); _goods[key] = r.ReadInt32(); }
        _fear = r.ReadSingle();
        for (int i = r.ReadInt32(); i > 0; i--) { string name = r.ReadString(); _grudges[name] = r.ReadDouble(); }
        if (version < 3) return;
        for (int i = r.ReadInt32(); i > 0; i--) _clerks[r.ReadUInt64()] = new Clerk { Key = r.ReadString(), Name = r.ReadString(), Count = r.ReadInt32(), To = r.ReadString() };
    }

    // For testing: MEITOU_SHOP_TEST=2 brings customers all the time and writes test.txt. 1 also writes what people want around a few towns
    static readonly bool Testing = Environment.GetEnvironmentVariable("MEITOU_SHOP_TEST") is "1" or "2";
    bool _tested;

    void Test(World world)
    {
        if (!Testing || _tested) return;
        _tested = true;
        if (population?._data is not { } data || world.SystemOf<TradeSystem>() is not { } trade) return;
        // What people want around a few towns far from each other
        if (Environment.GetEnvironmentVariable("MEITOU_SHOP_TEST") == "1")
            foreach (var site in data.Sites.Where(s => data.Db.Find(s.Town.Id)?.BaseName is "Squin" or "Stack" or "Heft" or "Shark" or "Black Desert City" or "Mourn" or "Flats Lagoon" or "Mongrel" or "Hive Village" or "Catun"))
                Log(world, $"NEAR {site.Town.Name}: {string.Join(" / ", Region.Around(world, data, trade.Market(world), site.Position).Select(h => $"{h.Name} ({h.Folk}) {string.Join(", ", h.Wants.Where(w => w.Factor >= 1.2f).Select(w => $"{w.Name} {w.Factor:0.0}"))}"))}");
        foreach (var place in Places(world))
        {
            Log(world, $"PLACE {place.Key} {place.Name} at {place.At}, {place.Sites.Count} storages, {data.BiomeGroupAt(new(place.At.X, place.At.Z))}");
            foreach (var home in HomesOf(world, data, trade.Market(world), place))
                Log(world, $"HOME {home.Name} {home.Folk} {home.Weight}: {string.Join("; ", home.Wants.Select(w => $"{w.Name} {w.Factor:0.00} w{w.Weight} ({w.Why}) stock {Find(trade.Market(world), place, w).Sum(f => f.Item.Quantity)}"))}");
        }
    }

    void Log(World world, string text)
    {
        if (!Testing) return;
        try { File.AppendAllText(Path.Combine(folder, "test.txt"), $"{world.Tick} {text}\n"); }
        catch (IOException) { }
    }
}
