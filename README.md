![Meitou Shop](images/banner.jpg)

# Meitou Shop

Sell from your own base. People from the towns near you come and buy.

> **Early Alpha.** It's been tested in the game, but nobody has played with it for long yet. If something is off, or you want it to work differently, [open an issue](https://github.com/sivert-io/meitou-shop/issues).

| | |
|---|---|
| **Website** | [mods.sivert.io/shop](https://mods.sivert.io/shop) |
| **Needs** | Meitou 0.51.0 or newer |
| **Tested on** | Meitou 0.59.2 |
| **License** | [PolyForm Noncommercial 1.0.0](LICENSE.md) |

An unofficial community mod for [Meitou](https://github.com/VlcekM/MeitouClient), the open-source Kenshi client. The Meitou team didn't make it and doesn't endorse it.

![What people from the towns around you want, and how much extra they pay](images/sh_1_wanted.jpg)

## Install

1. [Subscribe on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3866558174).
2. Enable **Shop** in the Meitou launcher's mod list.
3. Click **Main menu** in the launcher and load your save from there. Don't use **Continue** the first time. It loads the mods your save was made with, so this one won't be on.

![Main menu in the Meitou launcher, next to Continue](images/launcher.jpg)

Steam keeps it up to date.

<details>
<summary><b>Install without Steam</b></summary>

1. Download **Shop.zip** from the [latest release](https://github.com/sivert-io/meitou-shop/releases/latest).
2. Unzip it into Kenshi's `mods` folder, so you get `Kenshi\mods\Shop\Shop.dll`. With Steam that's usually `C:\Program Files (x86)\Steam\steamapps\common\Kenshi\mods`.
3. Enable it and start with **Main menu**, as above.

To update, close the game and unzip the new release over the old folder. The game locks the mod while it runs.

</details>

<details>
<summary><b>Build from source</b></summary>

Needs the .NET 11 SDK. Run `.\build.ps1`. It builds the mod and copies it to Kenshi's `mods\Shop`. Set `KENSHI_PATH` or pass `-KenshiPath` if Kenshi isn't in Steam's default folder.

</details>

## How to use it

**1. Build a shop counter.** Build a **Shop Counter** inside one of your buildings. That's the only thing customers buy from.

**2. Open the shop window.** Click **Mods** above the command dock in the bottom right, and then **Shop**.

![Shop in the Mods menu](images/sh_2_menu.jpg)

**3. Choose what you sell.** Tick things under **What I sell**. **Keep** is how many always stay in storage. Pick a grade at the top, and all your weapons or armour of that grade or worse are for sale too.

![Things ticked for sale, and how many of each stay in storage](images/sh_3_sell.jpg)

**4. Pick a clerk.** Tick someone under **Clerks**, or right-click them and choose **Make shop clerk**. They carry goods from your storage to the counter, and do their other jobs between trips. You can fill the counter yourself too. Everything in it is for sale.

![Two people are clerks](images/sh_4_clerks.jpg)

**5. See what they're after.** **What they want** shows what people around you pay extra for, and why. Everyone buys food, so that's an easy place to start. That's the picture at the top.

**6. Set your prices.** Pick **Low**, **Normal** or **High** at the bottom. Low prices bring more people, high prices scare some away. Click **Shop open** to close for a while.

**7. Count the money.** **Sold** shows who bought what, and what you made today and in all.

![What was sold, who bought it and for how much](images/sh_5_sold.jpg)

## Good to know

- Every place wants something else. The Shek want weapons and meat. People from the United Cities pay well for sake and luxury goods. The Holy Nation wants bread and books.
- Towns run out of things. Every few days the towns near you run short of something. Have it in the counter, and they pay a lot more than normal.
- People talk. When customers get what they came for, more of them come next time. When they go home with nothing, fewer do.
- Kill a customer, lose the rest. Kill someone who did nothing to you, and their people stay away for a month. Knock them out, and it's two weeks.
- Friends come more often. Towns that like you send more people. Towns that dislike you send fewer or none.
- Water sells in the desert. Build somewhere dry, and people pay extra for water.
- It needs the Meitou interface, not the classic one.
- Customers come between 7:00 and 21:00. Keep the gate and the door unlocked during the day, or they can't get to the counter.
- The game's own **Shop stock** button sells straight from storage. The mod turns that off, so only the counter sells.
- Clerks skip storage you've set to Forbidden for taking.
- Killing your enemies is fine. Only people who weren't your enemies count.
- How many customers come, how rich they are and how much goes in the counter is in the game's mod settings.
- Works with the Fiefdom mod. A counter that a townsperson runs belongs to them, so build one more for your own shop.

## Something not working?

- Check that the mod is on in the launcher, and that you started with **Main menu**, not **Continue**.
- Is nobody coming? Check that there's something in the counter, that the shop is open, and that it's between 7:00 and 21:00.
- Do they leave without buying? Look under **What they want**. It may not be in the counter.
- Is the counter empty? Pick a clerk, and tick something under **What I sell**.
- Still stuck? [Open an issue](https://github.com/sivert-io/meitou-shop/issues) with your Meitou version and what you see. A screenshot helps a lot.

<details>
<summary><b>Releasing (for maintainers)</b></summary>

- **GitHub:** push a tag like `v0.2.0`. GitHub Actions builds the mod and attaches the zip to a release.
- **Steam Workshop:** run `.\publish.ps1 -Note "What changed"` on Windows. It uploads through the Steam that's running, so there's nothing to sign in to. You need Kenshi installed. The first run creates a private item and saves its id in `workshop/id.txt` (commit it). Add `-Public` to make it public. An optional `workshop/preview.png` (under 1 MB) becomes the Workshop picture.

</details>

## License

[PolyForm Noncommercial 1.0.0](LICENSE.md). Free to use, share and change for anything noncommercial. Commercial use isn't allowed.

## My other mods

Each mod works on its own. [Get them all in one collection.](https://steamcommunity.com/sharedfiles/filedetails/?id=3861093187) Or see them all at [mods.sivert.io](https://mods.sivert.io).

[![Meitou Work Manager](https://raw.githubusercontent.com/sivert-io/meitou-work-manager/main/images/banner.jpg)](https://github.com/sivert-io/meitou-work-manager)

**[Meitou Work Manager](https://github.com/sivert-io/meitou-work-manager)**: Puts everyone in your base on the job they're best at.

[![Meitou Alt Overview](https://raw.githubusercontent.com/sivert-io/meitou-alt-overview/main/images/banner.jpg)](https://github.com/sivert-io/meitou-alt-overview)

**[Meitou Alt Overview](https://github.com/sivert-io/meitou-alt-overview)**: Hold Alt to see what every farm and machine is doing.

[![Meitou Recruit](https://raw.githubusercontent.com/sivert-io/meitou-recruit/main/images/banner.jpg)](https://github.com/sivert-io/meitou-recruit)

**[Meitou Recruit](https://github.com/sivert-io/meitou-recruit)**: Pay people to join, or turn your prisoners into recruits.

[![Meitou Item Finder](https://raw.githubusercontent.com/sivert-io/meitou-item-finder/main/images/banner.jpg)](https://github.com/sivert-io/meitou-item-finder)

**[Meitou Item Finder](https://github.com/sivert-io/meitou-item-finder)**: Type a name, and every chest, machine and person that has it lights up.

[![Meitou Alarm Bell](https://raw.githubusercontent.com/sivert-io/meitou-alarm-bell/main/images/banner.jpg)](https://github.com/sivert-io/meitou-alarm-bell)

**[Meitou Alarm Bell](https://github.com/sivert-io/meitou-alarm-bell)**: Ring a bell when raiders come. Fighters take their posts, everyone else hides.

[![Meitou Raid Warning](https://raw.githubusercontent.com/sivert-io/meitou-raid-warning/main/images/banner.jpg)](https://github.com/sivert-io/meitou-raid-warning)

**[Meitou Raid Warning](https://github.com/sivert-io/meitou-raid-warning)**: See who's coming to your base, how many they are and when they get there.

[![Meitou Auto Equip](https://raw.githubusercontent.com/sivert-io/meitou-auto-equip/main/images/banner.jpg)](https://github.com/sivert-io/meitou-auto-equip)

**[Meitou Auto Equip](https://github.com/sivert-io/meitou-auto-equip)**: One click, and everyone puts on the best gear you own.

[![Meitou Rescuer](https://raw.githubusercontent.com/sivert-io/meitou-rescuer/main/images/banner.jpg)](https://github.com/sivert-io/meitou-rescuer)

**[Meitou Rescuer](https://github.com/sivert-io/meitou-rescuer)**: Your wounded get carried to a bed.

[![Meitou Stock Warning](https://raw.githubusercontent.com/sivert-io/meitou-stock-warning/main/images/banner.jpg)](https://github.com/sivert-io/meitou-stock-warning)

**[Meitou Stock Warning](https://github.com/sivert-io/meitou-stock-warning)**: Tells you before the food runs out.

[![Meitou Unload](https://raw.githubusercontent.com/sivert-io/meitou-unload/main/images/banner.jpg)](https://github.com/sivert-io/meitou-unload)

**[Meitou Unload](https://github.com/sivert-io/meitou-unload)**: Everyone empties their bags into the right chests.

[![Meitou Sell Junk](https://raw.githubusercontent.com/sivert-io/meitou-sell-junk/main/images/banner.jpg)](https://github.com/sivert-io/meitou-sell-junk)

**[Meitou Sell Junk](https://github.com/sivert-io/meitou-sell-junk)**: Sell all your rusted swords with one click.
