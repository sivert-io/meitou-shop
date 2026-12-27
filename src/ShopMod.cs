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
        context.AddSettings(Settings);
        context.RegisterCommand("shop.do", new ShopCodec());
        context.AddSystem("shop", build => new ShopSystem(build.Find<PopulationSystem>(), context.Id, context.Folder), SystemAnchor.End);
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

    [Setting("Tell me what they bought", Hint = "A message when customers leave")]
    public bool Tell { get; set; } = true;
}

public enum Do : byte { Refresh, Open, Close, Cheap, Normal, Dear, Sell, Keep }

// Site: which storage, for Sell and Keep
public sealed record ShopCommand(Do What, string Site = "") : SimCommand, IPausedCommand;

sealed class ShopCodec : ICommandCodec<ShopCommand>
{
    public void Write(BinaryWriter writer, ShopCommand command)
    {
        writer.Write((byte)command.What);
        writer.Write(command.Site);
    }

    public ShopCommand Read(BinaryReader reader, long tick)
    {
        var what = (Do)reader.ReadByte();
        return what > Do.Keep ? throw new InvalidDataException("Unknown shop command.") : new ShopCommand(what, reader.ReadString()) { Tick = tick };
    }
}

// What the window shows. Extra: how much more than the normal price they pay, in percent
sealed record WantLine(string Name, int Extra, int Stock, string Why);
sealed record SaleLine(string When, string Name, int Count, long Price, string Who);
sealed record StoreLine(string Site, string Name, string Holds, bool On, bool Counter);
sealed record PlaceView(string Name, string From, string Status, IReadOnlyList<WantLine> Wants);
sealed record ShopView(IReadOnlyList<PlaceView> Places, IReadOnlyList<SaleLine> Sales, IReadOnlyList<StoreLine> Stores, string Missed, string Fame, long Today, long Total, bool Open, int Price)
{
    public static readonly ShopView Empty = new([], [], [], "", "", 0, 0, true, 0);
}
