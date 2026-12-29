using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui.Hud;
using Meitou.Modding;

namespace Shop;

// Four pages: what people around here want, which goods the clerks bring to the counter, who the clerks are, and what has been sold
sealed class ShopWindow(ModContext context)
{
    const string Id = "shop";
    const float Width = 640, Height = 600;

    static readonly string[] Pages = ["What they want", "What I sell", "Clerks", "Sold"];
    static readonly int[] Keeps = [0, 5, 10, 20, 30, 50, 100, 200, 500];
    static readonly string[] Weapons = ["None", "Rusted", "Refitted", "Catun", "Mk"], Armour = ["None", "Prototype", "Shoddy", "Standard", "High"];

    bool _noWindow, _broken;
    long _asked;
    int _page, _place;

    public void Register()
    {
        foreach (string name in new[] { Id, "mod:" + context.Id + ":" + Id })
            context.MeitouUi.AddPanel(name, new MeitouPanelOptions("Shop", Width, Height), (_, canvas, rect) => DrawSafely(canvas, rect));
        ModMenu.Add(context, "shop", 17, quick: false, (canvas, rect, _) =>
        {
            bool pressed = canvas.Button("shop-pill", rect, "Shop", selected: context.Interface.IsWindowOpen(Id), tooltip: "Sell from your own base, and see what people around it want");
            if (pressed) Toggle();
            return pressed;
        });
    }

    public void Toggle()
    {
        if (context.Interface.IsWindowOpen(Id)) context.Interface.CloseWindow(Id);
        else if (!context.Interface.OpenWindow(Id)) _noWindow = true;
    }

    public void Frame(ModFrame frame)
    {
        if (_noWindow)
        {
            _noWindow = false;
            frame.Notify(context.MeitouUi.Active ? "Shop can't open its window. Meitou's log.txt says why." : "Shop only works with the Meitou interface, not the classic one.", error: true);
        }
        ShopSystem.Wanted = context.Interface.IsWindowOpen(Id);
        if (!ShopSystem.Wanted) _broken = false;
        // The simulation's own turns don't come while paused
        if (ShopSystem.Wanted && frame.Paused && Environment.TickCount64 - _asked > 500)
        {
            _asked = Environment.TickCount64;
            Send(Do.Refresh);
        }
    }

    void Send(Do what, string site = "", int amount = 0) => context.Enqueue(new ShopCommand(what, site, amount) { Tick = context.Tick });

    // The game keeps a window shut for good once drawing it fails, so a failure stays in here
    void DrawSafely(IMeitouCanvas c, UiRect r)
    {
        if (!_broken)
        {
            try
            {
                Draw(c, r);
                return;
            }
            catch (Exception e)
            {
                _broken = true;
                context.LogError("The window failed: " + e);
            }
        }
        float s = c.Scale;
        c.Text("Something went wrong. Close this and open it again.", r.X + 10 * s, r.Y + 30 * s, 12, c.Tokens.BadBright);
        c.Text("If it keeps happening, send me Meitou's log.txt.", r.X + 10 * s, r.Y + 50 * s, 12, c.Tokens.GreyedBright);
    }

    void Draw(IMeitouCanvas c, UiRect r)
    {
        var view = ShopSystem.Published;
        var t = c.Tokens;
        float s = c.Scale, pad = 12 * s, x = r.X + pad, y = r.Y + 9 * s, w = r.Width - 2 * pad;

        int page = Look.Options(c, "page", new UiRect(x, y, w, 28 * s), [.. Pages.Select(p => (p, (string?)null))], _page);
        if (page >= 0) _page = page;
        y += 28 * s + 14 * s;

        float foot = r.Y + r.Height - 46 * s, by = foot + 9 * s, bh = 32 * s, bottom = foot - 10 * s;
        if (_page == 0) Wants(c, view, x, y, w, bottom);
        else if (_page == 1) Goods(c, view, x, y, w, bottom);
        else if (_page == 2) Clerks(c, view, x, y, w, bottom);
        else Sold(c, view, x, y, w, bottom);

        c.Rule(x, foot, w, soft: true);
        if (c.StanceToggle("open", new UiRect(x, by, 130 * s, bh), "Shop open", view.Open, tooltip: view.Open ? "Customers are welcome. Press to close the shop" : "Nobody comes. Press to open the shop")) Send(view.Open ? Do.Close : Do.Open);
        float prices = 270 * s;
        Look.Right(c, "Prices", x + w - prices - 11 * s, by + 10 * s, 12, t.Main);
        int price = Look.Options(c, "price", new UiRect(x + w - prices, by, prices, bh), [("Low", "A fifth less. More people come and they buy more"), ("Normal", "What things are worth to them"),
            ("High", "A quarter more. Fewer people come and half of them say no")], Math.Sign(view.Price) + 1);
        if (price >= 0) Send(price switch { 0 => Do.Cheap, 1 => Do.Normal, _ => Do.Dear });
    }

