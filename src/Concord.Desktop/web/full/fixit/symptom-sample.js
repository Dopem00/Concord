// Made-up answers of `symptom` for the browser preview (web/full/preview.html). The texts are those of rules\symptoms.json.
window.Concord = window.Concord || {};
(function (C) {
  const S = C.fullSample;
  if (!S) return;
  const J = (o) => ({ exit_code: 0, stderr: "", stdout: JSON.stringify(o) });
  const MORE = [
    {"id": "no-start", "group": "Start, loading and saves", "title": "The game does not start, or it crashes", "describe": "The game closes by itself before the main menu, or a message box stops it.", "words": ["game won't start", "does not start", "doesn't launch", "won't launch", "crash at start", "crash on startup", "crashes before main menu", "ctd at launch", "crash to desktop", "closes by itself", "nothing happens when I start", "black screen then desktop"]},
    {"id": "purple", "group": "Looks", "title": "Purple or pink things", "describe": "A person, a wall or an item has a bright purple or pink colour.", "words": ["purple textures", "purple", "pink", "pink textures", "purple armor", "purple armour", "purple weapon", "purple face", "purple skin", "purple walls", "missing textures", "missing texture", "neon", "violet", "blue and purple"]},
    {"id": "dark-face", "group": "Looks", "title": "Dark or grey faces", "describe": "A person has a black, grey or brown face that does not fit the body.", "words": ["dark face", "dark face bug", "black face", "grey face", "gray face", "face discoloration", "npc face dark", "face wrong color", "face wrong colour", "face bug", "blue face"]},
    {"id": "no-sound", "group": "Sound and text", "title": "No sound", "describe": "The game is silent, or the music, the steps or the effects are missing.", "words": ["no sound", "no audio", "no music", "music missing", "music not playing", "silent", "sound not working", "sound missing", "sounds gone", "can't hear anything", "mute", "no footsteps", "no effects"]},
    {"id": "mod-menu-missing", "group": "Keys and menus", "title": "A mod's menu is missing", "describe": "A mod should have a page under \"Mod Configuration\", but it is not in the list, or the whole entry is gone.", "words": ["mcm missing", "mcm not showing", "mcm does not show up", "no mcm", "mod configuration menu missing", "mod configuration missing", "mod menu missing", "mod not in mcm", "mcm empty", "skyui not working", "no mod menu", "menu does not show up"]},
    {"id": "stutter", "group": "Speed", "title": "The game stutters", "describe": "The picture hangs for a moment again and again, or the game runs slowly.", "words": ["stutter", "stuttering", "micro stutter", "lag", "laggy", "low fps", "fps drops", "slow", "game runs slow", "hitching", "jerky", "bad performance", "freezes for a second"]}];
  const about = { id: "npc-no-attack", title: "NPCs don't attack", describe: "NPCs draw their weapons and move back and forth, but they do not strike." };
  const find = (rule, title, say, what, source, evidence) =>
    ({ rule, title, say, do: what, source, total: evidence.length, evidence: evidence.map(([mod, file, proof]) => ({ mod, file, proof })) });
  S.calls.push({ match: (a) => a[0] === "symptom" && a[1] === "list", answer: () => J({ schema: 1, symptoms: [Object.assign({ group: "People, fights and quests",
    words: ["npcs don't attack", "not attacking", "no attack", "never attack", "won't attack", "stop attacking", "stopped attacking", "don't fight", "not fighting", "won't fight back", "fighting", "combat", "in combat", "combat stance", "combat ai broken", "ai not working", "don't hit", "don't swing", "don't strike", "enemies do nothing", "doing nothing", "stand", "stand still", "just stand there", "stuck", "frozen", "idle", "passive", "stare", "stare at me", "look at me", "watch", "weapons drawn", "circle", "circling", "walk in circles", "block only", "only block", "back and forth"] }, about), ...MORE] }) });
  S.calls.push({ match: (a) => a[0] === "symptom" && a[1] === "npc-no-attack", answer: () => J(Object.assign({ schema: 1, profile: "Frostfall Odyssey", taken: "2026-12-22T09:30:00",
    found: [find("animation-data", "Attacks missing from the animation data file",
      "The file your game uses has lost attack animations that the game's own file has. A body without them can walk and block, but cannot strike.",
      "Run Pandora or Nemesis again with the patches of all your combat mods ticked, and let its output win over all other mods. If Nemesis makes the same file again, try Pandora.",
      "https://github.com/ShikyoKira/Project-New-Reign---Nemesis-Main/issues/369",
      [["Old Combat Pack", "meshes\\animationdatasinglefile.txt", "DefaultMale has 5 attack animations here. The game's own file has 171."]])],
    possible: [
      find("circling-one", "A mod that makes enemies wait or circle",
        "This mod lets enemies wait or circle on purpose. That the mod is there is no fault. Some players wrote that their enemies only circled with it.",
        "Fight one single enemy. If that one attacks and a group does not, switch this mod off in Mod Organizer and try the same group again.",
        "https://www.nexusmods.com/skyrimspecialedition/mods/65091 (comments)", [["Wait Your Turn", "meta.ini", "Wait Your Turn, version 1.0"]]),
      find("combat-style", "A combat style that never attacks",
        "A plugin sets one of the two numbers for the wish to attack to 0. NPCs with this style may hold back.",
        "If only some kinds of enemies do not attack, switch this mod off and try one of them again.",
        "https://geck.uesp.net/wiki/CombatStyle", [["Bandits <b>Heavy</b>", "Heavy Bandits.esp", "csHumanMeleeLvl1: attack in a group is 0. It was 1 before."]])],
    fine: ["No start-up command switches the NPCs off.", "No setting file allows 0 attackers.", "No mod known to stop tired NPCs from attacking.", "The core animation files come from one place.",
      "No known combat plugin is refused by your game.", "No plugin takes the attacks away from a race."].map((text) => ({ rule: "", text })),
    unchecked: [],
    unseen: [
      { text: "A command typed in the game's console (tcai or tai switches the fighting off).", do: "Close the game completely and start it again. That ends it." },
      { text: "Settings kept in your save, such as the menu of a combat mod.", do: "Try a new game, or an old save from before the problem." },
      { text: "Scripts and spells that hold an NPC back.", do: "Fight a plain bandit far away from any quest. If that one attacks, it is only some NPCs." }] }, about)) });
})(window.Concord);
