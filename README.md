# EssenceHelper

ExileCore2 plugin for Path of Exile 2. It shows essence prices on monoliths and tells you whether to corrupt, exalt or skip them.

Requires **[NinjaPricer](https://github.com/exCore2/NinjaPricer)** for prices.

## Preview

Before corruption:

![Essence monolith label before corruption](Sample.png)

After corrupted:

![Essence monolith label after corruption](Sample_Corrupted.png)

Monster released:

![Essence monster label on freed](Sample_Monster.png)

## Features

- **Prices** next to each essence, with the price after an upgrade if you want it. Turn off **Price > Display prices** to hide them everywhere.
- **Hidden essences:** shows the ones the game hides behind "...and N other Essences".
- **CORRUPT / EXALT / SKIP:** the most profitable next step, with its expected profit, chance to profit, and average win and loss. **Display > Show advice** and **Show corruption summary** turn these off.
- **Released monster window:** the essences a released monster carries, until it dies.

## How the advice works

A Vaal Orb corrupts the monolith once. One of these happens:

| Outcome | Chance | What it does |
|---|---|---|
| Freed | 31% | Releases the monster with its essences unchanged, stops further corruption |
| Add | 31% | Adds a random Greater essence, (estimated) 20% of the time a Perfect one |
| Reroll | 31% | Turns every essence into a random one of the same tier |
| Upgrade | 7% | Raises one essence a tier, (estimated) 22% of the time multiple upgrades |

All of these numbers are estimates.

Corruption applied one at a time. You could Add a new Greater essence, and then upgrade it twice to Corrupted Essence.
You could hit Freed and only apply 1 corruption when you have guaranteed 2 corruption from Corrupted Lattices.

These data were tested off ~200 corruption results in T15 in 1.0

The plugin works out every possible result and its price, then compares the average with what you have now and what the orbs cost. Monoliths with Lesser or Normal essences only get prices. If one of its essences, the Vaal Orb or a corrupted essence it could become has no price, there is no advice and the monolith says what is missing. If only some of the random Greater or Perfect essences have no price, there still is advice, and a line above the numbers names them.

EXALT is only suggested when your Atlas passives allow it and you carry an Exalted Orb. Turn on **Corrupt only** to never see it.

## What the numbers mean

All prices are in Exalted Orbs (ex).

| Number | Meaning |
|---|---|
| Current value | What the essences on the monolith are worth now |
| Expected value | What they are worth afterwards, averaged over every possible result |
| Cost | The orb of this step: the Exalted Orb for EXALT, otherwise the Vaal Orb |
| Expected profit | Expected value - current value - cost. What you gain per monolith on average, if you did this many times |
| Chance to profit | How often you end up with more than you started with, after the cost |
| Average win | How much you gain on average, when you do profit |
| Average loss | How much you lose on average, when you don't. The cost is included |

For example, with a 30% chance to profit, an average win of +80 ex and an average loss of -10 ex:

30% x 80 - 70% x 10 = **+17 ex expected profit**

You lose 10 ex most of the time, but the wins more than make up for it. A single monolith can still go either way.

## How expected value is calculated

Expected value is the average worth of the monolith afterwards, where likely results count more than rare ones:

1. **List every result.** Start from the essences on the monolith and apply each outcome: Freed, Add, Reroll, Upgrade.
2. **Repeat for extra corruptions.** If your Atlas passives can corrupt again, each result goes through the outcomes again, unless it was Freed.
3. **Price each result.** Essences we know use their own price. Random ones use the average price of everything they could become, and types your Atlas passives make more likely count more.
4. **Average them.** Multiply each result's value by its chance, then add them all up.

For example, two Perfect essences worth 2 ex and 3 ex (5 ex in total), one corruption, and a Vaal Orb that costs 4 ex. Say a random Greater averages 1.5 ex, a random Perfect 5 ex and a corrupted essence 95 ex:

| Outcome | Chance | Worth afterwards | Chance x worth |
|---|---|---|---|
| Freed | 31% | 5 (unchanged) | 1.6 |
| Add | 31% | 7.2 (5 + an added essence, 2.2 on average) | 2.2 |
| Reroll | 31% | 10 (two random Perfect) | 3.1 |
| Upgrade | 7% | about 118 (one becomes corrupted, 22% of the time both) | 8.2 |
| **Expected value** | | | **15.1** |

Expected profit = 15.1 - 5 - 4 = **+6.1 ex**. Most of it comes from the 7% Upgrade, so you would usually lose a little and sometimes win big.

When you can use an Exalted Orb, exalting first is compared with corrupting right away. An extra essence can make the corruption worse, because an Upgrade may hit a new Greater instead of a Perfect, so exalting first is only better when it earns more than it takes off the corruption.

| Advice | When |
|---|---|
| CORRUPT | Corrupting now is better, and passes your Risk settings |
| EXALT | Exalting first is better, or corrupting now doesn't pass. The exalt must pay off by itself: the essence it adds is worth more than the orb, averaged over every Greater and Perfect essence with their chances |
| SKIP | Neither is worth it |

When corrupting now is better but doesn't pass, a line above the numbers says so, like "Corrupt is better, but +11.41 ex is under min 15", so you can still decide to do it. Everything is recalculated after each orb.

See [CorruptionModel.cs](Corruption/CorruptionModel.cs) for detail

## Risk

**Corruption > Risk** decides when corrupting is worth it. If nothing passes, the advice is SKIP.

| Risk | Corrupts when | Good for |
|---|---|---|
| Expected value | Expected profit is at least **Minimum profit** (default 15 ex) | The most profit over many monoliths |
| Win chance | The same, and the chance to profit is at least **Minimum win chance** (default 30%) | Winning more often, skipping rare big wins |
| Limit loss | The same, and the average loss is at most **Maximum average loss** (default 10 ex) | Protecting monoliths that are already valuable |

Maximum average loss is an average, so a single corruption can still lose more than that.

These settings don't apply to EXALT. After an EXALT the next advice can still be SKIP.

## Atlas passives

These are read from the game. To set them yourself, turn off **Corruption > Read Atlas passives from game**.

If a monolith says "Open Atlas and Master panels" instead of the advice, do that once. This is needed each time you start the game. Until then, Doryani's Science counts only if you tick it in the settings. It also clears when you have no Atlas passives yet, and it never shows in campaign areas. To hide the warning and see the advice anyway, turn off **Corruption > Warn when Atlas passives aren't found**.

| Passive | Effect on essences |
|---|---|
| Corrupted Lattices: always change | Never Freed; Add and Reroll become 46.5% each |
| Corrupted Lattices: additional time | Corrupts a second time |
| Intensifying Energies | 37% chance of one more corruption |
| Doryani's Science: Archaic Corruption | 13% chance of one more corruption |
| Crystalline Overgrowth | Added essences are Perfect more often |
| Desert Adept | The same, in Desert areas |
| History of the Faridun: Desert | Faridun Cities count as Desert |
| Essence Dowsing, Crystalline Patterns | The chosen essence types appear more often |

Atlas passive read in game: 

![Atlas passive read in game](Sample_Atlas.png)

## For plugin developers

Other plugins, like an auto clicker, can ask what to do with a monolith over the PluginBridge. EssenceHelper never clicks anything itself.

| Method | Type | |
|---|---|---|
| `EssenceHelper.InterfaceVersion` | `Func<int>` | Currently 2. Goes up when something below changes |
| `EssenceHelper.GetAction` | `Func<long, (string Action, string Reason, double? ExpectedProfit)>` | What to do now with the monolith with this entity id (`LabelOnGround.ItemOnGround.Id`) |
| `EssenceHelper.GetExpectedProfit` | `Func<long, double?>` | Only the expected profit of `GetAction` |
| `EssenceHelper.GetEssences` | `Func<long, IReadOnlyList<string>>` | The names of all its essences, hidden ones included. Null if its label isn't on screen or some can't be read |
| `EssenceHelper.OrbClicked` | `Func<long, string, int?, int?, int?, bool>` | Call it right after you click an orb. See [After a click](#after-a-click) |
| `EssenceHelper.BlockPrices` | `Action<string, int?>` | Hides all prices for a while. See [Hiding parts of the overlay](#hiding-parts-of-the-overlay) |
| `EssenceHelper.BlockHiddenEssences` | `Action<string, int?>` | The same for the hidden essences list |

| Action | Do this |
|---|---|
| `Exalt` | Use one Exalted Orb, then call `OrbClicked` |
| `Corrupt` | Use one Vaal Orb, then call `OrbClicked` |
| `Open` | Release the monster: it is corrupted, or no orb is worth using |
| `Wait` | Don't click, ask again next frame |
| `Leave` | Don't click. There is no advice, or an orb is missing; the reason says which |
| `NotSeen` | The monolith's label isn't on screen |

An action is only given once the label, the game's essence list and the essence count agree. While a price change is being calculated it is `Wait`; the overlay keeps showing the last result. After 5 seconds of `Wait` it becomes `Leave`.

`ExpectedProfit` is the number the overlay shows, in Exalted Orbs:

| Action | Expected profit |
|---|---|
| `Exalt`, `Corrupt` | Of that orb |
| `Open`, because of SKIP | Of the Vaal Orb that isn't worth it |
| `Leave`, because an orb is missing | Of the orb that is missing |
| Anything else | Null |

### After a click

`OrbClicked` takes the entity id, the action you followed, and three options. Pass null for the default.

| Option | Default | Meaning |
|---|---|---|
| Click timeout | 80 ms | How long an orb may take to show its effect, or 3 times your latency if that is longer |
| Give up | 5000 ms | How long to `Wait` after this click before it becomes `Leave`. Also the longest click timeout, and the one used when the latency can't be read |
| Failed clicks | 10 | After this many clicks in a row without effect, that orb's action is `Leave`, until the monolith changes |

It returns at once: true when the click is noted, false when that orb isn't the current advice for the monolith. It doesn't tell whether the orb worked; `GetAction` does. The action is `Wait` until the game shows the orb's effect. If the essences changed with it, the next action follows at once; if they didn't, as when a Vaal Orb does nothing, it waits 1 second in case they are still on their way. An orb that did nothing within the click timeout and is still in your inventory is advised again. If the orb is gone but the monolith didn't change, the action becomes `Leave` after the give-up time; 5 seconds later the click counts as failed and there is advice again.

### Hiding parts of the overlay

A plugin that draws its own prices can hide the ones here. Pass its name, which is shown next to the locked setting, and how many milliseconds to hide them; null is 2000. Repeat the call to keep them hidden, so that they come back by themselves when your plugin stops. 0 ends it at once. The player's settings don't change.

### Settings and threads

Actions follow your settings: with **Corrupt only** there is never an `Exalt`. When the advice needs an orb you don't have, the action is `Leave` and the reason (also shown on the monolith) is "EXALT - no Exalted Orb" or "CORRUPT - no Vaal Orb". The first only happens with **Suggest Exalted Orbs without having any** on; with it off and no Exalted Orb, the advice is for corrupting only. The methods can be called from any thread. Fetch them again for each use, so a reloaded EssenceHelper is picked up.

```csharp
var getAction = GameController.PluginBridge.GetMethod<Func<long, (string Action, string Reason, double? ExpectedProfit)>>("EssenceHelper.GetAction");
var (action, reason, profit) = getAction?.Invoke(label.ItemOnGround.Id) ?? ("Leave", "EssenceHelper isn't loaded", null);
```

## Debug

- **Write calculation log:** saves the full calculation for each monolith.
- **Write before / after log:** saves each corruption's result to `corruptions.csv`.
- **Show essences of released monsters:** finds released monsters nearby and shows their essences. For when you've left an area.
