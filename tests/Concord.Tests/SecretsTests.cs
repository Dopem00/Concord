using System.Text;
using Concord.Core.Decide;
using Concord.Core.Deliver;
using Concord.Core.Extract;
using Concord.Core.Settings;
using Shape = Concord.Core.SkyrimNet.SecretShape;

namespace Concord.Tests;

/// <summary>The one rule for passwords and keys. Every value here is made up.</summary>
public static class SecretsTests
{
    private const string Plain = "hunter-two-plain";   // no shape of a key: only the name can hide it

    [Test]
    public static void A_secret_is_known_by_the_words_of_its_name()
    {
        foreach (var name in new[]
                 {
                     "sPassword", "OpenAiPassword", "sPASSWORD", "password2", "strPwd", "userpwd", "Main.sPassword", "sPassword:Main", "PasswordForServer",
                     "sApiKey", "api_keys", "api_keys[0]", "llm.api_keys[2].value", "apiKeys", "APIKEY", "openaiapikey", "sOpenAIKey", "elevenLabsKey", "Deepgram_Key", "x-api-key", "API Key",
                     "sAccessToken", "auth_token", "client_secret", "sClientSecret", "sSecret", "bot_token_2", "Credentials.openai", "sAuthKey", "private_key", "login.sPass",
                 })
            Assert.True(Secrets.Is(name, Plain), name);
    }

    [Test]
    public static void Hotkeys_switches_and_numbers_stay_visible()
    {
        foreach (var (name, value) in new[]
                 {
                     ("iKeyCode", "42"), ("sHotkey", "F5"), ("ToggleKey", "LShift + K"), ("KeyBinding", "0x2A"), ("KeyBinding", "Ctrl+Alt+Delete"), ("iHotkey:Main", "-1"), ("Keys.iQuickAccessKey", "33"),
                     ("sQuickAccessKey", "Left Shift"), ("AccessKey", "57"), ("keys.menu", "Numpad 5"), ("hotkey1", "44"), ("Secret.iToggleKey", "42"), ("sSkeletonKeyName", "Skeleton Key"),
                     ("max_tokens", "4096"), ("iTokenCount", "12"), ("bUsePassword", "1"), ("bShowPassword", "true"), ("iPasswordLength", "12"), ("sMonkey", "banana"), ("sKeyword", "ActorTypeNPC"),
                     ("sPassiveEffect", "glow"), ("bypass", "yes"), ("sKeyMesh", "clutter/key01.nif"), ("iSecretDoors", "3"), ("sTokenItem", "0x800|Made Up.esp"), ("sCompass", "north"),
                 })
            Assert.False(Secrets.Is(name, value), $"{name} = {value}");
    }

    [Test]
    public static void A_password_of_digits_and_a_key_by_its_shape_are_hidden()
    {
        Assert.True(Secrets.Is("sPassword", "20271"), "all digits");
        Assert.True(Secrets.Is("serverPassword", "4711"), "all digits");
        foreach (var value in new[] { "sk-" + "abcdefghij0123456789", "Bearer " + "abcdefgh12345678", "https://me:" + "hunter2@example.org/x", "https://discord.com/api/webhooks/" + "123456/abcdefghijklmnopqrstuvw1" })
            Assert.True(Secrets.Is("sNote", value), value);
        foreach (var value in new[] { "task-made-up-name-of-something", "meshes/desk-lamp-with-a-long-name.nif", "https://example.org/page", "0123-4567-89ab-cdef" })
            Assert.False(Secrets.Is("sNote", value), value);
    }

    /// <summary>The table of the second look at the rule (1 January 2027), line by line.</summary>
    [Test]
    public static void The_table_of_names()
    {
        const string abc = "abc123", word = "hunter2", sixteen = "0a1b2c3d4e5f6a7b", long32 = "0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d";
        foreach (var (name, value) in new[]
                 {
                     ("Login.sPassword", word), ("Login.spassword", word), ("Login.sPassword", "84721953"), ("sPasswordBackup", word), ("Login.pwd", word), ("passphrase", word), ("OpenAiPassword", word),
                     ("Login.sApiKey", abc), ("Login.sAPIKey", abc), ("sApiKeys", abc), ("ApiKey2", abc), ("x-api-key", abc), ("OPENAI_API_KEY", abc), ("llm.api_key", abc), ("api_keys[0]", abc),
                     ("token", abc), ("secret", abc), ("bearer", abc), ("authToken", abc), ("clientSecret", abc), ("BotToken2", abc), ("private_key", abc), ("Authorization", "Basic abc123"),
                     ("webhookUrl", "https://discord.com/api/webhooks/1/abcDEF"), ("elevenLabsKey", sixteen), ("elevenLabsKey", long32), ("API Key", abc), ("Your password", abc), ("Access token", abc),
                     ("Passwort", word), ("mot de passe", word), ("sParola", word), ("пароль", word), ("密码", word), ("contraseña", word), ("sHasło", word), ("şifre", word), ("パスワード", word), ("비밀번호", word),
                     ("Url", "https://tts.example/v1?key=abc123def456"), ("Url", "https://me:" + "hunter2@host/"), ("Note", "my key is sk-" + "0123456789abcdef01234567"),
                     ("Keys", "[sk-" + "0123456789abcdef01, sk-" + "76543210fedcba9801]"), ("sId", long32), ("sApiKey", "12345"),
                 })
            Assert.True(Secrets.Is(name, value), $"hidden: {name} = {value}");
        foreach (var (name, value) in new[]
                 {
                     ("iKeyCode", "42"), ("KeyBinding", "42"), ("key", "42"), ("iAccessKey", "42"), ("sHotkey", "F5"), ("ToggleKey", "0xD2"), ("keyword", "WeapTypeSword"), ("monkey", "1"), ("TurnkeyMode", "true"),
                     ("max_tokens", "4096"), ("maxTokens", "4096"), ("tokenLimit", "4096"), ("tokens_per_minute", "60"), ("General.Token", "5"), ("bShowPassword", "true"), ("iPasswordLength", "8"),
                     ("sSecretDoorSound", "doorstone"), ("bSecretEntrance", "1"), ("TokenItemCount", "3"), ("StandardBearer", "Jon"), ("iTorchBearerChance", "25"), ("sModHash", long32), ("PresetKey", "Nord_Female_Warrior_Preset_01"),
                 })
            Assert.False(Secrets.Is(name, value), $"shown: {name} = {value}");
        // hidden although it can be harmless: nothing tells a word chosen as a secret from the name of a thing in the game
        Assert.True(Secrets.Is("sSecret", "doorstone") && Secrets.Is("pass", "doorstone") && Secrets.Is("client_keys", "doorstone"), "not to be told apart from a password");
    }

