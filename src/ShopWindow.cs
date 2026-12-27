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
        float s = c.Scale, pad = 10 * s, gap = 5 * s, x = r.X + pad, y = r.Y + 4 * s, w = r.Width - 2 * pad, bh = 28 * s;

        float tab = (w - 3 * gap) / 4;
        for (int i = 0; i < 4; i++)
            if (c.Button("page" + i, new UiRect(x + i * (tab + gap), y, tab, bh), Pages[i], selected: _page == i)) _page = i;
        y += bh + 10 * s;

        float foot = 30 * s, by = r.Y + r.Height - foot - 6 * s, bottom = by - 8 * s;
        if (_page == 0) Wants(c, view, x, y, w, bottom);
        else if (_page == 1) Goods(c, view, x, y, w, bottom);
        else if (_page == 2) Clerks(c, view, x, y, w, bottom);
        else Sold(c, view, x, y, w, bottom);

        float open = 110 * s, price = 84 * s;
        if (c.Button("open", new UiRect(x, by, open, foot), view.Open ? "Open" : "Closed", selected: view.Open, tooltip: view.Open ? "Customers are welcome. Press to close the shop" : "Nobody comes. Press to open the shop")) Send(view.Open ? Do.Close : Do.Open);
        float px = x + w - 3 * price - 2 * gap;
        c.Text("Prices", px - 10 * s - c.MeasureText("Prices", 12), by + 8 * s, 12, t.Main);
        if (c.Button("cheap", new UiRect(px, by, price, foot), "Low", selected: view.Price < 0, tooltip: "A fifth less. More people come and they buy more")) Send(Do.Cheap);
        if (c.Button("normal", new UiRect(px + price + gap, by, price, foot), "Normal", selected: view.Price == 0, tooltip: "What things are worth to them")) Send(Do.Normal);
        if (c.Button("dear", new UiRect(px + 2 * (price + gap), by, price, foot), "High", selected: view.Price > 0, tooltip: "A quarter more. Fewer people come and half of them say no")) Send(Do.Dear);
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
        c.Text(c.FitText($"{place.Name}: {place.Status}", w - 100 * s, 14), x, y, 14, t.Main);
        y += 22 * s;
        c.Text(c.FitText(place.From.Length > 0 ? $"People come from {place.From}" : "Only travellers come by here", w, 12), x, y, 12, t.GreyedBright);
        y += 17 * s;
        if (view.Trouble.Length > 0) c.Text(c.FitText(view.Trouble, w, 12), x, y, 12, t.BadBright);
        else c.Text(c.FitText(view.Missed.Length > 0 ? $"{view.Fame}. They asked for: {view.Missed}" : view.Fame, w, 12), x, y, 12, view.Missed.Length > 0 ? t.BrassLight : t.GreyedBright);
        y += 22 * s;
        List(c, "wants", new UiRect(x, y, w, bottom - y), place.Wants.Count, 40 * s, (i, row) =>
        {
            var line = place.Wants[i];
            string stock = line.Stock > 0 ? $"{line.Stock:N0} in the counter" : line.Stored > 0 ? $"{line.Stored:N0} in storage" : "You have none";
            float sw = c.MeasureText(stock, 12), right = row.X + row.Width - sw;
            c.Text(stock, right, row.Y + 12 * s, 12, line.Stock > 0 ? t.Main : line.Stored > 0 ? t.BrassLight : t.BadBright);
            float pw = 0;
            if (line.Extra >= 5)
            {
                string extra = $"+{line.Extra}%";
                pw = c.MeasureText(extra, 13) + 14 * s;
                c.Text(extra, right - pw, row.Y + 11 * s, 13, t.BrassLight);
            }
            float room = right - pw - row.X - 12 * s;
            c.Text(c.FitText(line.Name, room, 13), row.X, row.Y + 4 * s, 13, t.Main);
            c.Text(c.FitText(line.Why, room, 11), row.X, row.Y + 21 * s, 11, t.GreyedBright);
        });
    }

    void Clerks(IMeitouCanvas c, ShopView view, float x, float y, float w, float bottom)
    {
        float s = c.Scale, side = 100 * s;
        var t = c.Tokens;
        if (view.Stores.Count == 0)
        {
            c.Text("You need a shop counter first. Build one inside one of your buildings.", x, y, 12, t.BadBright);
            y += 20 * s;
        }
        foreach (var counter in view.Stores.Take(3))
        {
            c.Text(c.FitText($"{counter.Name}: {(counter.Holds.Length > 0 ? counter.Holds : "empty")}", w, 12), x, y, 12, counter.Holds.Length > 0 ? t.Main : t.BadBright);
            y += 18 * s;
        }
        c.Text("A clerk carries what you sell from your storage to the counter. Between trips they do their other jobs.", x, y, 11, t.GreyedBright);
        y += 20 * s;
        List(c, "people", new UiRect(x, y, w, bottom - y), view.People.Count, 30 * s, (i, row) =>
        {
            var line = view.People[i];
            float right = row.X + row.Width - side, name = 200 * s;
            if (c.Button("clerk" + i, new UiRect(right, row.Y + 2 * s, side, row.Height - 4 * s), line.On ? "Clerk" : "Not a clerk", selected: line.On,
                tooltip: line.On ? "Press to give them the job off" : "Press to make them a clerk")) context.Enqueue(new ClerkCommand(line.Who, !line.On) { Tick = context.Tick });
            c.Text(c.FitText(line.Name, name - 8 * s, 12), row.X, row.Y + 8 * s, 12, line.On ? t.BrassLight : t.Main);
            if (line.On) c.Text(c.FitText(line.Doing, right - row.X - name - 10 * s, 11), row.X + name, row.Y + 8 * s, 11, t.GreyedBright);
        });
    }

    void Goods(IMeitouCanvas c, ShopView view, float x, float y, float w, float bottom)
    {
        float s = c.Scale, side = 84 * s, step = 26 * s, keep = 74 * s;
        var t = c.Tokens;
        y = Rule(c, "Weapons", Weapons, view.Weapons, Do.Weapons, x, y, w);
        y = Rule(c, "Armour", Armour, view.Armour, Do.Armour, x, y, w) + 2 * s;
        c.Text("Clerks bring weapons and armour of that grade or worse to the counter, and what you pick here.", x, y, 11, t.GreyedBright);
        y += 20 * s;
        if (view.Goods.Count == 0)
        {
            c.Text("There's nothing in your storage near a counter.", x, y, 12, t.Main);
            return;
        }
        List(c, "goods", new UiRect(x, y, w, bottom - y), view.Goods.Count, 30 * s, (i, row) =>
        {
            var line = view.Goods[i];
            float h = row.Height - 4 * s, by = row.Y + 2 * s, ty = row.Y + 8 * s, right = row.X + row.Width - side;
            if (c.Button("good" + i, new UiRect(right, by, side, h), line.On || line.Old ? "For sale" : "Not sold", selected: line.On || line.Old, disabled: line.Old && !line.On,
                tooltip: line.On ? "Press to stop bringing this to the counter" : line.Old ? "For sale because of its grade" : "Press to have clerks bring this to the counter")) Send(line.On ? Do.Never : Do.Always, line.Key);
            float left = right - 2 * step - keep - 14 * s;
            if (line.On)
            {
                int at = Array.FindLastIndex(Keeps, k => k <= line.Keep);
                if (c.Button("less" + i, new UiRect(left, by, step, h), "-", disabled: at <= 0, tooltip: "Keep fewer in storage")) Send(Do.Always, line.Key, Keeps[Math.Max(at - 1, 0)]);
                string text = $"Keep {line.Keep}";
                c.Text(text, left + step + (keep - c.MeasureText(text, 12)) / 2, ty, 12, t.Main);
                if (c.Button("more" + i, new UiRect(left + step + keep, by, step, h), "+", disabled: at >= Keeps.Length - 1, tooltip: "Keep more in storage")) Send(Do.Always, line.Key, Keeps[Math.Min(at + 1, Keeps.Length - 1)]);
            }
            c.Text(c.FitText(line.Shelf == 0 ? $"{line.Name}: {line.Count:N0} in storage" : line.Count == 0 ? $"{line.Name}: {line.Shelf:N0} in the counter" : $"{line.Name}: {line.Count:N0} in storage, {line.Shelf:N0} in the counter", left - row.X - 8 * s, 12), row.X, ty, 12, line.On || line.Old ? t.BrassLight : t.Main);
        });
    }

    float Rule(IMeitouCanvas c, string what, string[] names, int chosen, Do rule, float x, float y, float w)
    {
        float s = c.Scale, label = 80 * s, gap = 4 * s, bw = (w - label) / names.Length - gap, h = 26 * s;
        c.Text(what, x, y + 6 * s, 12, c.Tokens.Main);
        for (int i = 0; i < names.Length; i++)
            if (c.Button(what + i, new UiRect(x + label + i * (bw + gap), y, bw, h), names[i], selected: chosen == i - 1,
                tooltip: i == 0 ? $"Only the {what.ToLowerInvariant()} you pick below" : i == 1 ? $"Always sell {names[i].ToLowerInvariant()} {what.ToLowerInvariant()}" : $"Always sell {names[i]} {what.ToLowerInvariant()} and everything worse")) Send(rule, "", i - 1);
        return y + h + 5 * s;
    }

    void Sold(IMeitouCanvas c, ShopView view, float x, float y, float w, float bottom)
    {
        float s = c.Scale;
        var t = c.Tokens;
        c.Text($"Today c.{view.Today:N0}    Ever c.{view.Total:N0}", x, y, 14, t.BrassLight);
        y += 26 * s;
        if (view.Sales.Count == 0)
        {
            c.Text("Nothing sold yet.", x, y, 12, t.GreyedBright);
            return;
        }
        List(c, "sold", new UiRect(x, y, w, bottom - y), view.Sales.Count, 26 * s, (i, row) =>
        {
            var line = view.Sales[i];
            float ty = row.Y + 6 * s, time = 84 * s;
            string price = $"c.{line.Price:N0}";
            float pw = c.MeasureText(price, 12), who = 150 * s, left = row.X + row.Width - 90 * s - who;
            c.Text(line.When, row.X, ty, 12, t.GreyedBright);
            c.Text(c.FitText(line.Count > 1 ? $"{line.Name} x{line.Count}" : line.Name, left - row.X - time - 8 * s, 12), row.X + time, ty, 12, t.Main);
            c.Text(c.FitText(line.Who, who, 12), left, ty, 12, t.GreyedBright);
            c.Text(price, row.X + row.Width - pw, ty, 12, t.BrassLight);
        });
    }

    static void List(IMeitouCanvas c, string id, UiRect r, int count, float rowH, Action<int, UiRect> draw)
    {
        float s = c.Scale, gap = 2 * s, content = count * (rowH + gap) + gap, offset = c.BeginScrollWell(id, r, content);
        try
        {
            for (int i = 0; i < count; i++)
            {
                float y = r.Y + gap + i * (rowH + gap) - offset;
                if (y < r.Y - 1 || y + rowH > r.Y + r.Height + 1) continue;     // the game's buttons ignore the well's clip, so only whole rows
                draw(i, new UiRect(r.X + 8 * s, y, r.Width - 26 * s, rowH));
            }
        }
        finally { c.EndScrollWell(); }
        ScrollBar(c, r, content, offset);
    }

    static void ScrollBar(IMeitouCanvas c, UiRect well, float content, float offset)
    {
        float most = content - well.Height;
        if (most <= 1) return;
        float s = c.Scale, track = MathF.Max(16, well.Height - 8), thumb = Math.Clamp(track * well.Height / content, MathF.Min(track, 20), track);
        float x = well.X + well.Width - 9 * s;
        c.Well(new UiRect(x, well.Y + 4, 6 * s, track), 3 * s);
        c.PaperCard(new UiRect(x, well.Y + 4 + offset / most * (track - thumb), 6 * s, thumb), 3 * s);
    }
}
