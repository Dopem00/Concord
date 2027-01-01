using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Concord.Core.SkyrimNet;

namespace Concord.Core.Extract;

/// <summary>The one rule for passwords and keys: what counts as one, and what is shown in its place. The settings page, the
/// command line, the AI tools, the extraction, diffs and reports all ask here. It goes by the name of a setting and by the
/// shape of a value, so it can miss one: nothing may promise more than that.</summary>
public static partial class Secrets
{
    /// <summary>What stands in the place of a hidden value. It is never written into a file: see <see cref="NoMask"/>.</summary>
    public const string Mask = "<secret>";

    public const string MaskWish = "\"<secret>\" is only what Concord shows in place of a password or a key. It is not the value itself, so Concord does not write it.";

    private const RegexOptions O = RegexOptions.CultureInvariant;
    private const RegexOptions Ci = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    // the word for a password in other languages
    private const string Abroad = "kennwort|contrase(n|ñ|ny)a|парол|密码|密碼|密钥|パスワード|비밀번호|(^|[^a-z])s?(senha|has[lł]o|[sş]ifre|parola(?!_?chiave))";

    // a name without one of these is looked at no further: a list has hundreds of thousands of settings
    [GeneratedRegex("key|pass|pwd|token|secret|cred|bearer|auth|webhook|cookie|session|pin$|pat$|pw|psw|mdp|clave|senha|has[lł]o|[sş][iİı]fre|parola|" + Abroad, Ci)]
    internal static partial Regex MaybePattern { get; }

    // one of these stands in every plain name the pattern says yes to. Nearly every name is done with after this look
    private static readonly SearchValues<string> Beginnings = SearchValues.Create(
        ["key", "pass", "pw", "token", "secret", "cred", "bearer", "auth", "webhook", "cookie", "session", "pin", "pat", "psw", "mdp", "clave", "senha", "haslo", "sifre", "parola", "kennwort", "contrase"], StringComparison.OrdinalIgnoreCase);

    internal static bool Maybe(string s) => (!Ascii.IsValid(s) || s.AsSpan().ContainsAny(Beginnings)) && MaybePattern.IsMatch(s);