    /// <summary>Hotkeys, passes of a shader and names that only speak of a key: hidden once, and then nobody could change them.</summary>
    [Test]
    public static void Hotkeys_and_shader_passes_under_the_name_of_a_key_stay()
    {
        foreach (var (name, value) in new[]
                 {
                     ("LLMKey", "F9"), ("TTSKey", "Numpad0"), ("client_keys", "Ctrl+1"), ("sTTSKey", "V"), ("iTTSKey", "45"), ("iClientKey:Main", "88"), ("sAuthKey", "Left Shift + F5"), ("private_key", "DIK_F7"), ("sttKey", "Mouse4"),
                     ("pass", "0.5"), ("pass1", "blur"), ("sPass", "main"), ("pass", "12"), ("Shader.pass", "first one"), ("blur.pass", "x"), ("pass.strength", "0.25"), ("sPass2", "Horizontal"), ("RenderPass", "opaque"), ("sShadowPass", "main"),
                     ("Shadow Realm.pass", "soft"), ("Shader.pass", "0.5,-0.5"), ("Shadow.pass", "1024"), ("blur.pass", "ps_main"), ("Render.pass", "-100"),
                     ("sMasterKeyHolder", "Lydia"), ("sWebhookName", "Town crier"), ("sParolaChiave", "spada"), ("presetKey", "OrcMaleWarriorPreset02"), ("sRewardToken", "GoldenClawToken02"), ("api_key_name", "the blue one"),
                 })
            Assert.False(Secrets.Is(name, value), $"{name} = {value}");
        foreach (var (name, value) in new[]
                 {
                     ("LLMKey", Plain), ("TTSKey", Plain), ("client_keys", Plain), ("tts.key", Plain), ("LLMKey", "20271"), ("sApiKey", "12"), ("sApiKey", "num12345"), ("pass", "4711"), ("pass", "0012"), ("login.pass", "blurry"), ("user_pass", "12"),
                     // the word of a shader in the name of the section saves no password
                     ("Shadow Realm.pass", "hunter2"), ("Render Server.pw", "hunter2"), ("Render Server.pw", "rosebud"), ("ShadowServer.sPass", "hunter2"), ("Depth.pass", "hunter-two"), ("Lens.pass", "rose!bud"), ("sPass:Shadow Realm", "hunter2"),
                     ("sParola", Plain), ("presetKey", "0a1b2c3d4e5f6a7b8c9d"), ("sPasswordName", Plain), ("sPassword", "main"), ("sPassword", "F9"),
                 })
            Assert.True(Secrets.Is(name, value), $"{name} = {value}");
    }

    /// <summary>More words for a password or a key, and beside each the normal setting it must leave alone.</summary>
    [Test]
    public static void More_words_for_a_key_are_known_and_their_neighbours_stay()
    {
        foreach (var name in new[]
                 {
                     "pw", "sPW", "Login.pw", "psw", "mdp", "oauth", "sTwitchOAuth", "cred", "clave", "contrasenya", "S\u0130FRE", "\u015E\u0130FRE", "kullaniciSifresi", "pass_ftp", "sPassUser", "PassForServer", "passwrd", "sSerialKey", "X-Auth",
                     "id_token", "user_token", "JWTtoken", "Secrets.sVoice", "secrets.voice", "sVoice:Secrets", "tokens.user", "providers[0].key",
                 })
            Assert.True(Secrets.Is(name, Plain), name);
        foreach (var name in new[] { "session_id", "sCookie", "pat", "github_pat", "ActivationKey" }) Assert.True(Secrets.Is(name, "0a1b2c3d4e5f6a7b8c9d"), name + ": a long mix");
        foreach (var name in new[] { "client_secret", "auth_token", "access_token", "bot_token", "webhook_secret" }) Assert.True(Secrets.Is(name, "12345678"), name + ": digits only");
        foreach (var (name, value) in new[]
                 {
                     ("sCookie", "Sweetroll"), ("CookieRecipe", "egg, flour"), ("session_id", "20270101-123456-ab12"), ("bPat", "1"), ("sPatAnimation", "pat_dog.hkx"), ("ActivationKey", "F5"), ("sActivationKey", "Hold E"), ("license", "MIT"), ("license", "GPL-3.0-or-later"),
                     ("bUseOAuth", "true"), ("OAuth.url", "https://host.example/start"), ("sEnclave", "north"), ("sCredit", "me"), ("sPowerWord", "fus"), ("PWRating", "5"), ("bot_token", "512"), ("session_tokens", "128000"), ("sGridToken", "10000"),
                     ("Secrets.iDoors", "3"), ("Secrets.bShow", "true"), ("Secrets.sMap", "maps/secret.dds"), ("Secrets.sKey", "F5"), ("Tokens.sItem", "Septim"), ("tokens.eos", "<|im_end|>"), ("tokens.sGold", "GoldCoin01"),
                     ("providers[0].key", "openai"), ("voices[1].key", "eleven_labs"), ("sSessionName", "evening"), ("bHasLoot", "1"), ("sPassenger", "Lydia"),
                 })
            Assert.False(Secrets.Is(name, value), $"{name} = {value}");
    }

    /// <summary>Keys of well-known services under a name that says nothing, and texts that only begin like one.</summary>
    [Test]
    public static void Keys_of_more_services_are_known_by_their_shape()
    {
        const string mix = "0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d6e7f";
        foreach (var value in new[]
                 {
                     "https://hooks.slack.com/services/" + "T0/B0/abcDEF12", "https://discord.com/api/v10/webhooks/" + "123456/abcdefghijklmnop", "gsk" + "_" + mix, "r8" + "_" + mix, "pplx" + "-" + mix, "glpat" + "-" + mix[..20], "npm" + "_" + mix,
                     "SG" + "." + mix[..16] + "." + mix[..20], "M" + mix[..23] + "." + mix[..6] + "." + mix[..30], "123456789" + ":AA" + mix[..33], "oauth:" + mix[..30], "Basic " + "bWU6aHVudGVyMg==", "Basic " + "bWU6aHVudGVyMnR3bzEyMzQ1",
                 })
        {
            Assert.True(Secrets.Is("sNote", value), value);
            Assert.False(Secrets.Hide("asked " + value + " again").Contains(value[^10..], StringComparison.Ordinal), value);
        }
        foreach (var value in new[] { "Basic Enchantments", "Basic 2", "Basic WeaponsAndArmorReplacerSE", "npm_scripts", "pplx-small", "gsk_mode", "oauth: speak to the Jarl", "SG.Main.Window", "Mod.Organizer.Settings", "r8_format", "/api/v10/webhooks/" })
            Assert.False(Secrets.Is("sNote", value), value);
    }

    /// <summary>Before each slow pattern stands a quick look. It may only save time: where it says no, the pattern must say no as well.</summary>
    [Test]
    public static void The_quick_look_never_says_no_where_the_pattern_says_yes()
    {
        string[] bits =
        [
            "key", "Pass", "pwd", "PW", "token", "Secret", "cred", "bearer ", "auth", "webhook", "cookie", "session", "pin", "pat", "psw", "mdp", "clave", "senha", "haslo", "has\u0142o", "sifre", "\u015E\u0130FRE", "parola", "\u212Aey", "contrasena", "contrase\u00F1a",
            "sk" + "-", "sk" + "_", "AI" + "za", "gh" + "p_", "github" + "_pat_", "xox" + "b-", "AK" + "IA", "hf" + "_", "ey" + "J", "-----BEGIN ", "RSA PRIVATE KEY", "/api/", "v10/", "webhooks/", "hooks.slack.com/services/", "gsk" + "_", "r8" + "_", "pplx" + "-", "glpat" + "-", "npm" + "_",
            "SG" + ".", "oauth:", "M", ":AA", "Basic ", "authorization: ", "token ", "://", "me:", "@", "host.example", ":8080", "?", "&", "#", ";", "=", "api_key", "sig", ".", "-", "_", " ", "\n", "\u00E9", "Main.", "fDepth", "sName",
            "0123456789", "12345", "AbCdEf0123456789", "abcdefghijklmnop", "ABCDEFGHIJKLMNOP", "x1y2z3A4B5C6", "0123456789", "AbCdEf0123456789", "x1y2z3A4B5C6", "q9w8e7r6t5y4u3i2o1p0", "/", "+", "==",
        ];
        var made = new Random(20270101);
        var (names, shapes, heads, runs) = (0, 0, 0, 0);
        for (var i = 0; i < 60_000; i++)
        {
            var s = string.Concat(Enumerable.Range(0, made.Next(1, 9)).Select(_ => bits[made.Next(bits.Length)]));
            if (Secrets.MaybePattern.IsMatch(s)) { names++; Assert.True(Secrets.Maybe(s), "a name: " + s); }
            if (Shape.Shape.IsMatch(s)) { shapes++; Assert.True(Shape.CanShape(s), "a shape: " + s); }
            if (Shape.Header.IsMatch(s)) { heads++; Assert.True(Shape.CanHeader(s), "a header: " + s); }
            if (Shape.Run.IsMatch(s)) { runs++; Assert.True(Shape.CanRun(s), "a run: " + s); }
        }
        Assert.True(names > 1000 && shapes > 200 && heads > 200 && runs > 1000, $"enough of each to mean something: {names}, {shapes}, {heads}, {runs}");
        Assert.False(Secrets.Maybe("Main.fValue12") || Shape.CanShape("0.5 and a note") || Shape.CanHeader("0.5 and a note") || Shape.CanRun("a note of many short words, longer than one key"), "and a plain setting is done with at once");
    }