    void Wants(IMeitouCanvas c, ShopView view, float x, float y, float w, float bottom)
    {
        float s = c.Scale;
        var t = c.Tokens;
        if (view.Places.Count == 0)
        {
            c.Text("You don't have an outpost or a shop yet.", x, y, 14, t.Main);
            c.Text("Build a shop counter inside one of your buildings. Customers buy what's in the counter and nothing else.", x, y + 24 * s, 12, t.GreyedBright);
            c.Text("Fill it yourself, or pick what to sell under \"What I sell\" and someone to carry it under \"Clerks\".", x, y + 42 * s, 12, t.GreyedBright);
            return;
        }
        _place = Math.Clamp(_place, 0, view.Places.Count - 1);
        var place = view.Places[_place];
        if (view.Places.Count > 1)
        {
            float next = 90 * s;
            if (c.Button("next", new UiRect(x + w - next, y - 2 * s, next, 24 * s), "Next shop")) _place = (_place + 1) % view.Places.Count;
        }
        c.Text(Look.Fit(c, $"{place.Name}: {place.Status}", w - 100 * s, 14), x, y, 14, t.PaperLight);
        y += 22 * s;
        c.Text(Look.Fit(c, place.From.Length > 0 ? $"People come from {place.From}" : "Only travellers come by here", w, 12), x, y, 12, t.GreyedBright);
        y += 17 * s;
        if (view.Trouble.Length > 0) c.Text(Look.Fit(c, view.Trouble, w, 12), x, y, 12, t.BadBright);
        else c.Text(Look.Fit(c, view.Missed.Length > 0 ? $"{view.Fame}. They asked for: {view.Missed}" : view.Fame, w, 12), x, y, 12, view.Missed.Length > 0 ? t.BrassLight : t.GreyedBright);
        y += 29 * s;
        float extraX = x + w - 150 * s, end = x + w - 24 * s;
        Look.Heading(c, "Wanted", x, y);
        Look.Right(c, "They pay extra", extraX, y, 11, t.GreyedBright);
        Look.Right(c, "You have", end, y, 11, t.GreyedBright);
        y += 18 * s;
        c.Well(new UiRect(x, y, w, bottom - y));
        Look.List(c, "wants", new UiRect(x, y, w, bottom - y), place.Wants.Count, 36 * s, (i, row) =>
        {
            var line = place.Wants[i];
            if (i > 0) c.Rule(row.X + 6 * s, row.Y - 3 * s, row.Width - 12 * s, soft: true);
            float top = row.Y + (row.Height - 32 * s) / 2, middle = row.Y + (row.Height - 13 * s) / 2;
            Look.Right(c, line.Stock > 0 ? $"{line.Stock:N0} in the counter" : line.Stored > 0 ? $"{line.Stored:N0} in storage" : "none", end, middle, 12, line.Stock > 0 ? t.PaperLight : line.Stored > 0 ? t.Main : t.BadBright);
            if (line.Extra >= 5) Look.Right(c, $"+{line.Extra}%", extraX, middle, 13, t.BrassLight);
            float room = extraX - 60 * s - row.X;
            c.Text(Look.Fit(c, line.Name, room, 13), row.X + 6 * s, top, 13, t.PaperLight);
            c.Text(Look.Fit(c, line.Why, room, 11), row.X + 6 * s, top + 18 * s, 11, t.GreyedBright);
        });
    }