    // all below ask for the words of a name: sApiKey, "API key" and api-key are all "api_key" here
    private const string Providers = "open_?ai|eleven_?labs|open_?router|deep_?gram|deep_?seek|gemini|google|anthropic|claude|azure|groq|mistral|cartesia|nexus(_?mods)?|hugging_?face|cohere|replicate|xai|x_ai|inworld|play_?ht|fish_?audio";
    // what such a service does. "TTSKey" is as often the hotkey for it
    private const string Talk = "tts|stt|llm";
    private const string Places = "user|login|db|smtp|ftp|wifi|proxy|account|admin|server";
    [GeneratedRegex(@"passw(or)?d|passwrd|passphrase|passcode|passkey|passwort|mot_de_passe|" + Abroad + @"|pwd(_|\d|$)|^((s|str)_)?clave\d*$|^((s|str)_)?pass_(for_)?(" + Places + @")$|(^|_)(my|" + Places + @")_?pass\d*$", O)]
    private static partial Regex Pass { get; }
    // short ones, and "pass" is also one pass of a shader: "pass = 0.5", "pass1 = blur", "blur.pass = first"
    [GeneratedRegex(@"^((s|str)_?)?pass\d*$|^((s|str|my|" + Places + @")_)?(pw|psw|mdp)\d*$", O)]
    private static partial Regex ShortPass { get; }
    [GeneratedRegex("(^|_)(shaders?|blur|bloom|render(er|ing)?|shadows?|depth|technique|ssao|ssr|taa|dof|lens|sharpen(ing)?|denoise|tone_?map(ping)?|composite|post_?process(ing)?)(_|$)", O)]
    private static partial Regex Render { get; }
    [GeneratedRegex(@"^(main|final|(pre|post)[ _-]?(pass|process)|blur[ _-]?[xyhv]?|bloom|shadows?|depth|colou?r|opaque|transparent|deferred|forward|lighting|composite|combine|(down|up)sample|horizontal|vertical|sharpen|denoise|present)([ _-]?\d)?$", Ci)]
    private static partial Regex RenderWord { get; }
    [GeneratedRegex(@"(passw(or)?ds?|passphrase|passcode|passwort|pwd|pass)_?\d*$", O)]
    private static partial Regex PassEnd { get; }
    [GeneratedRegex(@"(api|(?<!quick_?)access|auth|private|client|secret|encryption|signing|master|licen[cs]e|serial|subscription|service|provider|" + Providers + "|" + Talk + @")_?keys?(_|\d|$)", O)]
    private static partial Regex KeyName { get; }
    // never a hotkey, however short its value
    [GeneratedRegex(@"(api|auth|private|client|encryption|signing|licen[cs]e|subscription|" + Providers + @")_?keys?_?\d*$", O)]
    private static partial Regex Sure { get; }
    [GeneratedRegex(@"(^|_)credentials?(_|\d|$)|(^|_)authorization(_|$)|(client|app|shared|api|webhook)_?secrets?(_|\d|$)|(auth|access|api|bearer|bot|refresh|session|discord|twitch)_?tokens?(_|\d|$)|webhook", O)]
    private static partial Regex Named { get; }
    // alone it is one, beside another word ("reward token") the value decides
    [GeneratedRegex(@"^((s|str|my|x)_)?(token|secret|bearer|auth)(_?\d+)?(_(base64|b64|value))?$", O)]
    private static partial Regex Alone { get; }
    [GeneratedRegex(@"(token|secret)(_?\d+)?(_(base64|b64|value))?$", O)]
    private static partial Regex Ends { get; }
    // the last word of a name, with one word behind it: "sTwitchOAuth", "cred", "user_token"
    [GeneratedRegex(@"(^|_)o_?auth\d*$|^((s|str|my|user|login)_)?creds?\d*$|(^|_)(id|user|login)_tokens?\d*$", O)]
    private static partial Regex Last { get; }
    // a key only when its value looks like one: cookies are baked in Skyrim too
    [GeneratedRegex(@"^((s|str|my)_)?(session_?(id|key|cookie)|cookies?|((github|gitlab)_)?pat)\d*$", O)]
    private static partial Regex Decides { get; }
    // one of these with nothing but digits: a code from five digits on, below it a count
    [GeneratedRegex(@"(client|app|shared|api|webhook)_?secret_?\d*$|(auth|access|api|bearer|bot|refresh|session|discord|twitch)_?token_?\d*$|(^|_)(id|user|login)_token_?\d*$", O)]
    private static partial Regex Code { get; }
    [GeneratedRegex("^(s_)?(keys|secrets|tokens)$", O)]
    private static partial Regex Shelf { get; }
    [GeneratedRegex("^(s_)?(" + Providers + "|" + Talk + "|discord|twitch)$", O)]
    private static partial Regex Shop { get; }
    // "providers[0].key": a key, or the short name of the provider
    [GeneratedRegex("^(providers?|services?|voices?|endpoints?)$", O)]
    private static partial Regex Listed { get; }
    [GeneratedRegex("^[A-Za-z_ ]+$", O)]
    private static partial Regex PlainWord { get; }
    [GeneratedRegex("^((s|str|my)_)?pin$", O)]
    private static partial Regex Pin { get; }
    // about a password or counted in tokens, and none itself
    [GeneratedRegex(@"(^|_)(prompt|hint|label|title|length|len|count|gold|chance|timeout|sound|colou?r|font|icon|mesh|model|env|max|min|limit)\d*$|_(door|quest)(_|$)|" +
        "(^|_)(max|min|limit|count|per|budget|context|usage|num|total|eos|bos|pad|stop|unk)_(.*_)?tokens?$|tokens?_(per|limit|count|budget|usage)(_|$)", O)]
    private static partial Regex Aside { get; }
    // who holds a key, what it is called: "sMasterKeyHolder", "sWebhookName"
    [GeneratedRegex(@"(key|token|secret|webhook)s?_(\w+_)?(name|holder)\d*$", O)]
    private static partial Regex AboutKey { get; }