    /// <summary>Everybody's settings are read again after an update: hiding must cost little beside the reading itself. Both are measured
    /// here one after the other, so a slow PC changes nothing.</summary>
    [Test]
    public static void Hiding_costs_little_beside_reading_the_settings()
    {
        var text = "[Main]\n" + string.Concat(Enumerable.Range(0, 4000).Select(i => $"; how deep the snow lies in the hold number {i}\nfDepth{i} = 0.{i}\nsName{i} = some words about it\n"));
        double Time(Action a) { var t = System.Diagnostics.Stopwatch.StartNew(); a(); return t.Elapsed.TotalMilliseconds; }
        var (read, all) = (double.MaxValue, double.MaxValue);
        // .NET makes a method fast only after some calls and a quiet moment: both are warm before the clock counts. Then by turns,
        // so that a busy moment of the PC falls on both
        for (var round = 0; round < 110; round++)
        {
            if (round is 40 or 80) Thread.Sleep(300);
            var (r, a) = (Time(() => ConfigExtractor.Raw(".ini", text)), Time(() => ConfigExtractor.Keys(".ini", text)));
            if (round >= 80) (read, all) = (Math.Min(read, r), Math.Min(all, a));
        }
        // measured on 1 January 2027: 3.4 times at most with the quick look before the patterns (Secrets.Maybe), 7 times or more without it
        Assert.True(all < read * 5, $"8,000 settings: read in {read:0.0} ms, with the passwords hidden in {all:0.0} ms");
    }

    /// <summary>What a strict reader found hidden for no reason, or missed (1 January 2027).</summary>
    [Test]
    public static void Names_of_the_game_stay_and_odd_names_of_keys_are_found()
    {
        foreach (var (name, value) in new[]
                 {
                     ("sNote", "Gives the bearer resistance to fire"), ("sNote", "Shield Bearer Companion"), ("sNote", "Requires authorization: speak to the Jarl"), ("Token.iCount", "5"), ("Secret.bEnabled", "true"),
                     ("Secret.fChance", "0.5"), ("Token.sMesh", "a.nif"), ("Show password", "on"), ("Enable Torch Bearer", "on"), ("iPasswordTimeout", "30 s"), ("sTorchBearer", "Lydia"), ("sRewardToken:Main", "0x800~Mod.esp"),
                     ("sSkillToken", "Smithing"), ("sPasswordDoorText:Main", "Speak"), ("iPasswordGold", "10000"), ("max_tokens", "auto"), ("eos_token", "<eos>"), ("session_tokens_limit", "4000"), ("AccessKey", "Apostrophe"),
                     ("AccessKey:Controls", "Semicolon"), ("sServiceKey", "Comma"), ("sServiceKey", "PgUp"), ("sAccessKey", "Mouse4+Shift"), ("config:SKSE/Plugins/PasswordOverhaul.ini#Main.sName", "Gold door"), ("f.ini#Controls.sAccessKey", "F5"),
                 })
            Assert.False(Secrets.Is(name, value), $"{name} = {value}");
        Assert.False(Secrets.Is("bShowPasswordHint", null) || Secrets.Is("iPasswordLength:Main", null) || Secrets.Is("max_tokens", null), "a switch and a number with no value yet");
        foreach (var (name, value) in new[]
                 {
                     ("pass", Plain), ("wifiPass", Plain), ("openai.key", Plain), ("keys.openai", Plain), ("secrets.openai", Plain), ("tokens.discord", Plain), ("sMasterKey", Plain), ("passkey", Plain), ("sTTSKey", Plain), ("sLLMKey", Plain),
                     ("auth", Plain), ("sPIN", "4711"), ("Kennwort", Plain), ("MotDePasse", Plain), ("config:SKSE/Plugins/x.ini#Main.sToken", Plain), ("mcm:Menu|Page|Your password#0", Plain), ("myRewardToken", "0a1b2c3d4e"),
                 })
            Assert.True(Secrets.Is(name, value), $"{name} = {value}");
        Assert.True(Secrets.Is("sPassword", null) && Secrets.Is("api_key", ""), "known by the name alone");
        var toggle = new SettingRow("mcm:M|P|Show password#0", "Mod", "mcm", "Menu", null, "P", null, "Show password", null, 0, null, "toggle", null, null, null, null, null, null, null, null, null, null, null, null, null, null);
        Assert.True(SettingDecisions.ValueProblem(toggle, "on") == null, "a switch is decided");
        Assert.Contains("only what Concord shows", SettingDecisions.ValueProblem(toggle, "<secret>") ?? "", "but not with the mask");
        var pem = Secrets.Hide("a\n-----BEGIN PRIVATE KEY-----\nAbCd\n-----END PRIVATE KEY-----\nb");
        Assert.True(!pem.Contains("AbCd") && pem.EndsWith("\nb", StringComparison.Ordinal), pem);
        Assert.Equal("skyrim is a game", Secrets.Hide("skyrim is a game", ["skyrim"]), "a common word");
    }

