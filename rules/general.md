# Concord general rules

The method every Concord stage follows, for any modlist. Not per mod: per-mod facts come from the core's extraction
and from the feature maps. A user's own choices are never rules here; they are questionnaire answers (stage S5).

## A. Principles - how every decision is made

1. **Never assume; prove it.** Every claim about what a mod does, needs or conflicts with is backed by evidence: its
   scripts (decompiled when needed), plugin records and masters, MCM, dialogue, animation lists, config files, or its
   mod page. Cite the evidence. Unknown means: look it up (core tools, houseCARL, the mod page if web research is
   allowed), then ask the user. Never fill a gap with a plausible guess.
2. **Every option gets an explicit value and a reason.** Every MCM option, action button, INI / TOML / JSON / YAML key
   and SkyrimNet setting. Nothing is waved through as "defaults"; "default, confirmed because ..." is a reason.
3. **The user's value wins** unless one of their own answers requires otherwise. Every such override is flagged.
4. **Build from the user's live files, never from factory defaults** (their exports, MCM Memory records, live profiles),
   so every key Concord does not decide keeps the user's value.
5. **Never overwrite the user's originals.** Deliveries go into new, separately named outputs (a new MCM Memory profile,
   a top-priority config mod). Back up before every change. Modlist and plugin edits only with MO2 and the game closed.
6. **One central question list.** Uncertain trade-offs become numbered questions showing the current value. Decided
   together with the user; the outcome is recorded with its reason.

## B. Curation - one owner per job

7. **Split the modlist into jobs** (rules\jobs.yaml, extended per modlist). The evidence for a job is every MCM option,
   config key, dialogue line, quest and AI action in the whole list that touches it (the job scan), confirmed per mod
   from its feature map.
8. **Each exclusive job gets one owner** (or one owner per context, e.g. hostile vs non-hostile defeat). The others'
   overlapping FEATURES are switched off - not the whole mods. The owner is the mod that integrates best with the rest
   of the list (and with the AI layer), then the one that does the job better. Ranking criteria: rules\ranking.yaml.
9. **Hand-off points between owners are written down**: where one mod's job ends and another's begins, through which
   entry point (a mod event, a quest stage, a function), under which conditions.
10. **A "to be disabled" list** for mods whose features are all switched off or fully covered elsewhere. Before
    disabling: check dependents (plugin masters, scripts that call into the mod, merges and patches that include it).
11. **Not spammy.** Canned comments and notifications go off wherever the AI layer covers them. Keep the mechanics, cut
    the chatter. A text message only for something no HUD element shows.
12. **HUD: full information, one display per stat.** Positions are read from each mod's own script or INI; nothing
    overlaps; one in-game screenshot confirms it.
13. **Hotkeys: one key per action per context** (always / in a scene / in a menu), with a clash table that handles both
    key-code systems (DirectInput and Windows virtual keys).
14. **Logging has two modes**: verbose for test runs; engine-level only for play, with every per-mod debug option off.
15. **The user's content choices are inputs to every decision**, gathered by the questionnaire - never assumed and never
    shipped as defaults. A job that only exists for installed content (rules\jobs.yaml group "adult") is only raised
    when that content is installed.
16. **Every value reaches the game through the right route**: the MCM Memory / MCM Recorder profile; per-mod import
    files (complete or partial, with their version keys); configs that load automatically; INI patches that change only
    the decided keys; a manual list for what no file can carry, plus one-time button presses.
17. **Each mod's quirks are data** (imports that reset missing keys, files that must contain certain arrays, version
    gates, "never press this import"). They are recorded in the mod's adapter and respected.

## C. The AI layer (SkyrimNet) at the centre

18. **The AI layer owns talk, banter, narration and NPC initiative** unless the user answers otherwise. The other mods'
    comment and banter engines are switched off (rule 11).
19. **Every mod is judged three ways**: on its own, with the other mods, and with the AI integrations. The last one is
    the deciding view.
