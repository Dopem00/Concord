using System.Globalization;
using System.Text.RegularExpressions;
using Concord.Core.Decide;
using Concord.Core.Extract;
using Concord.Core.Vfs;

namespace Concord.Core.SkyrimNet;

/// <summary>What Concord may change in SkyrimNet's own files (they lie in MO2's Overwrite folder). An allow list: the files
/// and the settings named here, each with its kind (on/off, whole number, number), and the settings a plugin's own schema
/// names. Everything else stays closed, and an allowed file that holds something like a password or a key counts as closed
/// too: Concord does not show its values, copy it or write it.</summary>
public static class SnFiles
{
    public const string Route = "skyrimnet";
    private const string Root = "skse/plugins/skyrimnet/", Cfg = Root + "config/", Plugins = Cfg + "plugins/";
    public const string Dashboard = "Change it in SkyrimNet's dashboard.";
    public const string HoldsSecret = "This file holds a password or a key. Concord does not show its values and does not change it. " + Dashboard;
    public const string Closed = "This file is there for passwords or keys. Concord does not open it. " + Dashboard;
    public const string NotListed = "Concord changes only the switches, numbers and choices it knows in SkyrimNet's files. " + Dashboard;
    public const string SecretWish = "What you typed looks like a password or a key. Concord does not take it, show it or keep it.";