    /// <summary>What the second strict reader got out of Concord, and the names and texts beside it that stay (1 January 2027).</summary>
    [Test]
    public static void Other_spellings_passwords_inside_a_value_and_logins_without_https_are_found()
    {
        foreach (var name in new[] { "sPassWord2", "PassWd", "PassPhrase", "PassCode", "Pass-Word", "PASSword", "APIkey", "APItoken", "OpenAIkey", "ElevenLabsKEY", "Access-Key-Id", "AUTHkey", "ClientSECRET",
                     // a word in front that only ends like the "by" of bypass or the "over" of overpass
                     "LobbyPassWord", "sRecoverPassWord", "StandbyPassWd", "LobbyPassCode", "sDiscoverPassPhrase", "TelecomPassWord2", "lobby_pass_codes" })
            Assert.True(Secrets.Is(name, Plain) && Secrets.Is("Main." + name, Plain), name);
        foreach (var (name, value) in new[]
                 {
                     ("sPassword", "12 monkeys"), ("sPassword", "none of your business"), ("api_key", "3 blind"), ("sProxy", "me:hunter2@proxy.example:8080"), ("sProxy", "me:hunter2@proxy.example"), ("sAsk", "https://host.example/?pass=hunter2"),
                     ("sUrl", "http://:hunter2@host/"), ("sUrl", "https://me:it's,2@host/"), ("sUrl", "https://h.example/?passwd=hunter2"), ("sUrl", "https://h.example/?auth=hunter2"), ("sUrl", "https://h.example/?a=1&client_secret=hunter2"),
                     ("sUrl", "https://h.example/?access_key=hunter2"), ("sUrl", "https://h.example/?authkey=hunter2"), ("sUrl", "https://h.example/?subscription-key=hunter2"), ("sUrl", "https://h.example/?xi-api-key=hunter2"),
                     ("sUrl", "https://h.example/#access_token=hunter2"), ("sUrl", "host;password=hunter2"), ("sUrl", "https://hooks.slack.com/services/T0/B0/abcDEF12"), ("sConnect", $"Server=x,User=me,Password={Plain}"),
                     ("sCommand", $"login --user me --password {Plain}"), ("note", $"password: {Plain}"), ("headers[0]", $"xi-api-key: {Plain}"), ("text", $"a=1\nsPassword={Plain}"),
                 })
            Assert.True(Secrets.Is(name, value), $"{name} = {value}");
        foreach (var (name, value) in new[]
                 {
                     ("sBypassWord", "door"), ("iCompassCode", "12"), ("sByPassCode", "door"), ("sTrespassWord", "halt"), ("RiverOverpassCode", "north"), ("encompass_code", "x"), ("sPassWordHint", "the dog"), ("iPasswordTimeout", "30 s"), ("sContact", "Contact:me@x.org"), ("sMail", "mailto:me@x.org"), ("sPackage", "npm:tool@1.2.3"),
                     ("sUrl", "https://h.example/?compass=north&sort_key=name&max_tokens=4096"), ("sText", "Press the key: F5 opens the menu"), ("sText", "Gives a pass - the key is under the mat"), ("quickAccessKey", "F5"), ("AccessKey", "F5"),
                 })
            Assert.False(Secrets.Is(name, value), $"{name} = {value}");
        foreach (var (ext, text) in new[] { (".json", $"{{\"settings\":[{{\"id\":\"sPassword\",\"value\":\"{Plain}\"}},{{\"id\":\"iCount\",\"value\":\"4711\"}}]}}"), (".yaml", $"settings:\n  - id: sPassword\n    value: {Plain}\n  - id: iCount\n    value: 4711\n") })
        {
            var keys = ConfigExtractor.Keys(ext, text);
            Assert.False(keys.Any(k => k.Value.Contains(Plain, StringComparison.Ordinal)), ext + ": " + string.Join(" | ", keys));
            Assert.True(keys.Any(k => k.Value == "4711"), ext + ": the one beside it stays");
            Assert.True(ConfigExtractor.SecretsIn(ext, text).Contains(Plain), ext + ": lines of the file");
        }
        // the profile of a mod that keeps every menu: only the label beside the value tells
        var profile = ConfigExtractor.Keys(".json", $"{{\"settings\":[{{\"optionLabel\":\"Voice API Key\",\"value\":\"{Plain}\",\"valueText\":\"{Plain}\"}},{{\"optionLabel\":\"Volume\",\"value\":\"80\"}}]}}");
        Assert.True(!profile.Any(k => k.Value.Contains(Plain, StringComparison.Ordinal)) && profile.Any(k => k.Value == "80"), string.Join(" | ", profile));
        Assert.False(Concord.Core.Settings.SettingPatch.Values("a.json", System.Text.Encoding.UTF8.GetBytes($"{{\"id\":\"sPassword\",\"value\":\"{Plain}\"}}")).Any(v => v.Value == Plain), "the page All settings");
    }

    /// <summary>"name: old -> new", as every preview of a change says it: each of the two values is judged by itself.</summary>
    [Test]
    public static void An_old_and_a_new_value_are_two_values()
    {
        foreach (var line in new[]
                 {
                     "Use password: 0 -> 1", "  Main.bUsePassword: 0 -> 1", "Use password: (not set) -> 1", "TTS key: V -> B", "Main.iTTSKey: (not in the file) -> F9", "Some Mod: Use password: off -> on",
                     "Password Doors: Volume: 80 -> 90", "Password Doors: Use password: off -> on", "Secret Key Doors: Door colour: red -> blue", "Your password: <secret> -> <secret>",
                 })
        {
            Assert.Equal(line, Secrets.Hide(line), "harmless");
            Assert.Equal(line.Trim(), Concord.Cli.McpServer.PreviewLines("Preview: nothing has changed yet.\n" + line + "\n").Single(), "in the question of an AI app");
        }
        foreach (var (line, want) in new[]
                 {
                     ("Your password: hunter-old -> hunter-new", "Your password: <secret>"), ("Your password: 0 -> hunter-new", "Your password: <secret>"), ("Your password: hunter-old -> 0", "Your password: <secret>"),
                     ("Your password: (not set) -> hunter-new", "Your password: <secret>"), ("Your password: <secret> -> hunter-new", "Your password: <secret>"), ("Your password: my: old one -> x", "Your password: <secret>"),
                     ($"  Main.api_key: V -> {Plain}", "  Main.api_key: <secret>"), ($"TTS key: {Plain} -> V", "TTS key: <secret>"),
                     ("Password Doors: Your password: hunter-old -> x1", "Password Doors: Your password: <secret>"), ("Password Doors: hunter-old", "Password Doors: <secret>"),
                 })
            Assert.Equal(want, Secrets.Hide(line), line);
    }

    /// <summary>"Key" is the beginning of other words too, and keywords are everywhere in Skyrim.</summary>
    [Test]
    public static void A_keyword_is_no_key()
    {
        foreach (var (name, value) in new[]
                 {
                     ("sAccessKeyword", "VendorItemArmor"), ("sPrivateKeyword", "LocTypeInn"), ("sClientKeyword", "ActorTypeNPC"), ("SecretKeyhole", "behind the altar"), ("Main.sAccessKeywords", "VendorItemArmor,VendorItemWeapon"),
                     ("sClientKeyboard", "QWERTY"), ("sClientKeybinds", "default"), ("sSecretKeystone", "the blue one"), ("[AccessKeywords].sFirst", "VendorItemArmor"),
                 })
            Assert.False(Secrets.Is(name, value), $"{name} = {value}");
        // a real one beside each
        foreach (var name in new[] { "sAccessKey", "sPrivateKey", "sClientKey", "SecretKey", "Main.sAccessKeys", "sClientKeyValue", "AccessKeyId", "[AccessKeys].sFirst" })
            Assert.True(Secrets.Is(name, Plain), name);
        Assert.True(Secrets.Is("sAccessKeyword", "sk-" + "hunter0123456789abcdef"), "its shape tells");
    }

    /// <summary>A section [Keys] holds the keys of the keyboard as often as the keys of a service: the value tells.</summary>
    [Test]
    public static void Below_a_heading_of_keys_the_name_of_a_key_is_a_hotkey()
    {
        foreach (var (name, value) in new[]
                 {
                     ("Keys.TTS", "V"), ("Keys.LLM", "F9"), ("Keys.STT", "Left Shift"), ("TTS:Keys", "V"), ("Keys.sDiscord", "Ctrl+D"), ("Keys.TTS", "0x2F"), ("AccessKeys.Open", "Tab"), ("AccessKeys.Close", "Shift+Tab"), ("ClientKeys.Menu", "Numpad5"),
                     ("HotKeys.LLM", "Space"), ("keys.openai", "F8"), ("Keys.TTS", "unbound"), ("Keys.TTS", "47"),
                 })
            Assert.False(Secrets.Is(name, value), $"{name} = {value}");
        foreach (var (name, value) in new[]
                 {
                     ("Keys.TTS", Plain), ("Keys.LLM", "hunter2"), ("Keys.openai", Plain), ("TTS:Keys", Plain), ("AccessKeys.Open", Plain), ("ClientKeys.Menu", "hunter-two"), ("keys.deepgram", "0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d"),
                     ("Keys.sPassword", "Home"), ("Keys.pin", "1234"), ("AccessKeys.first", "4071822936"), ("Keys.client_key", "Home"),
                 })
            Assert.True(Secrets.Is(name, value), $"{name} = {value}");
    }