    void Clerks(IMeitouCanvas c, ShopView view, float x, float y, float w, float bottom)
    {
        float s = c.Scale;
        var t = c.Tokens;
        if (view.Stores.Count == 0)
        {
            c.Text("You need a shop counter first. Build one inside one of your buildings.", x, y, 12, t.BadBright);
            y += 20 * s;
        }
        foreach (var counter in view.Stores.Take(3))
        {
            c.Text(Look.Fit(c, $"{counter.Name}: {(counter.Holds.Length > 0 ? counter.Holds : "empty")}", w, 12), x, y, 12, counter.Holds.Length > 0 ? t.Main : t.BadBright);
            y += 18 * s;
        }
        c.Text("A clerk carries what you sell from your storage to the counter. Between trips they do their other jobs.", x, y, 11, t.GreyedBright);
        y += 20 * s;
        Look.List(c, "people", new UiRect(x, y, w, bottom - y), view.People.Count, 28 * s, (i, row) =>
        {
            var line = view.People[i];
            if (Look.TickRow(c, "clerk" + i, row, "Clerk", line.On, tooltip: line.On ? "Press to give them the job off" : "Press to make them a clerk")) context.Enqueue(new ClerkCommand(line.Who, !line.On) { Tick = context.Tick });
            float ty = row.Y + (row.Height - 13 * s) / 2, name = 200 * s;
            c.Text(Look.Fit(c, line.Name, name - 18 * s, 12), row.X + 10 * s, ty, 12, line.On ? t.PaperLight : t.Main);
            if (line.On) c.Text(Look.Fit(c, line.Doing, row.Width - name - 104 * s, 11), row.X + name, ty, 11, t.GreyedBright);
        });
    }

    void Goods(IMeitouCanvas c, ShopView view, float x, float y, float w, float bottom)
    {
        float s = c.Scale, side = 86 * s, step = 25 * s, keep = 74 * s;
        var t = c.Tokens;
        Look.Heading(c, "Always for sale: this grade and everything worse", x, y);
        y += 19 * s;
        y = Rule(c, "Weapons", Weapons, view.Weapons, Do.Weapons, x, y, w);
        y = Rule(c, "Armour", Armour, view.Armour, Do.Armour, x, y, w) + 9 * s;
        Look.Heading(c, "In your storage: tick what to sell", x, y);
        Look.Right(c, "Clerks bring what's for sale to the counter", x + w, y, 11, t.GreyedBright);
        y += 19 * s;
        if (view.Goods.Count == 0)
        {
            c.Text("There's nothing in your storage near a counter.", x, y + 4 * s, 13, t.PaperLight);
            c.Text("Build a chest near your shop counter and put something in it.", x, y + 24 * s, 12, t.GreyedBright);
            return;
        }
        Look.List(c, "goods", new UiRect(x, y, w, bottom - y), view.Goods.Count, 28 * s, (i, row) =>
        {
            var line = view.Goods[i];
            bool on = line.On || line.Old;
            float h = row.Height - 4 * s, by = row.Y + 2 * s, ty = row.Y + (row.Height - 13 * s) / 2, left = row.X + row.Width - side - 2 * step - keep - 16 * s;
            string? tip = line.On ? "Press to stop bringing this to the counter" : line.Old ? "For sale because of its grade" : "Press to have clerks bring this to the counter";
            // With an amount to keep on the line, only the part before it and the box count as the line
            bool flip = line.On
                ? Look.Row(c, "good" + i, new UiRect(row.X, row.Y, left - row.X - 5 * s, row.Height), false, tip) | Look.Box(c, "sale" + i, row, "For sale", true, tip)
                : Look.TickRow(c, "good" + i, row, "For sale", on, line.Old, tip);
            if (flip) Send(line.On ? Do.Never : Do.Always, line.Key);
            if (line.On)
            {
                int at = Array.FindLastIndex(Keeps, k => k <= line.Keep);
                if (c.Button("less" + i, new UiRect(left, by, step, h), "-", disabled: at <= 0, tooltip: "Keep fewer in storage")) Send(Do.Always, line.Key, Keeps[Math.Max(at - 1, 0)]);
                string text = $"Keep {line.Keep}";
                c.Text(text, left + step + (keep - Look.Measure(c, text, 12)) / 2, ty, 12, t.Main);
                if (c.Button("more" + i, new UiRect(left + step + keep, by, step, h), "+", disabled: at >= Keeps.Length - 1, tooltip: "Keep more in storage")) Send(Do.Always, line.Key, Keeps[Math.Min(at + 1, Keeps.Length - 1)]);
            }
            float right = (line.On ? left : row.X + row.Width - side) - 16 * s;
            float wide = Look.Right(c, line.Shelf == 0 ? $"{line.Count:N0} in storage" : line.Count == 0 ? $"{line.Shelf:N0} in the counter" : $"{line.Count:N0} in storage, {line.Shelf:N0} in the counter", right, ty, 11, t.GreyedBright);
            c.Text(Look.Fit(c, line.Name, right - wide - row.X - 24 * s, 12), row.X + 10 * s, ty, 12, on ? t.PaperLight : t.Main);
        });
    }