    // the same words however their capitals and hyphens are set ("PassWord", "PASSword", "APIkey", "OpenAIkey"). "ByPassCode" and "compass_code"
    // are other words, "LobbyPassWord" is none of them: what stands in front must be a word of its own, so the "_" stay in the name
    private const string PassFlat = "(?<!(^|_)(by|com|tres|over|under|sur|encom)_?)p_?a_?s_?s_?(w_?o_?r_?[dt]|w_?d|p_?h_?r_?a_?s_?e|c_?o_?d_?e)", PassAbroad = "|kenn_?wort|mot_?de_?passe";
    [GeneratedRegex(PassFlat + PassAbroad, O)]
    private static partial Regex FlatPass { get; }
    [GeneratedRegex("(" + PassFlat + PassAbroad + @")(_?s)?_?\d*$", O)]
    private static partial Regex FlatPassEnd { get; }
    // a keyword, a keyhole, a keyboard: words of their own ("sAccessKeyword = VendorItemArmor")
    [GeneratedRegex(@"((?<!quick)access|api|auth|private|client|secret)key(?!s?(word|hole|board|bind|stone))s?|(access|auth|api|jwt)token|clientsecret|webhook|" +
        @"(openai|elevenlabs|openrouter|deepgram|deepseek|gemini|anthropic|claude|groq|mistral|cartesia|nexus|huggingface|cohere|replicate|inworld|playht|fishaudio)keys?\d*$", O)]
    private static partial Regex FlatKey { get; }
    [GeneratedRegex(@"(api|auth|private|client|openai|elevenlabs|openrouter|deepgram|deepseek|gemini|anthropic|groq|mistral|cartesia)keys?\d*$|(access|auth|api)tokens?\d*$", O)]
    private static partial Regex FlatSure { get; }

    // a hotkey: its name ends like a key, and behind it stands a key code or the name of a key
    [GeneratedRegex(@"(keys?|key_?codes?|key_?bind(ing)?s?|button)_?\d*$", O)]
    private static partial Regex HotName { get; }
    private const string OneKey = @"(0x[0-9a-f]{1,4}|[a-z0-9]|f\d{1,2}|((l|r|left|right)[ _-]?)?(shift|ctrl|control|alt|win|windows)|(num|numpad|mouse|joy|button)[ _]?\w{1,8}|(left|right|middle)[ _]?mouse([ _]?button)?|(dik|vk)_\w{1,12}|" +
        "none|unbound|space|enter|return|tab|esc|escape|backspace|insert|delete|home|end|pg ?up|pg ?dn|page ?up|page ?down|up|down|left|right|caps ?lock|comma|period|semicolon|apostrophe|quote|grave|tilde|minus|equals|plus|slash|backslash|(left|right)[ _]?bracket|print ?screen|pause|break|scroll ?lock)";
    [GeneratedRegex(@"^(-?\d{1,4}|" + OneKey + @"(\s*[+&,-]\s*" + OneKey + ")*)$", Ci)]
    private static partial Regex HotValue { get; }
    // a key of the keyboard whatever the setting is called ("client_keys = Ctrl+1"): nobody's password or key looks like this
    [GeneratedRegex(@"^(f([1-9]|1\d|2[0-4])|num(pad)?[ _-]?(\d|plus|minus|add|subtract|multiply|divide|decimal|enter|star|slash|period|dot|lock|del)|mouse[ _-]?\d|(dik|vk)_\w{1,12}|" +
        @"(((l|r|left|right)[ _-]?)?(shift|ctrl|control|alt|win|windows)\s*[+&-]\s*)+" + OneKey + ")$", Ci)]
    private static partial Regex SureHot { get; }

    // a switch or nothing, whatever the name says
    [GeneratedRegex("^(true|false|on|off|yes|no|null|nil|undefined|~|none)$", Ci)]
    private static partial Regex Nothing { get; }
    // a number with its unit, a remark: nothing either, but not under a name that can only be a password ("12 monkeys")
    [GeneratedRegex(@"^(none\s.*|-?\d+([.,]\d+)?\s+[a-z%]{1,10})$", Ci)]
    private static partial Regex Remark { get; }
    // a form, a plugin or a file of the game
    [GeneratedRegex(@"\.(es[pml]|nif|dds|hkx|wav|xwm|fuz|swf|ini|json|toml|ya?ml|txt|psc|pex)(\W|$)|^0x[0-9a-f]{1,8}$|^<\w+>$", Ci)]
    private static partial Regex Thing { get; }

    // words, a colon, and words again: "Requires authorization: speak to the Jarl"
    [GeneratedRegex(@"^(?!.*(pass|pwd|key))[\p{L} ,'’]+:(\s+[\p{L}'’]+[,.!?]?){2,}$", Ci)]
    private static partial Regex Speech { get; }