    /// <summary>The last look at what goes out takes only pairs and the shapes of keys: a normal answer leaves as it came.</summary>
    [Test]
    public static void A_normal_answer_leaves_byte_for_byte()
    {
        foreach (var text in new[]
                 {
                     "SHA-256: 0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d  Concord-0.2.5.zip", "md5 0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d", "0x0001A2B3 (Skyrim.esm:01A2B3) NPC_ \"Jon\" EDID EncBandit01Template",
                     "{\"id\": \"0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d\", \"mod\": \"Skeleton Key Restored SE v1.2.3\", \"keywords\": [\"ActorTypeNPC\", \"WeapTypeSword\"]}",
                     "Keyword: WeapTypeSword, ArmorHeavy\nkeys: 42, F5\n  sHotkey = F5\n  iKeyCode = 42\nmax_tokens = 4096", "| Skeleton Key Fix | meshes/clutter/key01.nif | 3 |\r\n| Passive Regeneration | wins |",
                     "Press a key: F5 opens the menu. Secret doors: 3. Tokens: 12", "usage: concord settings set KEY VALUE [--into NAME]   see https://www.nexusmods.com/skyrimspecialedition/mods/12345?tab=files&file_id=678",
                     // Concord's own advice, and headings that begin with such a word
                     "error: 'Main.sPassword' is a password or a key. Concord does not write it: change it in the mod's own menu or by hand.", "secret: the door behind the altar", "PASS: every check", "Passwords and keys: hidden",
                     "'Main.sName' stands beside a password. Change it in the game: the menu of the mod has it",
                     "mod 'Dawnguard - Key of Secrets' v2, 1,204 file(s), won 12, lost 3 (cache 0a1b2c3d4e5f6a7b8c9d0e1f2a3b4c5d)", "[12:03:44] KeywordManager.psc(120): passed 3 forms to SecretPassageScript",
                 })
            Assert.Equal(text, Concord.Cli.McpServer.Covered(text), text);
    }

    [Test]
    public static void Lines_of_a_file_are_shown_without_their_secrets()
    {
        foreach (var (line, want) in new[]
                 {
                     ($"sPassword={Plain}", "sPassword=<secret>"),
                     // a long name, and two lines that only look like a heading
                     ("Password for the AI voice service: hunter2", "Password for the AI voice service: <secret>"),
                     ("password for my account on the server: hunter-two", "password for my account on the server: <secret>"), ("The password of the user for the proxy = hunter-two", "The password of the user for the proxy = <secret>"),
                     ("\"The password you use to log in to the server\": \"hunter-two\", \"x\": 1", "\"The password you use to log in to the server\": \"<secret>\", \"x\": 1"),
                     ("this is the password that I use for my own voice server: hunter-two", "this is the password that I use for my own voice server: <secret>"),
                     ("User and password: hidden-treasure42", "User and password: <secret>"), ("pass: the old oak tree", "pass: <secret>"),
                     ($"; old sPassword = {Plain}, more", "; old sPassword = <secret>"),
                     ($"  \"api_key\": \"{Plain}\",", "  \"api_key\": \"<secret>\","),
                     ($"{{\"a\": 1, \"password\": \"with \\\" quote\", \"b\": 2}}", "{\"a\": 1, \"password\": \"<secret>\", \"b\": 2}"),
                     ($"api_keys: [{Plain}, other]", "api_keys: <secret>"),
                     ($"[12:03] asked https://example.org/?api_key={Plain}&x=1", "[12:03] asked https://example.org/?api_key=<secret>&x=1"),
                     ("authorization: Bearer abcdefgh12345678", "authorization: Bearer <secret>"),
                     ($"sPassword:Main = {Plain}", "sPassword:Main = <secret>"), ($"api_keys[0] = {Plain}", "api_keys[0] = <secret>"), ($"{{\"name\":\"sPassword\",\"value\":\"{Plain}\"}}", "{\"name\":\"sPassword\",\"value\":\"<secret>\"}"),
                     ($"<Password>{Plain}</Password>", "<Password><secret></Password>"), ($"<add key=\"Password\" value=\"{Plain}\"/>", "<add key=\"Password\" value=\"<secret>\"/>"), ("password:hunter2", "password:<secret>"),
                     ($"run --password {Plain} --x", "run --password <secret> --x"), ($"{{\"api_keys\":[\"{Plain}\"],\"n\":1}}", "{\"api_keys\":\"<secret>\",\"n\":1}"),
                     ("property Token = None on script Foo", "property Token = None on script Foo"), ("{\"home\":\"https://x.org\",\"author\":\"me@x.org\"}", "{\"home\":\"https://x.org\",\"author\":\"me@x.org\"}"),
                     ("{\"lines\":[\"Authorization: Basic abc\"],\"n\":1}", "{\"lines\":[\"Authorization: Basic <secret>\"],\"n\":1}"), ("sPassword:Main", "sPassword:Main"),
                     ($"Concord read the setting. The old sPassword: {Plain}", "Concord read the setting. The old sPassword: <secret>"), ($"here is what your login password = {Plain}", "here is what your login password = <secret>"),
                     ($"secret: {Plain}", "secret: <secret>"), ($"Login and password: {Plain}", "Login and password: <secret>"),
                     ("max_tokens: 4096", "max_tokens: 4096"), ("iHotkey=42 ; F8", "iHotkey=42 ; F8"), ("api_key:", "api_key:"), ("api_keys: [", "api_keys: ["), ("", ""), ("key", "key"),
                 })
            Assert.Equal(want, Secrets.Hide(line), line);
        Assert.Equal($"a=1\r\nsPassword=<secret>\r\nb=2\r\n", Secrets.Hide($"a=1\r\nsPassword={Plain}\r\nb=2\r\n"), "line ends stay");
    }

    [Test]
    public static void The_files_own_parser_finds_what_a_line_alone_does_not_tell()
    {
        var yaml = $"api_keys:\n  - {Plain}\n  - abc\nprivate_key: |\n  first made up line\n  second made up line\nname: x\n";
        var shown = Secrets.Hide(yaml, ConfigExtractor.SecretsIn(".yaml", yaml));
        foreach (var s in new[] { Plain, "- abc", "first made up", "second made up" }) Assert.False(shown.Contains(s, StringComparison.Ordinal), s + " in " + shown);
        Assert.Contains("name: x", shown, "the rest stays");
    }

    [Test]
    public static void A_line_of_any_length_is_read_in_time()
    {
        var w = System.Diagnostics.Stopwatch.StartNew();
        foreach (var part in new[] { "a", "a ", "key ", "key=", "\"key\":", "\"", "token: {", "://", "bearer " })
            Secrets.Hide(string.Concat(Enumerable.Repeat(part, 20_000)));
        Assert.True(w.Elapsed < TimeSpan.FromSeconds(20), $"took {w.Elapsed}");
    }

    [Test]
    public static void The_extraction_hides_them_in_every_kind_of_file()
    {
        foreach (var (ext, text) in new[]
                 {
                     (".ini", $"[Main]\nsPassword={Plain}\niHotkey=42\n"), (".json", $"{{\"OpenAiPassword\": \"{Plain}\", \"iHotkey\": 42}}"),
                     (".toml", $"sApiKey = \"{Plain}\"\niHotkey = 42\n"), (".yaml", $"api_keys:\n  - {Plain}\niHotkey: 42\n"),
                 })
        {
            var keys = ConfigExtractor.Keys(ext, text);
            Assert.False(keys.Any(k => k.Value.Contains(Plain)), ext);
            Assert.True(keys.Any(k => k.Value == Secrets.Mask), ext + " names it");
            Assert.True(keys.Any(k => k.Key.EndsWith("iHotkey", StringComparison.Ordinal) && k.Value == "42"), ext + " shows the hotkey");
        }
    }