    float Rule(IMeitouCanvas c, string what, string[] names, int chosen, Do rule, float x, float y, float w)
    {
        float s = c.Scale, label = 74 * s, h = 26 * s;
        c.Text(what, x, y + 6 * s, 12, c.Tokens.Main);
        int pressed = Look.Options(c, what, new UiRect(x + label, y, w - label, h), [.. names.Select((name, i) => (name, (string?)(i == 0 ? $"Only the {what.ToLowerInvariant()} you pick below" : i == 1 ? $"Always sell {name.ToLowerInvariant()} {what.ToLowerInvariant()}" : $"Always sell {name} {what.ToLowerInvariant()} and everything worse")))], chosen + 1);
        if (pressed >= 0) Send(rule, "", pressed - 1);
        return y + h + 7 * s;
    }

    void Sold(IMeitouCanvas c, ShopView view, float x, float y, float w, float bottom)
    {
        float s = c.Scale;
        var t = c.Tokens;
        float wide = c.Text("Today", x, y + 2 * s, 12, t.GreyedBright);
        wide += 8 * s + c.Text($"c.{view.Today:N0}", x + wide + 8 * s, y, 15, t.BrassLight) + 26 * s;
        wide += c.Text("In all", x + wide, y + 2 * s, 12, t.GreyedBright);
        c.Text($"c.{view.Total:N0}", x + wide + 8 * s, y, 15, t.BrassLight);
        y += 28 * s;
        if (view.Sales.Count == 0)
        {
            c.Text("Nothing sold yet.", x, y, 13, t.PaperLight);
            c.Text("Put something in the shop counter and keep the shop open. Every sale shows up here.", x, y + 20 * s, 12, t.GreyedBright);
            return;
        }
        Look.List(c, "sold", new UiRect(x, y, w, bottom - y), view.Sales.Count, 22 * s, (i, row) =>
        {
            var line = view.Sales[i];
            float ty = row.Y + (row.Height - 13 * s) / 2, time = 84 * s;
            string price = $"c.{line.Price:N0}";
            float pw = Look.Measure(c, price, 12), who = 150 * s, left = row.X + row.Width - 90 * s - who;
            c.Text(line.When, row.X, ty, 12, t.GreyedBright);
            c.Text(Look.Fit(c, line.Count > 1 ? $"{line.Name} x{line.Count}" : line.Name, left - row.X - time - 8 * s, 12), row.X + time, ty, 12, t.Main);
            c.Text(Look.Fit(c, line.Who, who, 12), left, ty, 12, t.GreyedBright);
            c.Text(price, row.X + row.Width - pw, ty, 12, t.BrassLight);
        });
    }

}
