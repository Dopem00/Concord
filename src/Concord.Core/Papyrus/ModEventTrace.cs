using Concord.Core.Formats;

namespace Concord.Core.Papyrus;

/// <summary>One place a mod event is sent: Script's State.InFunction, How = "SendModEvent" or "ModEvent.Create" (a
/// custom event whose values are pushed), Values = what the listener's handler receives, as "param = value" (the
/// handler's own parameter names where it has them).</summary>
public sealed record ModEventSender(string Script, string? State, string InFunction, string How, List<string> Values);

/// <summary>A mod event a script listens for: Handler = the event the register names, Params = its parameters, Senders =
/// every sending call in the list's scripts; Note = why the senders are missing or incomplete (null when none is).</summary>
public sealed record ModEventTraceRow(string Event, string? Handler, List<string> Params, List<ModEventSender> Senders, string? Note);

/// <summary>Finding 2 (21 Oct field report): what a listener's strArg / numArg (or a custom event's pushed values) mean,
/// read from the senders' calls in the compiled scripts. Code finds what a literal event name sends; an event a DLL or a
/// computed name sends is named as not traceable here.</summary>
public static class ModEventTrace
{
    /// <param name="sendersByEvent">event -> scripts that send it (from deps' scripts.jsonl); null when deps has not run:
    /// then only the listener's own sends are read.</param>
    public static List<ModEventTraceRow> Trace(PexScript listener, Func<string, PexScript?> get,
        IReadOnlyDictionary<string, List<string>>? sendersByEvent)
    {
        var rows = new List<ModEventTraceRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reg in listener.Calls.Where(c => c.Function.Equals("RegisterForModEvent", StringComparison.OrdinalIgnoreCase)))
        {
            if (reg.Args.Count == 0 || reg.Args[0].AsString is not { } ev || !seen.Add(ev)) continue;
            var handler = reg.Args.Count > 1 ? reg.Args[1].AsString : null;
            var pars = handler == null ? [] : listener.Functions
                .FirstOrDefault(f => f.Name.Equals(handler, StringComparison.OrdinalIgnoreCase))?.Params.Select(p => p.Name).ToList() ?? [];
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { listener.Name };
            if (sendersByEvent?.GetValueOrDefault(ev) is { } list) names.UnionWith(list);
            var senders = new List<ModEventSender>();
            foreach (var n in names)
                if ((n.Equals(listener.Name, StringComparison.OrdinalIgnoreCase) ? listener : get(n)) is { } s)
                    senders.AddRange(Sends(s, ev, pars));
            string? note = null;
            if (senders.Count == 0)
                note = "no script in this list sends it by a literal name: an SKSE plugin (DLL) or a computed event name may - " +
                       "its arguments are not traceable from the scripts" + (sendersByEvent == null ? " (deps has not run: only this script was read)" : "");
            else if (sendersByEvent == null) note = "deps has not run: only this script's own sends were read";
            rows.Add(new ModEventTraceRow(ev, handler, pars, senders, note));
        }
        return rows;
    }

    /// <summary>The calls in one script that send the event, with what the handler receives.</summary>
    public static IEnumerable<ModEventSender> Sends(PexScript s, string ev, List<string> pars)
    {
        string P(int i, string fallback) => i < pars.Count ? pars[i] : fallback;
        for (var i = 0; i < s.Calls.Count; i++)
        {
            var c = s.Calls[i];
            if (c.Args.Count == 0 || !string.Equals(c.Args[0].AsString, ev, StringComparison.Ordinal)) continue;
            if (c.Function.Equals("SendModEvent", StringComparison.OrdinalIgnoreCase))
            {
                // SendModEvent(eventName, strArg = "", numArg = 0.0): the handler gets (eventName, strArg, numArg, sender)
                yield return new ModEventSender(s.Name, c.State, c.InFunction, "SendModEvent",
                [
                    $"{P(1, "strArg")} = {(c.Args.Count > 1 ? Show(c, 1) : "\"\" (default)")}",
                    $"{P(2, "numArg")} = {(c.Args.Count > 2 ? Show(c, 2) : "0.0 (default)")}",
                ]);
            }
            else if (c.Function.Equals("Create", StringComparison.OrdinalIgnoreCase) && string.Equals(c.Class, "ModEvent", StringComparison.OrdinalIgnoreCase))
            {
                // the pushes that follow in the same function, up to its Send or the next Create, in the handler's order
                var values = new List<string>();
                for (var j = i + 1; j < s.Calls.Count; j++)
                {
                    var p = s.Calls[j];
                    if (p.InFunction != c.InFunction || p.State != c.State) break;
                    if (!string.Equals(p.Class, "ModEvent", StringComparison.OrdinalIgnoreCase)) continue;
                    if (p.Function.Equals("Send", StringComparison.OrdinalIgnoreCase) || p.Function.Equals("Create", StringComparison.OrdinalIgnoreCase)) break;
                    if (p.Function.StartsWith("Push", StringComparison.OrdinalIgnoreCase) && p.Args.Count > 1)
                        values.Add($"{P(values.Count, p.Function[4..].ToLowerInvariant())} = {Show(p, 1)}");
                }
                yield return new ModEventSender(s.Name, c.State, c.InFunction, "ModEvent.Create", values);
            }
        }
    }

    private static string Show(PexCall c, int i) => c.Args[i].Kind == "str" ? $"\"{c.Args[i].Value}\"" : c.Arg(i);

    public static IEnumerable<string> Lines(List<ModEventTraceRow> rows)
    {
        foreach (var r in rows)
        {
            yield return $"  {r.Event} -> {r.Handler ?? "?"}({string.Join(", ", r.Params)})";
            foreach (var s in r.Senders)
                yield return $"    from {s.Script}.{(string.IsNullOrEmpty(s.State) ? "" : s.State + ".")}{s.InFunction} ({s.How}): " +
                             (s.Values.Count > 0 ? string.Join("; ", s.Values) : "no values pushed");
            if (r.Note != null) yield return "    " + r.Note;
        }
    }
}