    // files that are there for credentials: refused by name, before anything is read
    private static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase) { "auth.yaml", "providers.yaml", "openrouter.yaml", "bardsinging.yaml" };

    // file -> setting -> b (on/off), i (whole number), f (number). Names from SkyrimNet's config\defaults_manifest.json
    private static readonly Dictionary<string, Dictionary<string, char>> Files = new(StringComparer.OrdinalIgnoreCase)
    {
        ["actorfilter.yaml"] = Of("AllowOnlyActorsCapableOfSpeech AllowSummonedOrReanimated",
            "",
            ""),
        ["agents.yaml"] = Of("agents.enable agents.enableDetailedLogging agents.enableMCPTools agents.persistChats",
            "agents.executionTimeoutSeconds agents.maxResponseLength",
            ""),
        ["chatui.yaml"] = Of("defaultTransform dialogueOnly pauseGame resetCapsLock showHistory",
            "fontSize maxMessages opacity verticalOffset width",
            ""),
        ["conversation.yaml"] = Of("takeover_before_audio",
            "max_chain_depth",
            "generation_timeout_seconds lead_seconds ttl_seconds.continuation ttl_seconds.directed ttl_seconds.player " +
            "ttl_seconds.reaction ttl_seconds.urgent"),
        ["dashboard.yaml"] = Of("show_test_locale ui_console_forward ui_prepaint",
            "",
            "ui_scale"),
        ["dialogueactions.yaml"] = Of("EnableBard EnableCarriage EnableCrime EnableFollower EnableInnkeeper EnableMarriage EnableMerchant EnableOther " +
            "EnableQuest EnableTrainer Enabled",
            "",
            ""),
        ["dialoguefilter.yaml"] = Of("enabled",
            "",
            ""),
        ["diary.yaml"] = Of("enabled exclude_from_recall respect_day_boundary",
            "max_recent_events max_recent_memories min_events_for_generation target_entry_length",
            "min_importance_score"),
        ["dynamicbio.yaml"] = Of("enabled preserve_core_personality",
            "max_memories max_recent_events",
            "min_importance_score"),
        ["evallabelling.yaml"] = Of("assistEnabled capture.actions capture.agents capture.bard_songs capture.bios capture.dialogue capture.dialogue_choice " +
            "capture.diary capture.gamemaster capture.memories capture.mood capture.omnisight capture.player " +
            "capture.search_queries capture.speaker capture.thoughts capture.translation labellingMode preJudge",
            "",
            ""),
        ["events.yaml"] = Of("global.enabled global.npcReactionsEnabled global.replacePlayerKillerName",
            "",
            "global.npcReactionCooldown"),
        ["harness.yaml"] = Of("enabled",
            "",
            ""),
        ["hotkey.yaml"] = Of("",
            "captureCrosshair continueNarration dialogueChoice generateDiaryBio interruptDialogue openLabelPanel recordSpeech " +
            "textInput toggleContinuousMode toggleDashboard toggleGameMaster toggleGlobalAI toggleOpenMic toggleWhisperMode " +
            "toggleWorldEventReactions voiceDialogueTransform voiceDirectInput voiceThought wheelMenu",
            ""),
        ["memory.yaml"] = Of("memory_retrieval.debug_recall_log memory_retrieval.decision_gate.enabled memory_retrieval.llm_search_query " +
            "performance.enable_background_processing",
            "boundary_config.max_events_per_segment boundary_config.max_segment_duration_minutes_real " +
            "boundary_config.max_time_gap_minutes_real boundary_config.min_events_per_segment " +
            "boundary_config.min_segment_duration_minutes_real memory_lifecycle.max_memories_per_actor " +
            "memory_retrieval.decision_gate.candidates_per_search memory_retrieval.decision_gate.max_picks " +
            "memory_retrieval.decision_gate.support_max_picks memory_retrieval.decision_gate.timeout_ms " +
            "memory_retrieval.line_related_memories memory_retrieval.max_memories_per_retrieval " +
            "performance.link_flush_cooldown_seconds performance.max_concurrent_generations performance.memory_batch_size " +
            "performance.reembed_threads vector_storage.hnsw_ef_construction vector_storage.hnsw_m " +
            "world_knowledge.max_always_inject world_knowledge.max_semantic_results",
            "generation_rules.min_importance_for_storage memory_retrieval.conversation_search.min_relevance_score " +
            "memory_retrieval.conversation_search.similarity_threshold memory_retrieval.decision_gate.min_probability " +
            "memory_retrieval.decision_gate.support_min_probability memory_retrieval.line_memory_floor " +
            "memory_retrieval.line_related_cut scoring_weights.actor scoring_weights.emotional scoring_weights.keyword " +
            "scoring_weights.location scoring_weights.semantic scoring_weights.temporal vector_storage.min_relevance_score " +
            "vector_storage.similarity_threshold world_knowledge.min_relevance_score world_knowledge.similarity_threshold " +
            "world_knowledge.weight_embedding world_knowledge.weight_importance world_knowledge.weight_keyword"),
        ["memoryfilter.yaml"] = Of("AllowOnlyActorsCapableOfSpeech AllowPlayerMemories EnableMemoryFiltering",
            "",
            ""),
        ["npcthoughts.yaml"] = Of("allowInlineInDialogue enabled",
            "eventHistoryCount perNPCCooldownSeconds",
            ""),
        ["omnisight.yaml"] = Of("omnisight.capture.conditions.daylight_only omnisight.capture.conditions.only_when_player_idle " +
            "omnisight.capture.conditions.require_3d_loaded omnisight.capture.subjects.actors.enabled " +
            "omnisight.capture.subjects.furniture.enabled omnisight.capture.subjects.items.capture_equipped_body_slot_items " +
            "omnisight.capture.subjects.items.capture_worn_items_on_actor_capture omnisight.capture.subjects.items.enabled " +
            "omnisight.capture.subjects.locations.enabled omnisight.capture.subjects.scene.capture_on_hotkey_enabled " +
            "omnisight.enabled omnisight.image.auto_filename omnisight.image.save_to_disk omnisight.worker.enabled",
            "omnisight.capture.subjects.items.render_height omnisight.capture.subjects.items.render_width " +
            "omnisight.capture.subjects.locations.refresh_interval_minutes " +
            "omnisight.capture.subjects.locations.wilderness_refresh_interval_minutes omnisight.image.capture_timeout_ms " +
            "omnisight.image.frame_change_interval_ms omnisight.image.jpeg_quality omnisight.image.max_resolution " +
            "omnisight.limits.max_screenshots_per_hour omnisight.limits.max_screenshots_per_session " +
            "omnisight.worker.cooldown_between_captures_seconds omnisight.worker.max_concurrent_captures",
            "omnisight.worker.check_interval_seconds"),
        ["playerdialogue.yaml"] = Of("enabled",
            "",
            ""),
        ["subtitlewindow.yaml"] = Of("fonts.chinese.bold fonts.japanese.bold fonts.korean.bold fonts.main.bold overHeads.shrinkWithDistance " +
            "speakerName.overHeads",
            "background.opacity outline overHeads.heightAboveHead overHeads.size position.maxHeight position.width position.x " +
            "position.y text.size",
            ""),
        ["ttstextfilter.yaml"] = Of("enabled",
            "",
            ""),
        ["universaltranslator.yaml"] = Of("enabled",
            "",
            ""),
        ["virtualentities.yaml"] = Of("allow_npc_reactions_to_private_events",
            "",
            ""),
        ["skyrimnet.yaml"] = Of("audio.pausesWithGame audio.playerVoiceAlwaysAtCamera audio.useEngineAudio content.autoUpdateBase " +
            "dialogue.decisions.useForMood dialogue.decisions.useForPlayerTarget dialogue.decisions.useForSpeakerSelection " +
            "dialogue.embedActionsInDialogue dialogue.enableTransformation dialogue.interruptDialogueOnVoiceStart " +
            "dialogue.speakerSelector.tagCompanion dialogue.speakerSelector.tagEngaged dialogue.speakerSelector.tagInScene " +
            "documentation.autoGenerate events.enableFiltering events.enableOutboundModEvents " +
            "facialAnimation.betterFacialAnimations facialAnimation.ttsVisemes gamemaster.agentEnabled gamemaster.enabled " +
            "gamemaster.excludeActorsInScenes general.globalAIEnabled general.showInGameNotifications locationAnalysis.namedPlaces " +
            "narration.disableDuringCombat narration.enabled narration.subtitlesOnly perception.allowActorsToPerceiveOwnDialogue " +
            "perception.checkLineOfSight perception.respectStealth perception.stealthVoiceNoise player.voiceInput " +
            "shouldSilenceActors soundeffects.enableInputSoundEffects soundeffects.enableNoTranscriptionSoundEffect " +
            "spatialAudio.enabled speech.shouldApplyTalkToPlayerPackage subtitles.enableConsoleOutput subtitles.enableNPCSubtitles " +
            "subtitles.enablePlayerSubtitles subtitles.offscreenAtBottom subtitles.pinyinToneColors telemetry.enabled " +
            "tracing.verboseInja triggers.allowMultiple tts.enableNPCNodeUpdates tts.enableNarratorAudioEffect " +
            "tts.enablePlayerThoughtAudioEffect vanillaDialogue.fixSubtitleDuringTTS vanillaDialogue.voicePlayerChoices " +
            "vanillaDialogue.voiceSilentNPCs",
            "actionManager.partialParameterThreshold audio.queueNearCompletionThreshold dialogue.decisions.recentEventCount " +
            "dialogue.eligibilityCheckTimeoutMs dialogue.speakerSelector.silenceChancePercent events.preloadCount " +
            "gamemaster.actionCooldownSeconds gamemaster.continuousSceneCooldownSeconds gamemaster.recentEventsCount " +
            "gamemaster.requestTimeoutSeconds locationAnalysis.indoorGridRadius locationAnalysis.outdoorGridRadius " +
            "logging.maxLogCount package.defaultFlags package.defaultPriority package.dialoguePackageDurationSeconds " +
            "papyrus.callTimeoutMs papyrus.decoratorWarmupActorCount speech.maxRecentSpeechCount " +
            "speech.recentSpeechTimeWindowSeconds tracing.retentionSeconds triggers.coalesceWindowMs triggers.eventQueueSize " +
            "tts.maxSegmentWords",
            "audio.listenerVolume audio.ttsMaxGain audio.ttsTargetRms audio.universalMaxVolume " +
            "dialogue.decisions.moodMinConfidence dialogue.decisions.speakerMinProbability " +
            "dialogue.distanceToDetectBackgroundDialogue facialAnimation.decayMultiplier facialAnimation.initialIntensity " +
            "facialAnimation.intensity facialAnimation.rampRate facialAnimation.syncOffset gamemaster.nearbyActorRadius " +
            "interaction.maxAudioDistance interaction.maxDistance interaction.nearbyNPCAwarenessMultiplier " +
            "interaction.normalMaxDistance interaction.pinnedTargetRangeMultiplier interaction.whisperMaxDistance " +
            "locationAnalysis.indoorRadius locationAnalysis.maxRadius perception.voiceRecognitionDays spatialAudio.maxDistance " +
            "spatialAudio.maxVolume spatialAudio.minDistance spatialAudio.minVolume spatialAudio.rolloffFactor"),
    };

    private static Dictionary<string, char> Of(string onOff, string whole, string number) =>
        new[] { (Keys: onOff, Kind: 'b'), (Keys: whole, Kind: 'i'), (Keys: number, Kind: 'f') }.SelectMany(x => x.Keys.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(k => (k, x.Kind)))
            .ToDictionary(x => x.k, x => x.Kind, StringComparer.OrdinalIgnoreCase);

    private static readonly Regex Crooked = new(@"//|(^|/)\.{1,2}(/|$)|[. ](/|$)|/[^/]*:", RegexOptions.CultureInvariant);

    /// <summary>The path as Windows takes it: "a/../b", "a//b", "b." and "b::$DATA" are all b.</summary>
    private static string Norm(string rel)
    {
        rel = rel.Replace('\\', '/').ToLowerInvariant();
        if (!Crooked.IsMatch(rel)) return rel;
        var parts = new List<string>();
        foreach (var raw in rel.Split('/'))
        {
            if (raw == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
            var p = (parts.Count > 0 && raw.IndexOf(':') is >= 0 and var at ? raw[..at] : raw).TrimEnd('.', ' ');
            if (p.Length > 0) parts.Add(p);
        }
        return string.Join('/', parts);
    }

    /// <summary>A file of SkyrimNet's folder: only this class says whether Concord may change it.</summary>
    public static bool Under(string? rel) => rel != null && Norm(rel).StartsWith(Root, StringComparison.Ordinal);

    // a copy, a backup or another kind of the same files ("Providers - Copy.yaml", "auth.json", "openrouter.yaml.bak")
    private static readonly Regex NeverLike = new(@"^(providers?|openrouter|bardsinging)|credential|(^|[^a-z])(o?auth|authentication|(auth|access)?[_-]?tokens|(auth|access)[_-]?token|providers?|openrouter|bardsinging|secrets?|api[_-]?keys?)([^a-z]|$)", Ci);

    private static bool ClosedName(string name) => Never.Contains(name) || NeverLike.IsMatch(name) && !name.EndsWith(".prompt", StringComparison.OrdinalIgnoreCase);

    // the four files themselves, copied or renamed a little, wherever they lie; and SkyrimNet's folder, renamed or copied as a whole.
    // (?>...) = no second try at the front part: a name of 60 digits would take for ever
    private static readonly Regex NeverCopy = new(@"^(?>(copy|of|old|backup|my|[0-9 ._()[\]-])*)(auth|providers|(?<json>openrouter|bardsinging))(copy|old|backup|bak)?([^a-z/][^/]*)?\.(ya?ml|(?(json)json|ya?ml))([^a-z][^/]*)?$", Ci);
    private static readonly Regex Theirs = new(@"(^|/)skse/plugins/[^/]*skyrimnet[^/]*/|(^|/)[^/]*skyrimnet[^/]*/config/", Ci | RegexOptions.RightToLeft);   // the last such folder of the path
    // what these hold is told by their folder, and a trigger may be called "secret_meeting"
    private static readonly Regex Content = new("(^|/)(actions|triggers|prompts)/", Ci);

    /// <summary>By name alone, for a path in Data and for a full one.</summary>
    public static bool IsClosed(string rel) =>
        Norm(rel) is var r && r[(r.LastIndexOf('/') + 1)..] is var name && (Never.Contains(name) || NeverCopy.IsMatch(name) || ClosedName(name) && Theirs.Match(r) is { Success: true } m && !Content.IsMatch(r[(m.Index + m.Length)..]));

    /// <summary>The file on the disk is closed under this name or under any other one it has (a link, a second name).</summary>
    public static bool ClosedFile(string? path) => path != null && (IsClosed(path) || FileNames.Of(path).Any(IsClosed));

    /// <summary>The same for a file that is only hashed, and there are hundreds of thousands of them: the disk is asked for other names
    /// only where such a file can be, in the two kinds SkyrimNet keeps passwords and keys in. No value is read there.</summary>
    public static bool ClosedToHash(string path) => IsClosed(path) || Path.GetExtension(path).ToLowerInvariant() is ".yaml" or ".yml" or ".json" && FileNames.Of(path).Any(IsClosed);

    /// <summary>For everything that opens files without looking at the name: a closed one is an IOException, unopened.</summary>
    public static string Openable(string path) => ClosedFile(path) ? throw new IOException(Closed) : path;

    /// <summary>The file's bytes; none for a closed one, which stays unopened.</summary>
    public static byte[] Bytes(string path) => ClosedFile(path) ? [] : File.ReadAllBytes(path);

    /// <summary>Why a file named by its full path is not opened, or null: by name first, a file of SkyrimNet's by what is in it too.</summary>
    public static string? PathProblem(string path)
    {
        if (ClosedFile(path = Path.GetFullPath(path))) return Closed;
        return FileNames.Of(path).Append(path).Any(p => Theirs.IsMatch(Norm(p))) && HasSecret(path) ? HoldsSecret : null;
    }

    private static bool IsPlugin(string rel) =>
        Norm(rel) is var r && r.StartsWith(Plugins, StringComparison.Ordinal) && r[Plugins.Length..].Split('/') is [{ Length: > 0 }, "settings.yaml"];

    /// <summary>The file is on the allow list (the setting is a question of its own).</summary>
    public static bool Allowed(string rel) =>
        !IsClosed(rel) && (IsPlugin(rel) || Norm(rel) is var r && r.StartsWith(Cfg, StringComparison.Ordinal) && Files.ContainsKey(r[Cfg.Length..]));

    /// <summary>b, i or f; m = one of the schema's choices; null = not on the list.</summary>
    private static char? KindOf(SettingRow r, string rel)
    {
        if (r.Key is not { Length: > 0 } key || key.Contains('[') || ConfigExtractor.IsSecret(key) || !Allowed(rel)) return null;
        if (!IsPlugin(rel)) return Files[Norm(rel)[Cfg.Length..]].TryGetValue(key, out var k) ? k : null;
        if (r.MenuName?.StartsWith(SnSettings.PluginMenu, StringComparison.Ordinal) != true) return null;
        return r.Kind switch
        {
            "toggle" => 'b',
            "menu" when r.Choices is { Count: > 0 } => 'm',
            "slider" or "value" => Whole(r.Live) && (r.Default == null || Whole(r.Default)) ? 'i' : 'f',
            _ => null,
        };
    }

    /// <summary>A key code: Hotkey.yaml's own keys, or a plugin's setting its schema calls a hotkey (HotkeyHomes proves that).</summary>
    public static bool AllowedKey(string rel, string key) => Allowed(rel) && !ConfigExtractor.IsSecret(key) &&
        (IsPlugin(rel) || Norm(rel) == HotkeyHomes.SkyrimNetHotkeys && Files["hotkey.yaml"].ContainsKey(key));

    /// <summary>Why Concord does not write into this file, or null. A closed file is not opened to find out.</summary>
    public static string? FileProblem(string rel, Provider? winner) =>
        IsClosed(rel) || winner is { Loose: true } && ClosedFile(winner.FullPath) ? Closed : Under(rel) && winner is { Loose: true } && HasSecret(winner.FullPath) ? HoldsSecret : null;

    /// <summary>Why this setting stays closed, or null.</summary>
    public static string? Problem(SettingRow r, string rel, string? value) =>
        KindOf(r, rel) is not { } kind ? NotListed : Fits(kind, r, value) ? null : "The value in the file is not of the kind Concord knows for this setting. " + Dashboard;

    private static bool Whole(string? s) => int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);

    private static double? Plain(string? s) => s is { Length: <= 20 } &&
        double.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static bool Fits(char kind, SettingRow r, string? value) => value != null && kind switch
    {
        'b' => bool.TryParse(value, out _),
        'i' => Whole(value),
        'f' => Plain(value) != null,
        _ => r.Choices!.Contains(value, StringComparer.Ordinal),
    };

    /// <summary>The wish as the file takes it, or why not.</summary>
    public static (string Value, string? Problem) Fit(SettingRow r, string rel, string? old, string wish)
    {
        var w = wish.Trim();
        if (KindOf(r, rel) is not { } kind) return (w, NotListed);
        if (kind == 'b')
            return w.ToLowerInvariant() switch
            {
                "on" or "true" or "yes" or "1" => ("true", null),
                "off" or "false" or "no" or "0" => ("false", null),
                _ => (w, "This setting is a switch: it takes on or off."),
            };
        if (kind == 'm')
            return r.Choices!.FirstOrDefault(c => c.Equals(w, StringComparison.OrdinalIgnoreCase)) is { } choice ? (choice, null)
                : (w, $"This setting takes one of these: {string.Join(" / ", r.Choices!.Take(12))}{(r.Choices!.Count > 12 ? " / ..." : "")}.");
        if (Plain(w) is not { } n) return (w, "This setting takes a number.");
        if (kind == 'i' && !Whole(w)) return (w, "This setting takes a whole number.");
        if (r.Min is { } min && n < min) return (w, string.Create(CultureInfo.InvariantCulture, $"This setting starts at {min}."));
        if (r.Max is { } max && n > max) return (w, string.Create(CultureInfo.InvariantCulture, $"This setting ends at {max}."));
        if (n < 0 && r.Min == null && !(Plain(old) < 0) && !(Plain(r.Default) < 0)) return (w, "This setting takes no number below 0.");
        return (w.TrimStart('+'), null);
    }

    // ------------------------------------------------------------------ passwords and keys
    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>A text that holds something shaped like a password or a key.</summary>
    public static bool LooksSecret(string? s) => SecretShape.In(s);

    // "name: value", also in a comment, in quotes or inside { }
    private static readonly Regex Pair = new(
        @"(?<![\w.\-])[""']?(?<name>[A-Za-z_][\w.\-]*)[""']?[ \t]*[:=](?=[\s""'\[{|>]|$)[ \t]*(?<value>""[^""\n]*""|'[^'\n]*'|[^\s,}\]#][^,}\]\n]*|)", Ci | RegexOptions.Multiline);
    private static readonly Regex Name = new(
        @"(api_?key|access_?key|auth_?key|private_?key|client_?key|secret(_?key)?|token|password|passwd|passphrase|credentials?|bearer|pwd|(api|access|auth|private|client)_?keys|secrets|passwords)(_?base64)?(_?\d+)?$", Ci);
    private static readonly Regex Pass = new("(passwords?|passwd|passphrase|pwd)$", Ci);
    private static readonly Regex KeyEnd = new("key(_?base64)?$", Ci);
    private static readonly HashSet<string> BlockStart = ["", "|", ">", "|-", ">-", "|+", ">+"];

    private static bool Empty(string v) => v is "" or "null" or "~" or "{" or "[" or "{}" or "[]" || bool.TryParse(v, out _) ||
        double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    /// <summary>Is there a password or a key in this file's text: by a value's shape, or by a name with something behind it.
    /// Comments count. An empty "api_key:" is no key.</summary>
    public static bool SecretIn(string text)
    {
        text = text.Replace("\r\n", "\n");
        if (LooksSecret(text)) return true;
        foreach (Match m in Pair.Matches(text))
        {
            var name = m.Groups["name"].Value.Replace('-', '_');
            var v = m.Groups["value"].Value;
            if (v.IndexOf(" #", StringComparison.Ordinal) is >= 0 and var at) v = v[..at];
            v = v.Trim().Trim('"', '\'').Trim();
            var named = Name.IsMatch(name) || Secrets.Is(name, v);
            if (v.Length > 0 && v.All(char.IsDigit) && Pass.IsMatch(name)) return true; // a password of digits
            if (named && BlockStart.Contains(v) ? BlockHolds(text, m.Index) : !Empty(v) && (named || v.Length >= 8 && KeyEnd.IsMatch(name))) return true;
        }
        return false;
    }

    /// <summary>The lines under this one that go further in (or are a list) hold a value.</summary>
    private static bool BlockHolds(string text, int index)
    {
        var start = index == 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1;
        static int Indent(string l) => l.Length - l.TrimStart(' ', '\t').Length;
        var lines = text[start..].Split('\n');
        foreach (var l in lines.Skip(1))
        {
            var v = l.Trim();
            if (v.Length == 0 || v[0] == '#') continue;
            if (Indent(l) <= Indent(lines[0]) && !v.StartsWith("- ", StringComparison.Ordinal)) return false;
            if (v.StartsWith("- ", StringComparison.Ordinal)) v = v[2..].Trim();
            if (v.EndsWith(':')) continue;
            if (v.IndexOf(": ", StringComparison.Ordinal) is >= 0 and var c) v = v[(c + 2)..].Trim();
            if (!Empty(v.Trim('"', '\''))) return true;
        }
        return false;
    }

    /// <summary>Two bytes a letter without the mark in front: no text Concord can look through, so it counts as one with a key.</summary>
    public static bool SecretIn(byte[]? bytes) => bytes != null && (!(bytes is [0xFF, 0xFE, ..]) && bytes.Contains((byte)0) || SecretIn(ExtractContext.Decode(bytes)));

    /// <summary>A file Concord cannot read or may not open counts as one that holds a key.</summary>
    public static bool HasSecret(string path)
    {
        try { return ClosedFile(path) || File.Exists(path) && (new FileInfo(path).Length > 1 << 20 || SecretIn(File.ReadAllBytes(path))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }
}