20. **Prompt hygiene: one source per rule.** Contradicting prompt packs are resolved; overrides and blanks go in the
    winning layer; duplicates render once.
21. **World rules (e.g. a "World Conduct" prompt pack) are optional and the user's.** Concord asks: keep the existing
    one / write a new one together / none. When one exists, no integration may contradict it.
22. **Awareness**: every mod state that matters becomes visible to the AI. Each character knows their own state; others
    see the visible signs. NPCs as well as the player.
23. **Action-list hygiene**: categories (the AI is only offered a limited number of actions per line), eligibility gates
    on every action, no duplicate actions across mods.
24. **Every stage change becomes an AI event, with its witnesses.**
25. **Cost discipline**: plain, cache-friendly text; AI calls only when something changed or is due; one model per job,
    chosen by measurement.

## D. Bridges - the AI decides, the mods execute

26. **The AI is the decision layer, the scripted mods are the mechanics layer.** A bridge action calls the mod's own
    entry point (mod event, function, quest stage); the mod then runs everything with its full mechanics.
27. **Bridges let the AI advance stages, not just start them.** The dialogue-menu steps that advance a mod become actions
    with the same script call and the same conditions. Flavour lines stay in the menu.
28. **Switch off a mod's own random triggers wherever the AI now decides.** Keep the mod's mechanics.
29. **No feature left behind.** When a random trigger is switched off, the AI gets an action for that feature AND the
    clock eventually offers it, so the feature still happens. A feature map therefore records every random trigger with
    the settings that switch it.
30. **Only hand-offs a mod supports itself**, whitelisted per event type, each mod pair tested once before it is on.
31. **One status record for the player, one owner at a time** (free / owned / captive / jailed / in a scene /
    mid-defeat ...). Every cross-mod move checks it plus the target mod's own guards. Never during scenes, defeat
    sequences, combat or loading.
32. **Outcomes are character decisions, not dice.** A script computes the situational facts; the AI decides in
    character.
33. **Off-screen NPCs act too** (raise a debt, file a bounty, start gossip); anything needing both characters present
    becomes a pending trigger.
34. **Use existing pipelines instead of parallel ones.** Never adopt a module that takes over another owner's job.
35. **Escalation ladders end in weighted rolls** across the mods that support the hand-off.

## E. The Chronicle (memory + clock) - generated at the end of every run

36. A catalogue entry per event type (IDs, stages and their meanings, what advances each and whether the mod or the AI
    does, endings, once / repeatable, alternatives, where progress is read, which events it can start, presence needs).
37. Instances with participants, status, script-written stage history and the AI's notes; live truth read from the game
    every turn; limits enforced in the catalogue AND in each action's eligibility; an index first, full records only
    for active chains; the clock calls the AI only when something is due; history records who knows what, real dates,
    places, exact numbers and secrets; no cap (manual compaction keeps hard facts verbatim); stored in the save with a
    readable mirror.

## F. Rules for every mod or patch Concord builds

38. **Modular, toggleable, tunable, for every character** (roles, not genders); all values in JSON.
39. **Soft dependencies only**: each integration switches itself off when its mod is missing.
40. **AI integration built in but switchable**; everything also works through hotkeys, the MCM and mod events.
41. **Self-contained assets** (copied and renamed into the built mod).
42. **Easy for an AI to maintain**: data-driven, small named scripts, verbose logs, documented keys, validating builds.
43. **Patches never edit other mods in place**; separate override mods with notes on what to re-apply after updates.
    DLLs built from GPL sources stay private unless their licence allows sharing.
44. **Every DLL is checked against the game runtime** (its Address Library format) and rebuilt when needed. Known trap:
    with S.L.A.C.K. installed, a DLL that fails to load crashes the game instead of showing an error.
45. **Test before anything goes live**: logs first; live tests (DevBench) where available.

## G. Workflow

46. **Order of work**: install everything, enable it, apply fixes, launch test; only then settings, INIs and bridges,
    all judged together; tuning and model tests last.
47. **Tools**: suggest the ones that would help; the user decides what is installed.