    [Test]
    public static void The_mask_is_never_written_into_a_file()
    {
        foreach (var (rel, text) in new[] { ("a.ini", "[Main]\r\nsName=x\r\n"), ("a.json", "{\"Main\": {\"sName\": \"x\"}}"), ("a.toml", "[Main]\nsName = \"x\"\n"), ("a.yaml", "Main:\n  sName: x\n") })
            foreach (var wish in new[] { "<secret>", " <SECRET> ", "\"<secret>\"", "a <secret> b" })
            {
                var said = "";
                try { SettingPatch.Set(rel, Encoding.UTF8.GetBytes(text), "Main.sName", wish); } catch (InvalidOperationException e) { said = e.Message; }
                Assert.Contains("only what Concord shows", said, rel);
                var r = ConfigPatcher.Patch(Path.GetExtension(rel), text, new Dictionary<string, string> { ["Main.sName"] = wish });
                Assert.True(r.Problems.Count > 0 && r.Text == text, $"{rel}: {wish}");
            }
    }

    [Test]
    public static void No_password_is_written_by_a_patch_and_no_text_says_it()
    {
        foreach (var (ext, text) in new[] { (".ini", $"[Main]\nsPassword={Plain}\nsNote=x\n"), (".json", $"{{\"Main\": {{\"sPassword\": \"{Plain}\", \"sNote\": \"x\"}}}}"), (".toml", $"[Main]\nsPassword = \"{Plain}\"\nsNote = \"x\"\n"), (".yaml", $"Main:\n  sPassword: {Plain}\n  sNote: x\n") })
            foreach (var (key, value) in new[] { ("Main.sPassword", "other-made-up"), ("Main.sPassword", ""), ("Main.sNote", "sk-" + "abcdefghij0123456789") })
            {
                var r = ConfigPatcher.Patch(ext, text, new Dictionary<string, string> { [key] = value });
                var said = string.Join(" ", r.Problems);
                Assert.Contains("is a password or a key", said, ext + key);
                Assert.True(r.Text == text && !said.Contains(Plain) && (value.Length == 0 || !said.Contains(value)), ext + key);
            }
    }

    [Test]
    public static void Two_line_diffs_and_a_command_line_hide_the_password_next_door()
    {
        var a = $"[Main]\nsPassword={Plain}\nsNote=x\n";
        var d = Concord.Core.Map.SettingsStage.Diff(a, a.Replace("=x", "=y"), "a.ini", "ini");
        Assert.True(!d.Contains(Plain) && d.Contains("+sNote=y"), d);
        Assert.Equal("concord settings set sPassword <secret> --into x", "concord " + Secrets.HideArgs(["settings", "set", "sPassword", Plain, "--into", "x"]), "two words");
        Assert.Equal("settings change mod|file|sPassword --value <secret> --json", Secrets.HideArgs(["settings", "change", "mod|file|sPassword", "--value", Plain, "--json"]), "an option");
        Assert.Equal("patch-test a.ini sPassword=<secret>", Secrets.HideArgs(["patch-test", "a.ini", "sPassword=" + Plain]), "one word");
        // a file that stays: what was typed is left out under every name
        foreach (var (args, kept) in new (string[], string)[]
                 {
                     (["settings", "change", "mcmhelper:Code|sCode:Main", "--value", Plain, "--json"], "settings change mcmhelper:Code|sCode:Main --value <secret> --json"), (["settings", "change", "x", "--value=" + Plain], "settings change x --value=<secret>"),
                     (["settings", "set", "sCode:Main", Plain, "--into", "x"], "settings set sCode:Main <secret> --into x"), (["redo", "add", "--set", "Main.sCode=" + Plain, "--mod", "M"], "redo add --set Main.sCode=<secret> --mod M"),
                     (["patch-test", "a.ini", "sCode=" + Plain], "patch-test a.ini sCode=<secret>"),
                     (["settings", "--workspace", "W", "set", "sCode:Main", Plain], "settings --workspace W set sCode:Main <secret>"), (["settings", "set", "sCode:Main", "--json", Plain], "settings set sCode:Main --json <secret>"),
                     (["settings", "set", "--json", "sCode:Main", Plain, "--into", "x"], "settings set --json sCode:Main <secret> --into x"),
                 })
        {
            Assert.Equal(kept, Secrets.ReportArgs(args), "the command");
            Assert.False(Secrets.HideTyped($"no such thing: '{Plain}' at line 3", Secrets.Typed(args)).Contains(Plain), "the text of the fault");
        }
        // a short word has no shape: it goes where it stands by itself, and the words around it stay
        foreach (var word in new[] { "hunter", "rosebud", "abc", "secret", "a+b" })
        {
            var typed = Secrets.Typed(["settings", "set", "sCode:Main", word]);
            foreach (var (text, want) in new[] { ($"no such thing: '{word}' at line 3", "no such thing: '<secret>' at line 3"), ($"Main.sCode\n cannot be {word}.\n   at X", "Main.sCode\n cannot be <secret>.\n   at X"), ($"[{word}] [{word}]", "[<secret>] [<secret>]") })
                Assert.Equal(want, Secrets.HideTyped(text, typed), word);
        }
        Assert.Equal("a hunterville in Abcdefg.cs:line 12", Secrets.HideTyped("a hunterville in Abcdefg.cs:line 12", ["hunter", "abc", "12"]), "only whole words of three signs and more");
        Assert.Equal("settings find code --exact", Secrets.ReportArgs(["settings", "find", "code", "--exact"]), "a name is no value");
    }

    [Test]
    public static void A_menu_text_field_with_a_password_is_hidden_in_what_the_companion_answers()
    {
        var result = System.Text.Json.Nodes.JsonNode.Parse($$"""
            {"mods": [{"name": "Made Up", "pages": [{"name": "", "options": [{"label": "API Key", "type": "input", "value": "{{Plain}}"}, {"label": "Toggle Key", "type": "keymap", "value": 42}, {"label": "Name", "type": "input", "value": "x"}]}]}],
             "changes": [{"change": {"option": {"label": "Password"}, "value": "{{Plain}}"}, "before": "{{Plain}}2", "status": "set"}]}
            """)!.AsObject();
        var kept = Concord.Core.Live.Companion.Hidden(result).ToJsonString();
        Assert.True(!kept.Contains(Plain) && kept.Contains("42") && kept.Contains("\"x\""), kept);
        Assert.Contains(Plain, result.ToJsonString(), "the answer itself stays");
        Assert.Contains("is a password or a key", Concord.Core.Live.Companion.Refused([System.Text.Json.Nodes.JsonNode.Parse($$"""{"option": {"label": "Password"}, "value": "{{Plain}}"}""")]), "not sent");
        Assert.True(Concord.Core.Live.Companion.Refused([System.Text.Json.Nodes.JsonNode.Parse("""{"option": {"label": "Name"}, "value": "<secret>"}""")]) == Secrets.MaskWish, "nor the mask");
        Assert.True(Concord.Core.Live.Companion.Refused([System.Text.Json.Nodes.JsonNode.Parse("""{"option": {"label": "Password on"}, "value": true}""")]) == null, "a switch is sent");
    }

