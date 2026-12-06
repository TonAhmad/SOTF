# 10. Quality, polish and design

Players judge a mod in the first minute: does it feel like part of the game? These rules come from mods that were published, played and fixed.

## Show, don't tell

Sons of the Forest has almost no HUD and no magic. Match that.

- **No HUD message spam.** No "Item placed!", "Not enough resin", "Mod loaded" text popping up. `HudGui.DisplayGeneralMessage` and `SonsTools.ShowMessage` are for rare, important cases (or debugging). A message every time the player does something is a bug.
- **Show state in the world**: a prop that fills up, a model that changes, a light that turns on, particles, a sound. A compost bin shows its content level; a working machine hums; a full container looks full.
- **No magic mechanics.** Things happen because of a physical cause the player can see (an item in a slot, a wire, water, time passing), not because a menu says so. Prefer "build it and use it" over "press K to get items".
- Use the game's own **interaction icons** (LinkUi: take, use, open, swap) instead of custom text prompts ([04](04-game-api-cookbook.md#native-interaction-icons-linkui)).
- Feedback that something can't happen: a vanilla "fail" sound or simply nothing, not a paragraph.

- **Scenery stays scenery.** A wreck (a burnt golf cart, a broken kayak) that suddenly drives breaks the world. Make functional only the props that look like they could work.
- **Retire what is not up to the rest.** If one part of a mod (a vehicle, a mode) can't be made as good as the others, switch it off and leave it out of the listing rather than ship it half done. Keep the code behind a flag so it can come back.
- Controls a player needs while doing something (driving, working a machine) can be shown, briefly and in the game's style: a small box listing only the keys that apply now, with the player's own bindings and in their language, gone the moment they stop. A gauge on the machine itself (fuel, mode) beats a HUD number.

## Use the game's own assets

- Compose models from vanilla parts (sticks, rope, rocks, bones, structure pieces) and tint with the game's own shader rules ([04](04-game-api-cookbook.md#rendering-and-materials)). They match the art style and lighting for free.
- Sounds: pick FMOD events the game already has (~5700 of them, [04](04-game-api-cookbook.md#sound)) before shipping audio files.
- Particles: vanilla impact effects and materials (`SpawnSurfaceImpactObject`, a game water material for pours).
- Animations: reuse vanilla player animations (and silence their vanilla sounds if the meaning differs).
- Crafting and building through the game's systems: recipes on the crafting mat, structures as blueprints in the book with a page, ingredients added one by one like vanilla.

## Names and text

- Every visible string is localized: items through `LocalizationTools.ItemsTable.AddEntry`, **blueprint book page titles too** (`_pageTitleLocalizationId` resolves in the Items table, not the BlueprintBook table), plurals with `I_<id>_PLURAL` ([04](04-game-api-cookbook.md#localization)).
- The game has 16 languages. Ship at least English and fall back to it. Re-apply titles when the language changes.
- Use the game's tone: short, concrete names ("Compost Bin", not "Advanced Organic Recycler 3000").
- Internal `_name` and ids stay in English and never change after release (saves depend on them).

## Multiplayer parity

- Clients get the full feature, not a view-only version: they can build it, use it, see its state and hear it ([07](07-multiplayer.md)).
- What one player sees, every player sees (held items in remote hands, world props, effects).
- Never let your mod kick players or desync the session; test joining a save that already has your objects.

## Settings and controls

- Good defaults; few options. Expose only what players actually want to tune.
- Use the SDK's settings UI (`SettingsRegistry.CreateSettings`) and config files, not custom menus.
- Prefer the game's own input actions (respects rebinding) over new hotkeys. If you add a key, make it a `KeybindConfigEntry`.
- Changing a setting at runtime should apply without a restart when possible.

## Bosses and companions

- Bosses never ragdoll: a ragdolled boss looks like a bug and can be pushed around. Give them a death of their own (crumble, burn, fall) and remove the body.
- Never make a living Kelvin or Virginia ragdoll ([04](04-game-api-cookbook.md#actors-hiding-bodies-hitboxes-and-ragdolls)). Carry or fling them whole.

## Robustness

- Never throw from a hook or a per-frame callback: wrap the body in `try/catch`, log the first error with context, keep running.
- Filter Harmony patches by **your** ids/objects early; don't change vanilla behaviour for vanilla items.
- Other mods add items too: never assume every id in the inventory is vanilla, and pick unique id ranges.
- Removing your mod must not corrupt a save. Keep mod data in your own `ICustomSaveable`, version it (a `Version` field), and accept missing or older data.
- Nothing your mod adds should survive as a broken object after uninstall (vanilla structures with your data attached are fine; unknown prefab ids are not).

## Performance and footprint

- No measurable frame cost when the feature is idle; no periodic hitches ([08](08-performance.md)).
- No dependencies players have to hunt for. Don't require UnityExplorer or dev tools.
- Small zip: dll + manifest + required data files.

## Player-facing docs

- README: what it does in one sentence, how it works in game (how to craft, where to find it), settings, languages, multiplayer support ("Works in single player and multiplayer. Every player needs the mod."), install, and a short FAQ if needed. Template: [`templates/README.template.md`](../templates/README.template.md).
- Screenshots that show the feature in the game world, in good light, without HUD clutter, and without anyone's Steam name.
- Changelog in player language: what changed for them, not class names ([11](11-publishing.md#changelog)).

## Code

- Small, focused files; one feature per class. Delete dead code and probes.
- Clear names over comments.
- Keep verified facts about the game in your notes (see [06](06-reverse-engineering.md#5-write-it-down)), not in code comments.