    // one unbroken piece of letters and digits
    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Za-z0-9]{16,}(?![A-Za-z0-9])|^[A-Za-z0-9\-+/=]{24,}$", O)]
    private static partial Regex TokenLike { get; }
    [GeneratedRegex("^[A-Za-z0-9]{32,}$", O)]
    private static partial Regex LongMix { get; }
    // words with a number behind them, the name of a form or a preset: "OrcMaleWarriorPreset02"
    [GeneratedRegex(@"^[A-Za-z]?[a-z]{2,}([A-Z][a-z]+)+\d{0,4}$", O)]
    private static partial Regex Spoken { get; }
    [GeneratedRegex(@"hash|md5|sha(_?\d+)?(_|$)|crc|guid|uuid|checksum|fingerprint|commit|digest|signature", O)]
    private static partial Regex Sum { get; }

    private static bool Mixed(string s) => s.Any(char.IsAsciiDigit) && s.Any(char.IsAsciiLetter);

    /// <summary>"sOpenAIKey2" -> "s_open_ai_key2".</summary>
    private static string Words(string s)
    {
        var b = new StringBuilder(s.Length + 8);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            // the Turkish capital I keeps its dot in every other language's small letters
            if (c is 'İ' or 'ı') c = char.IsUpper(c) ? 'I' : 'i';
            if (!char.IsLetterOrDigit(c)) { if (b.Length > 0 && b[^1] != '_') b.Append('_'); continue; }
            if (char.IsUpper(c) && b.Length > 0 && b[^1] != '_' && (!char.IsUpper(s[i - 1]) || i + 1 < s.Length && char.IsLower(s[i + 1]))) b.Append('_');
            b.Append(char.ToLowerInvariant(c));
        }
        return b.ToString().TrimEnd('_');
    }

    /// <summary>Is this the mask, or a text with the mask in it?</summary>
    public static bool IsMask(string? value) => value != null && value.Contains(Mask, StringComparison.OrdinalIgnoreCase);

    /// <summary>Asked by everything that writes a value into a file: the mask is no value.</summary>
    public static string NoMask(string value) => IsMask(value) ? throw new InvalidOperationException(MaskWish) : value;

    /// <summary>Said about a whole copy of a file: the game needs the copy as it is, other people do not.</summary>
    public const string DoNotShare = "This file also holds a password or a key. Do not give it to others.";

    /// <summary>The note of a setting, for showing. That of a password is left out: people keep the old one in the comment.</summary>
    public static string? Note(string key, string? value, string? help) => help == null || Is(key, string.IsNullOrEmpty(value) ? null : value) ? null : Hide(help);

    /// <summary>Why Concord does not write this value under this name, or null. now = what stands there.</summary>
    public static string? WhyNot(string key, string value, string? now = null) =>
        IsMask(value) ? MaskWish
        : Is(key, value) || !string.IsNullOrEmpty(now) && Is(key, now) ? $"'{key}' is a password or a key. Concord does not write it: change it in the mod's own menu or by hand."
        : null;

    /// <summary>A password or a key: by its name, by the shape of its value, or because it is hidden already.
    /// Hotkeys, switches and small numbers ("max_tokens: 4096") are none. Value null = only the name is known.</summary>
    public static bool Is(string key, string? value) => Is(key, value, true);

    // mix = a long run of letters and digits counts under every name. Not in running text: there it is a checksum as often as a key
    private static bool Is(string key, string? value, bool mix)
    {
        if (IsMask(value)) return true;
        var v = value?.Trim().Trim('"', '\'').Trim();
        if (v is "") v = null;
        if (v != null && SecretShape.Has(v)) return true;
        // a text with a password in it: "Server=x,User=me,Password=y", "login --password y"
        if (mix && v is { Length: >= 8 } && v.AsSpan().IndexOfAny("=:-<") >= 0 && Maybe(v) && !Speech.IsMatch(v) && Hide(v) != v) return true;
        // the id of a setting: "config:SKSE/Plugins/PasswordDoors.ini#Main.sName", "mcm:Menu|Page|Label#0"
        if (key.LastIndexOf('#') is > 0 and var hash) key = key[(hash + 1)..].All(char.IsDigit) ? key[..hash] : key[(hash + 1)..];
        if (key.LastIndexOf('|') is >= 0 and var bar && bar < key.Length - 1) key = key[(bar + 1)..];
        if (mix && v is { Length: >= 32 } && LongMix.IsMatch(v) && Mixed(v) && !Sum.IsMatch(Words(key))) return true;
        if (!Maybe(key) || v != null && Nothing.IsMatch(v)) return false;

        var cut = key.Split(['.', '/', '\\', ':', '[', ']'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(p => !p.All(char.IsDigit)).ToList();
        // "sName:Section" of an MCM Helper menu has the section behind, "Section.sName" in front
        var colon = key.IndexOf(':');
        var last = colon > 0 && !key[..colon].Contains('.') ? key[..colon] : cut.LastOrDefault() ?? "";
        var leaf = Words(last);
        var parts = cut.Select(Words).Where(p => p.Length > 0).ToList();
        if (leaf.Length == 0 || parts.Count == 0) return false;

        var flat = leaf.Replace("_", "");
        var (pass, passEnd) = (parts.Any(p => Pass.IsMatch(p) || FlatPass.IsMatch(p)), PassEnd.IsMatch(leaf) || FlatPassEnd.IsMatch(leaf));
        if (!passEnd && Aside.IsMatch(leaf)) return false;
        if (!pass && parts.Any(ShortPass.IsMatch))
        {
            // only "pass" is one pass of a shader, "pw" never is. And "[Shadow Realm]" can hold a real one
            if (v != null && parts.Any(p => ShortPass.IsMatch(p) && p.Contains("pass", StringComparison.Ordinal)) && (Small(v) || RenderWord.IsMatch(v) || parts.Any(Render.IsMatch) && !Chosen(v))) return false;
            pass = true;
        }
        if (!pass && AboutKey.IsMatch(leaf)) return false;
        // "openai.key": what the key is for stands above it
        var above = leaf is "key" or "keys" && parts.Count > 1 ? parts[^2] : null;
        var sure = Sure.IsMatch(leaf) || FlatSure.IsMatch(flat) || above != null && Sure.IsMatch(above + "_" + leaf);
        // "[Keys] TTS = V": under such a heading every name is one of a key. A number goes on: "pin = 1234" is none there either
        var hotName = HotName.IsMatch(leaf) || v != null && parts.Any(p => p.EndsWith("keys", StringComparison.Ordinal)) && !v.All(char.IsAsciiDigit);
        if (v != null && !pass && hotName && (sure ? SureHot : HotValue).IsMatch(v)) return false;
        if (v != null && !passEnd && !sure && !Named.IsMatch(leaf) && Remark.IsMatch(v)) return false;
        var keyName = sure || parts.Any(p => KeyName.IsMatch(p) || FlatKey.IsMatch(p.Replace("_", ""))) || above != null && Shop.IsMatch(above);
        // bPassword, iPassword, fPassword: a switch or a number by its name
        var plain = last.Length > 1 && last[0] is 'b' or 'i' or 'f' && char.IsUpper(last[1]);
        if (v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            var digits = v.Count(char.IsDigit);   // a password can be all digits
            var code = Code.IsMatch(leaf);
            return digits > (pass ? plain && !passEnd ? int.MaxValue : passEnd ? 1 : 3 : sure && !plain ? 1 : keyName || code ? 4 : Pin.IsMatch(leaf) ? 3 : 9) && (pass || keyName || code || Pin.IsMatch(leaf) || Alone.IsMatch(leaf));
        }
        if (!pass && !keyName && v != null && Thing.IsMatch(v)) return false;
        if (pass || keyName || parts.Any(Named.IsMatch) || Alone.IsMatch(leaf) || parts.Any(Shelf.IsMatch) && Shop.IsMatch(leaf)) return v != null || !plain;
        var oneWord = v == null || !v.Contains(' ');
        if (oneWord && Last.IsMatch(leaf)) return v != null || !plain;
        if (v == null) return false;
        // everything on a shelf of this name, numbers, switches, files and hotkeys apart. "[Tokens]" can hold the things of a game
        if (leaf != "secrets" && parts.Contains("secrets") && !HotValue.IsMatch(v)) return true;
        if (leaf != "tokens" && parts.Contains("tokens") && oneWord && v.Length >= 8 && v.Any(c => c == '-' || char.IsAsciiDigit(c)) && !Spoken.IsMatch(v)) return true;
        if (above != null && Listed.IsMatch(above) && !PlainWord.IsMatch(v)) return true;
        var ends = Ends.IsMatch(leaf);
        return (ends || Decides.IsMatch(leaf) || leaf.EndsWith("key", StringComparison.Ordinal)) && TokenLike.Matches(v).Any(m => Mixed(m.Value) && !Spoken.IsMatch(m.Value)) ||
               ends && v.Length >= 8 && oneWord && Mixed(v) && !Spoken.IsMatch(v);
    }

    /// <summary>Letters with a digit or a sign between them: somebody chose this, it is no word of a shader.</summary>
    private static bool Chosen(string v) => v.Any(char.IsLetter) && v.Any(c => char.IsDigit(c) || c is '-' or '!' or '@');

    /// <summary>A number below 100, or one with a point: the strength of a shader's pass. "0012" is a code.</summary>
    private static bool Small(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && Math.Abs(n) < 100 && (v.Contains('.') || v.Count(char.IsDigit) <= 2);

    // "name = value", "name: value", "name": "value", "name:Section = value", "names[0] = value", anywhere in a line. A name has
    // twelve words at most and ends with its sentence: "... is a password. Concord does not write it: change it by hand" gives none
    [GeneratedRegex(@"(?<!\w)(?<q>[""'])?(?<name>[\p{L}_][\w.\-]{0,80}((?<!\.) {1,3}[\w.\-]{1,80}){0,11}?(\[\d{1,4}\])?(:\w{1,40})?)(?(q)\k<q>)[ \t]*(=|:(?=[ \t""'\[{|>]|$))[ \t]*", O)]
    private static partial Regex Pair { get; }
    // a heading, no setting: "secret: the door behind the altar", "PASS: every check", "Passwords and keys: hidden"
    [GeneratedRegex(@"^((secret|token|auth|bearer)s?[ \t]*:[ \t]+(the|an?|every|all|no|not|this|that|only|each)[ \t]+\p{L}|pass[ \t]*:[ \t]+(every|all|no|each)[ \t]+\p{L}|[\p{L} ]{1,60} and [\p{L} ]{1,60}:[ \t]+(hidden|not shown|missing)[ \t]*[.;,]?[ \t\r]*$)", Ci)]
    private static partial Regex Heading { get; }
    private static readonly char[] Stops = [',', '}', ']', '&', ';', '#'];

    // the name in one place and the value in another: {"name": "sPassword", "value": "x"}, <add key="Password" value="x"/>, <Password>x</Password>,
    // password:x1 and --password x
    private static readonly Regex[] Apart = [Apart1, Apart2, Apart3, Apart4, Apart5];
    [GeneratedRegex(@"""(name|key|id|label|setting|option|state)""\s*:\s*""(?<name>[^""\\]{1,200})""[^{}]{0,300}?""(value|default|old|new|from|to|before|after|text)""\s*:\s*""(?<value>(\\.|[^""\\])+)""", Ci)]
    private static partial Regex Apart1 { get; }
    [GeneratedRegex(@"\b(name|key|id)\s*=\s*""(?<name>[^""]{1,200})""[^<>]{0,300}?\b(value|default)\s*=\s*""(?<value>[^""]+)""", Ci)]
    private static partial Regex Apart2 { get; }
    [GeneratedRegex(@"<(?<name>[A-Za-z_][\w.\-]{0,80})(\s[^<>]*)?>(?<value>[^<>]+)</", O)]
    private static partial Regex Apart3 { get; }
    [GeneratedRegex(@"(?<![\w.#])(?<name>password|passwd|pwd|api_?key|token):(?<value>(?=\S*\d)[^\s,;""'}\]]{4,})", O)]
    private static partial Regex Apart4 { get; }
    [GeneratedRegex(@"(?<!\w)--?(?<name>password|passwd|pwd|api-?key|token|secret)\s+(?<value>[^\s\-]\S*)", O)]
    private static partial Regex Apart5 { get; }
    [GeneratedRegex("-----(?<at>BEGIN|END) [A-Z ]*PRIVATE KEY", O)]
    private static partial Regex Pem { get; }

    /// <summary>A text with its passwords and keys covered, line by line: for every place that shows lines of a file or a log.
    /// known = values the file's own parser found to be secrets (<see cref="ConfigExtractor.SecretsIn"/>).</summary>
    public static string Hide(string text, IReadOnlyCollection<string>? known = null)
    {
        if (!text.Contains('\n')) return Line(text, known);
        var lines = text.Split('\n');
        var inKey = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var mark = Pem.Match(lines[i]);
            var end = mark.Success && mark.Groups["at"].Value == "END";
            lines[i] = inKey && !end && lines[i].Trim().Length > 0 ? Mask + (lines[i].EndsWith('\r') ? "\r" : "") : Line(lines[i], known);
            inKey = mark.Success ? !end : inKey;
        }
        return string.Join('\n', lines);
    }

    /// <summary>Only what has the shape of a key, whatever stands before it: for a text that must stay JSON.</summary>
    public static string HideShapes(string text) => string.Join('\n', text.Split('\n').Select(l => Parted(SecretShape.Cover(l, Mask))));

    private static string Parted(string line)
    {
        if (line.Length is < 8 or > 200_000 || !Maybe(line)) return line;
        foreach (var r in Apart)
            line = r.Replace(line, m => m.Groups["value"] is var g && !IsMask(g.Value) && Is(m.Groups["name"].Value, g.Value, false)
                ? m.Value[..(g.Index - m.Index)] + Mask + m.Value[(g.Index - m.Index + g.Length)..] : m.Value);
        return line;
    }

    private static string Line(string line, IReadOnlyCollection<string>? known)
    {
        if (line.Length == 0) return line;
        foreach (var k in known ?? [])
            // a password can be a common word: that one is covered only where it stands alone or behind its name
            if (k.Length >= 8 || k.Length >= 4 && k.Any(char.IsDigit)) line = line.Replace(k, Mask, StringComparison.Ordinal);
            else if (line.Trim().TrimStart('-', ' ').TrimEnd(',').Trim('"', '\'') == k) return Mask;
        line = SecretShape.Cover(line, Mask);
        if (!Maybe(line)) return line;
        line = Parted(line);
        for (var m = Pair.Match(line); m.Success; m = Pair.Match(line, m.Index + m.Length))
        {
            var at = m.Index + m.Length;
            // the start of a value tells enough: a line can be megabytes long
            var first = ValueAt(line.Substring(at, Math.Min(500, line.Length - at)), 0).Value;
            if (first.Length == 0 || IsMask(first) && !first.Contains(Arrow, StringComparison.Ordinal) || !Holds(m.Groups["name"].Value, first) || Heading.IsMatch(line.AsSpan(m.Index, Math.Min(200, line.Length - m.Index)))) continue;
            var (value, end, quote) = ValueAt(line, at);
            // the quotes stay, so that JSON stays JSON
            if (quote.Length == 0 && value[0] is '[' or '{' && m.Groups["q"].Success) quote = "\"";
            line = line[..at] + quote + Mask + quote + line[end..];
        }
        return line;
    }

    private const string Arrow = " -> ";

    /// <summary>Does a password or a key stand behind this name in a line of text? "Use password: 0 -> 1" says two values, the old and the new
    /// one, and each is judged by itself. In "Password Doors: Volume: 80 -> 90" the first name is a mod: its setting gets its own turn.</summary>
    private static bool Holds(string name, string value)
    {
        if (value.IndexOf(Arrow, StringComparison.Ordinal) is not (>= 0 and var arrow)) return Is(name, value, false);
        var words = Words(name);
        var tells = PassEnd.IsMatch(words) || FlatPassEnd.IsMatch(words) || Ends.IsMatch(words) || HotName.IsMatch(words);
        if (!tells && Pair.Match(value) is { Success: true } inner && inner.Index < arrow) return false;
        return value.Split(Arrow).Select(v => v.Trim()).Any(v => v.Length > 0 && !IsMask(v) && v is not ("(not set)" or "(not in the file)") && Is(name, v, false));
    }

    /// <summary>A command line with its passwords and keys covered: "--set sPassword=x", "sPassword x" and "sPassword --value x".</summary>
    public static string HideArgs(IReadOnlyList<string> args) => string.Join(" ", HiddenArgs(args));

    public static IEnumerable<string> HiddenArgs(IReadOnlyList<string> args) =>
        args.Select((a, i) => i > 0 && !a.StartsWith("--", StringComparison.Ordinal) &&
            (Is(args[i - 1], a, false) || args[i - 1] is "--value" or "--set" or "--now" && args.Take(i - 1).Any(n => Is(n, a))) ? Mask
            : Hide(a) is var shown && shown != a ? shown : i > 0 && !a.StartsWith("--", StringComparison.Ordinal) && Is("", a) ? Mask : a);

    /// <summary>A command line for a file that stays or goes to somebody else (the report of a fault, a kept answer): what was typed
    /// as a value is left out under every name. Only the label of a menu's field can say that it takes a password.</summary>
    public static string ReportArgs(IReadOnlyList<string> args) => string.Join(" ", HiddenArgs(args).Select((shown, i) =>
        IsTyped(args, i) ? Mask : args[i].StartsWith("--value=", StringComparison.Ordinal) ? "--value=" + Mask : TypedPair(args, i) is > 0 and var eq ? args[i][..(eq + 1)] + Mask : shown));

    /// <summary>The values somebody typed in a command line, for <see cref="HideTyped"/> over the text of a fault.</summary>
    public static List<string> Typed(IReadOnlyList<string> args) => [.. args.Select((a, i) =>
        IsTyped(args, i) ? a : a.StartsWith("--value=", StringComparison.Ordinal) ? a["--value=".Length..] : TypedPair(args, i) is > 0 and var eq ? a[(eq + 1)..] : "").Where(v => v.Trim().Length > 0)];

    private static bool IsTyped(IReadOnlyList<string> args, int i)
    {
        static bool Option(string a) => a.StartsWith("--", StringComparison.Ordinal);
        if (i == 0 || Option(args[i])) return false;
        if (args[i - 1] is "--value" or "--now") return true;
        // "settings set NAME VALUE", wherever the options stand: the first word behind "set" is the name
        if (args[0] != "settings" || Option(args[i - 1]) && args[i - 1] is not ("--json" or "--apply" or "--yes" or "--dry-run")) return false;
        var set = args.Take(i).ToList().IndexOf("set");
        return set > 0 && args.Skip(set + 1).Take(i - set - 1).Any(a => !Option(a));
    }

    /// <summary>The text of a fault, for a report that goes to somebody else: what was typed as a value is covered wherever it stands. A
    /// short word only where it stands by itself ("no such thing: 'rosebud'"), or half the report would go with it.</summary>
    public static string HideTyped(string text, IReadOnlyCollection<string> typed)
    {
        var words = typed.Select(t => t.Trim()).Where(t => t.Length >= 3).Distinct().OrderByDescending(t => t.Length)
            .Select(t => (char.IsLetterOrDigit(t[0]) ? @"(?<!\w)" : "") + Regex.Escape(t) + (char.IsLetterOrDigit(t[^1]) ? @"(?!\w)" : "")).ToList();
        return Hide(words.Count == 0 ? text : Regex.Replace(text, string.Join('|', words), Mask, O), typed);
    }

    /// <summary>Where the "=" of a typed KEY=VALUE stands, or -1.</summary>
    private static int TypedPair(IReadOnlyList<string> args, int i) => i > 0 && args[i - 1] == "--set" || i > 1 && args[0] == "patch-test" && !args[i].StartsWith("--", StringComparison.Ordinal) ? args[i].IndexOf('=') : -1;

    /// <summary>The value that starts here, and where it ends. Without quotes the rest of the line goes with it: a password can
    /// hold any sign.</summary>
    private static (string Value, int End, string Quote) ValueAt(string line, int at)
    {
        var last = line.Length - (line.EndsWith('\r') ? 1 : 0);
        if (at >= last) return ("", last, "");
        if (line[at] is '"' or '\'')
        {
            var close = at + 1;
            while (close < last && line[close] != line[at]) close += line[close] == '\\' && line[at] == '"' ? 2 : 1;
            // a quote with more text behind it does not close the value
            var closes = close < last && line[(close + 1)..last].TrimStart() is var rest && (rest.Length == 0 || Stops.Contains(rest[0]));
            return (line[(at + 1)..(closes ? close : last)].Trim(), closes ? close + 1 : last, line[at].ToString());
        }
        var all = line[at..last].Trim();
        // the opening of a list or a block: what is in it stands in the next lines
        if (all is "[" or "{" or "[]" or "{}" or "|" or ">" or "|-" or ">-" or "|+" or ">+" or "null" or "~") return ("", last, "");
        if (all[0] is '[' or '{') return Closing(line, at, last) is { } shut ? (line[at..shut], shut, "") : (all, last, "");
        var stop = line.IndexOfAny(Stops, at);
        var first = (stop < 0 || stop >= last ? line[at..last] : line[at..stop]).Trim();
        return (first.Length == 0 ? all : first, last, "");
    }

    /// <summary>The end of a list or a block that opens here, or null when it goes on in the next line.</summary>
    private static int? Closing(string line, int at, int last)
    {
        var (deep, quoted) = (0, false);
        for (var i = at; i < last; i++)
        {
            var c = line[i];
            if (quoted) { if (c == '\\') i++; else if (c == '"') quoted = false; }
            else if (c == '"') quoted = true;
            else if (c is '[' or '{') deep++;
            else if (c is ']' or '}' && --deep == 0) return i + 1;
        }
        return null;
    }
}