    [Test]
    public static void Log_lines_in_a_report_hide_them()
    {
        var dir = Path.Combine(Path.GetTempPath(), "concord-secrets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "MadeUp.log"), $"asked with api_key={Plain}\nAuthorization: Bearer abcdefgh12345678\nmade up line\n");
            var rules = new Concord.Core.Verify.SessionRules { Watch = [new() { Label = "w", Pattern = "api_key|Authorization|made up", Keep = 9, Rx = new("api_key|Authorization|made up") }] };
            var lines = string.Join("\n", Concord.Core.Verify.SessionReport.Watched(dir, null, DateTime.Now.AddHours(-1), DateTime.Now.AddHours(1), rules));
            Assert.True(!lines.Contains(Plain) && !lines.Contains("abcdefgh12345678") && lines.Contains("made up line") && lines.Contains("api_key=<secret>"), lines);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void The_answer_for_an_AI_is_looked_at_once_more_and_JSON_stays_JSON()
    {
        Assert.Equal("a\nsPassword = <secret>", Concord.Cli.McpServer.Covered("a\nsPassword = " + Plain), "text");
        var json = Concord.Cli.McpServer.Covered("{\"note\": \"sk-" + "abcdefghij0123456789\", \"authorization\": \"Bearer abcdefgh12345678\", \"n\": 1}");
        Assert.Equal("{\"note\":\"<secret>\",\"authorization\":\"Bearer <secret>\",\"n\":1}", System.Text.Json.Nodes.JsonNode.Parse(json)!.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), "JSON");
    }

    [Test]
    public static void The_question_before_a_write_shows_no_password()
    {
        var ws = Path.Combine(Path.GetTempPath(), "concord-secrets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(ws);
        Concord.Cli.McpServer.CanElicit = false;
        try
        {
            foreach (var chat in new[] { true, false })
            {
                Concord.Cli.McpServer.ChatApprovalForTests = chat;
                (string? Refused, string? Approved) Ask(string? yes) => Concord.Cli.McpServer.Approval("change it", yes, ["settings", "change", "config:a.ini#Main.sPassword", "--value", Plain, "--apply"], ws, CancellationToken.None).GetAwaiter().GetResult();
                var first = Ask(null).Refused ?? "";
                Assert.True(first.Length > 0 && !first.Contains(Plain) && (!chat || first.Contains("a.ini#Main.sPassword")), first);
                if (chat) Assert.True(Ask(System.Text.RegularExpressions.Regex.Match(first, "ok-[0-9a-f]+").Value).Approved != null, "the yes still counts");
            }
            Assert.False(File.ReadAllText(Path.Combine(ws, "ledger", "approvals.jsonl")).Contains(Plain), "the log");
        }
        finally { Concord.Cli.McpServer.ChatApprovalForTests = null; Directory.Delete(ws, true); }
    }

    [Test]
    public static void A_password_decided_long_ago_goes_to_the_list_by_hand_and_the_rest_is_delivered()
    {
        static SettingRow Row(string key, string live) => new("config:a.ini#" + key, "Mod", "config", "a.ini", null, null, null, key, null, 0, null, "value", null, null, null, null, null, null, "a.ini", key, live, null, null, null, null, null);
        var plan = DeliveryPlan.Build([new(Row("Main.sPassword", Secrets.Mask), Plain, "set", "", "user", false), new(Row("Main.sName", "x"), "y", "set", "", "user", false)],
            new DeliveryOptions { ConfigModName = "C", ProfileName = "P", RecordingName = "R" });
        Assert.Equal("manual,config", string.Join(",", plan.Select(i => i.Route)), "each on its own");
        Assert.Equal(plan[0].Detail, Concord.Cli.McpServer.Covered(plan[0].Detail!), "an AI app gets the advice whole");
    }

    [Test]
    public static void A_pin_keeps_no_password()
    {
        var dir = Path.Combine(Path.GetTempPath(), "concord-secrets-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.ini");
            File.WriteAllText(file, $"[Main]\nsPassword={Plain}\niKey=42\n");
            var pins = new Concord.Core.Update.PinFile();
            foreach (var (key, value) in new (string, string?)[] { ("Main.sPassword", null), ("Main.sPassword", "other"), ("Main.iKey", "<secret>") })
            {
                var said = "";
                try { Concord.Core.Update.Pins.Add(pins, file, key, value, null); } catch (InvalidOperationException e) { said = e.Message; }
                Assert.True(said.Length > 0 && !said.Contains(Plain) && pins.Pins.Count == 0, $"{key} {value}: {said}");
            }
            // one from an older Concord
            pins.Pins.Add(new Concord.Core.Update.Pin { Id = "p1", File = file, Key = "Main.sPassword", Value = Plain });
            var states = Concord.Core.Update.Pins.Check(pins);
            Assert.Equal("closed", states[0].State, "not compared");
            Assert.False((Concord.Core.Update.Pins.Render(states) + Concord.Core.Update.Pins.Line(states[0])).Contains(Plain), "shown");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public static void A_change_beside_a_password_leaves_its_bytes_alone()
    {
        foreach (var (rel, text) in new[]
                 {
                     ("a.ini", $"[Main]\r\nsPassword={Plain}\r\nsName=x\r\n"), ("a.json", $"{{\"Main\": {{\"sPassword\": \"{Plain}\", \"sName\": \"x\"}}}}"),
                     ("a.toml", $"[Main]\nsPassword = \"{Plain}\"\nsName = \"x\"\n"), ("a.yaml", $"Main:\n  sPassword: {Plain}\n  sName: x\n"),
                 })
        {
            var after = Encoding.UTF8.GetString(SettingPatch.Set(rel, Encoding.UTF8.GetBytes(text), "Main.sName", "y"));
            Assert.Contains(Plain, after, rel);
            Assert.False(after.Contains(Secrets.Mask), rel);
            Assert.Equal(text.Length, after.Length, rel);
        }
    }

    /// <summary>A made-up list with a password in every kind of file, each with its own text: then no command says one and no file
    /// of the workspace holds one. Backups and staged copies are the player's own files and keep them.</summary>
    [Test]
    public static void A_list_full_of_passwords_shows_and_keeps_none()
    {
        string Made(string where) => "made-up-" + where + "-pass";
        var files = new Dictionary<string, string>
        {
            ["mods/Full Mod/SKSE/Plugins/FullMod.ini"] = $"[Main]\n; the old one was {Made("comment")}\nsPassword={Made("ini")}\nsName=x\nsNote=sk-{"ini0123456789abcdefgh"}\niHotkey=42\n",
            ["mods/Full Mod/SKSE/Plugins/FullMod.json"] = $"{{\n  \"OpenAiPassword\": \"{Made("json")}\",\n  \"jsonName\": \"x\",\n  \"api_keys\": [\"{Made("jsonlist")}\"]\n}}\n",
            ["mods/Full Mod/SKSE/Plugins/FullMod.toml"] = $"[main]\nsApiKey = \"{Made("toml")}\"\ntomlName = \"x\"\n",
            ["mods/Full Mod/SKSE/Plugins/FullMod.yaml"] = $"api_keys:\n  - {Made("yaml")}\n  - {Made("yamltwo")}\nyamlName: x\n",
            ["mods/Full Mod/MCM/Config/Full_Id/config.json"] = "{\"modName\": \"Full_Id\", \"displayName\": \"Full\", \"minMcmVersion\": 9, \"content\": [{\"id\": \"sPassword:Main\", \"text\": \"Password\", \"type\": \"input\", \"valueOptions\": {\"sourceType\": \"ModSettingString\"}}]}",
            ["mods/Full Mod/MCM/Config/Full_Id/settings.ini"] = $"[Main]\nsPassword={Made("mcm")}\n",
            ["mods/Full Mod/MCM/Settings/Full_Id.ini"] = $"[Main]\nsPassword={Made("mcmuser")}\n",
            ["mods/Full Mod/SKSE/Plugins/StorageUtilData/FullSettings.json"] = $"{{\"string\": {{\"fullpassword\": \"{Made("storage")}\", \"fullname\": \"x\"}}}}",
            ["mods/Full Mod/Full_DISTR.ini"] = $"; sPassword = {Made("distr")}\nSpell = 0x800~Full.esp|ActorTypeNPC\n",
            ["profiles/Test/Skyrim.ini"] = $"[General]\nsServerPassword={Made("gameini")}\nsLanguage=ENGLISH\n",
            ["profiles/Test/settings.ini"] = "[General]\nLocalSettings=true\n",
            ["profiles/Test/SkyrimPrefs.ini"] = "[Display]\niSize W=1920\n",
        };
        files["overwrite/SKSE/Plugins/SkyrimNet/config/Providers.yaml"] = $"providers:\n  - name: one\n    api_key: {Made("provider")}\n";
        using var sb = new Sandbox(files);
        sb.FakeRecords();
        // what a Concord before this rule kept of the running game's menus
        var dump = $$"""{"action": "dump", "dry_run": false, "mods": [{"name": "Full", "script": "Full_MCM", "mcm_id": "full", "pages": [{"page": "", "name": "", "options": [{"label": "Your password", "type": "input", "value": "{{Made("live")}}"}, {"label": "Name", "type": "input", "value": "x"}]}]}]}""";
        files["state/live/dump.json"] = dump;
        Directory.CreateDirectory(Path.Combine(sb.Ws, "state", "live"));
        File.WriteAllText(Path.Combine(sb.Ws, "state", "live", "dump-20270101.json"), dump);
        var said = new StringBuilder();
        void Run(params string[] a) { var (code, text) = sb.Run(a); said.AppendLine($"##### {string.Join(" ", a.Take(3))} ({code})").AppendLine(text); }
        string At(string rel) => Path.Combine(sb.Root, rel);
        const string dir = "mods/Full Mod/SKSE/Plugins/FullMod";

        foreach (var name in new[] { "sPassword", "OpenAiPassword", "api_keys", "sApiKey", "sServerPassword", "fullpassword", "sNote" })
        {
            Run("settings", "find", name);
            Assert.Contains(Secrets.Mask, said.ToString()[said.ToString().LastIndexOf("#####", StringComparison.Ordinal)..], name + " is found, and hidden");
            Run("settings", "find", name, "--json", "--all-json");
            Run("refs", name);
        }
        Run("refs", "password"); Run("refs", "api_key"); Run("live", "page"); Run("live", "diff");
        Run("sheet"); Run("settings", "page"); Run("settings", "page", "--json"); Run("settings", "export", "--out", Path.Combine(sb.Ws, "export.json"));
        var advice = said.ToString().Split('\n').First(l => l.Contains("It can miss a password", StringComparison.Ordinal));
        Assert.True(advice.Contains("before you share it") && Concord.Cli.McpServer.Covered(advice) == advice, "an AI app gets the advice whole: " + Concord.Cli.McpServer.Covered(advice));
        Run("report", "gameini"); Run("report", "configs"); Run("dossier", "Full Mod"); Run("map", "auto"); Run("hotkeys"); Run("decide", "queue"); Run("symptom", "crash"); Run("session"); Run("health", "--json");
        foreach (var ext in new[] { ".ini", ".json", ".toml", ".yaml" })
        {
            Run("keys", At(dir + ext));
            Run("keys", At(dir + ext), "--json");
        }
        // changes right beside them: what is shown of the file, and what a log of it keeps
        foreach (var (ext, key) in new[] { (".ini", "Main.sName"), (".json", "jsonName"), (".toml", "main.tomlName"), (".yaml", "yamlName") })
        {
            Run("patch-test", At(dir + ext), key + "=y");
            Run("settings", "set", key, "y", "--source", "config");
            Run("redo", "add", "--mod", "Full Mod", "--file", "SKSE/Plugins/FullMod" + ext, "--change", "the name", "--set", key + "=x");
            File.WriteAllText(At(dir + ext), File.ReadAllText(At(dir + ext)).Replace("=x", "=old").Replace("\"x\"", "\"old\"").Replace(": x", ": old"));
        }
        Run("redo", "check"); Run("redo", "show"); Run("redo", "apply"); Run("redo", "apply", "--json");
        Assert.Contains("+sName=y", said.ToString(), "the change itself is shown");
        Assert.Contains("+ sName=x", said.ToString(), "and the preview of the redo");

        // somebody gives the mask back, or a new password: no, and with the reason
        foreach (var (name, value, why) in new[] { ("Main.sName", "<secret>", "only what Concord shows"), ("Main.sPassword", "new-made-up", "is a password or a key"), ("sServerPassword", "new-made-up", "is a password or a key") })
        {
            var (code, text) = sb.Run("settings", "set", name, value, "--source", name.StartsWith('s') ? "gameini" : "config");
            Assert.True(code != 0 && text.Contains(why) && !text.Contains("new-made-up"), $"{name}: {text}");
            said.AppendLine(text);
        }
        foreach (var set in new[] { "Main.sPassword=" + Made("ini"), "Main.sName=<secret>" })
        {
            var (code, text) = sb.Run("redo", "add", "--mod", "Full Mod", "--file", "SKSE/Plugins/FullMod.ini", "--change", "c", "--set", set);
            Assert.True(code != 0 && !text.Contains(Made("ini")), $"{set}: {text}");
        }
        Run("redo", "add", "--mod", "Full Mod", "--file", "SKSE/Plugins/FullMod.ini", "--change", "sPassword = " + Made("ini"), "--why", "password: " + Made("ini"));
        Run("redo", "list"); Run("redo", "show"); Run("redo", "apply", "--json");
        Run("pin", "add", At(dir + ".ini"), "--key", "Main.sPassword"); Run("pin", "check");

        string[] secrets = [.. files.Values.SelectMany(t => System.Text.RegularExpressions.Regex.Matches(t, "made-up-[a-z]+-pass|sk-ini[0-9a-z]+")).Select(m => m.Value).Distinct()];
        Assert.Equal(15, secrets.Length, "one in each file");
        var out_ = said.ToString();
        foreach (var block in out_.Split("##### "))
            foreach (var s in secrets) Assert.False(block.Contains(s), $"{s} is said by: {block[..Math.Min(block.Length, 60)]} ... {(block.IndexOf(s, StringComparison.Ordinal) is > 0 and var i ? block[Math.Max(0, i - 150)..Math.Min(block.Length, i + 30)] : "")}");
        foreach (var f in Directory.EnumerateFiles(sb.Ws, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(sb.Ws, f).Replace('\\', '/');
            if (rel.StartsWith("staging/settings-set/", StringComparison.Ordinal) && !rel.EndsWith("CHANGES.md", StringComparison.Ordinal) || rel == "state/live/dump-20270101.json") continue;
            var bytes = File.ReadAllBytes(f);
            if (bytes is [0x1F, 0x8B, ..]) { using var z = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress); using var m = new MemoryStream(); z.CopyTo(m); bytes = m.ToArray(); }
            var text = Encoding.UTF8.GetString(bytes);
            foreach (var s in secrets) Assert.False(text.Contains(s), $"{s} is kept in {rel}");
        }
        // and nowhere outside did a mask get into a file
        foreach (var f in Directory.EnumerateFiles(At("mods"), "*", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(At("profiles"), "*", SearchOption.AllDirectories)).Concat(Directory.EnumerateFiles(Path.Combine(sb.Ws, "staging"), "*", SearchOption.AllDirectories).Where(f => !f.EndsWith("CHANGES.md", StringComparison.Ordinal))))
            Assert.False(File.ReadAllText(f).Contains(Secrets.Mask), f);
    }
}
