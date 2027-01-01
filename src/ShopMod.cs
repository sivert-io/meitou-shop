using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;
using Meitou.Simulation.Population;

namespace Shop;

// Shop: sell from your own base. Customers come in from the towns around it, and what they want depends on who lives there
public sealed class ShopMod : IMod
{
    internal static readonly ShopSettings Settings = new();

    public void Initialize(ModContext context)
    {
        Look.Warm();
        context.AddSettings(Settings);
        context.RegisterCommand("shop.do", new ShopCodec());
        context.RegisterCommand("shop.clerk", new ClerkCodec());
        context.AddUi(new ShopUi());
        context.RegisterSnapshotExtra("shop.view", new SharedCodec<(ShopView View, IReadOnlyDictionary<ulong, string> Clerks, IReadOnlySet<CharacterId> OnTheirOwn)>());
        context.AddSystem("shop", build =>
        {
            var population = build.Find<PopulationSystem>();
            return new ShopClans(() => new ShopSystem(population, context.Id, context.Folder));
        }, SystemAnchor.End);
        context.AddFrame(frame => ShopSystem.Receive(frame.Snapshot));
        var window = new ShopWindow(context);
        window.Register();
        context.AddFrame(window.Frame);
        context.AddKeyAction("open", "Open Shop", _ => window.Toggle());
    }
}

// Shown in the game under Settings, Mods
public sealed class ShopSettings
{
    [Setting("How many customers", Hint = "1 is a quiet shop, 3 is normal, 5 is a busy one", Min = 1, Max = 5, Step = 1)]
    public int Busy { get; set; } = 3;

    [Setting("How rich they are", Hint = "In percent. 100 is normal", Min = 25, Max = 300, Step = 25)]
    public int Rich { get; set; } = 100;

    [Setting("How much of each in the counter", Hint = "A clerk brings this many of each thing, and gets more when half are gone. Weapons and armour are two at most", Min = 2, Max = 50, Step = 1)]
    public int Shelf { get; set; } = 10;

    [Setting("Tell me what they bought", Hint = "A message when customers leave")]
    public bool Tell { get; set; } = true;
}

public enum Do : byte { Refresh, Open, Close, Cheap, Normal, Dear, Always, Never, Weapons, Armour }

// Site: which goods for Always and Never. Amount: how many to keep back for Always, the best grade that gets sold for Weapons and Armour
public sealed record ShopCommand(Do What, string Site = "", int Amount = 0) : SimCommand, IPausedCommand;

sealed class ShopCodec : ICommandCodec<ShopCommand>
{
    public void Write(BinaryWriter writer, ShopCommand command)
    {
        writer.Write((byte)command.What);
        writer.Write(command.Site);
        writer.Write(command.Amount);
    }

    public ShopCommand Read(BinaryReader reader, long tick)
    {
        var what = (Do)reader.ReadByte();
        return what > Do.Armour ? throw new InvalidDataException("Unknown shop command.") : new ShopCommand(what, reader.ReadString(), Math.Clamp(reader.ReadInt32(), -1, 100000)) { Tick = tick };
    }
}

public sealed record ClerkCommand(CharacterId Who, bool On) : SimCommand, IPausedCommand;

sealed class ClerkCodec : ICommandCodec<ClerkCommand>
{
    public void Write(BinaryWriter writer, ClerkCommand command)
    {
        writer.Write(command.Who.Slot);
        writer.Write(command.Who.Generation);
        writer.Write(command.On);
    }

    public ClerkCommand Read(BinaryReader reader, long tick) => new(new CharacterId(reader.ReadInt32(), reader.ReadInt32()), reader.ReadBoolean()) { Tick = tick };
}

// The row on your people's right-click menu
sealed class ShopUi : IUiExtension
{
    public string Id => "shop";

    public void Register(UiRegistration registration) => registration.AddMenuVerbs(context =>
    {
        if (context.Target.Kind != UiMenuTargetKind.Character || context.Target.Character is not { IsPlayer: true, Imprisoned: false, Animal: false } person || person.Body is { Dead: true } || Coop.Theirs(person) || Walker.OnTheirOwn.Contains(person.Id)) return [];
        bool on = ShopSystem.PublishedClerks.ContainsKey(person.LastingId.Value);
        return [new UiMenuVerb(on ? "Stop being shop clerk" : "Make shop clerk", () => context.Enqueue(new ClerkCommand(person.Id, !on) { Tick = context.Tick }))];
    });
}

// What the window shows. Extra: how much more than the normal price they pay, in percent
sealed record WantLine(string Name, int Extra, int Stock, int Stored, string Why);
sealed record SaleLine(string When, string Name, int Count, long Price, string Who);
sealed record StoreLine(string Name, string Holds);
sealed record ClerkLine(CharacterId Who, string Name, bool On, string Doing);
// Count: how many there are in storage. Shelf: how many are in a counter. Old: for sale because of its grade
sealed record GoodLine(string Key, string Name, int Count, int Shelf, bool On, int Keep, bool Old);
sealed record PlaceView(string Name, string From, string Status, IReadOnlyList<WantLine> Wants);
sealed record ShopView(IReadOnlyList<PlaceView> Places, IReadOnlyList<SaleLine> Sales, IReadOnlyList<StoreLine> Stores, IReadOnlyList<GoodLine> Goods, IReadOnlyList<ClerkLine> People, int Weapons, int Armour, string Missed, string Fame, string Trouble, long Today, long Total, bool Open, int Price)
{
    public static readonly ShopView Empty = new([], [], [], [], [], -1, -1, "", "", "", 0, 0, true, 0);
}
