using System.Buffers.Binary;
using System.Text;

namespace Concord.Core.Verify;

/// <summary>One change the save keeps about a record: Form = its id in the save's own load order (0xFF...... = made in
/// play), Type = the save's own number for the kind of record.</summary>
public readonly record struct SaveChange(uint Form, byte Type, uint Flags);

/// <summary>One script on something: Form = what it hangs on (0 = nothing).</summary>
public readonly record struct SaveInstance(string Script, uint Form);

/// <summary>What a save says about records and scripts, by name: the plugin lists it was made with, every record id it
/// mentions, its change forms, the script names it knows and which script hangs on which record. Read-only, from the same
/// body <see cref="SaveHealth.ReadEss"/> unpacks. Layout after UESP's "Skyrim Mod:Save File Format"; each part is read
/// alone, and a part that does not add up is named in Problems instead of guessed at.</summary>
public sealed class SaveForms
{
    public List<string> Plugins { get; private set; } = [];
    public List<string> Light { get; private set; } = [];
    /// <summary>The save's list of record ids: whatever a change form or a script points at by id.</summary>
    public uint[] FormIds { get; private set; } = [];
    public List<SaveChange> Changes { get; } = [];
    /// <summary>Every text the script part of the save holds, script names among them.</summary>
    public HashSet<string> Texts { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The scripts the save has a definition of, used or not.</summary>
    public HashSet<string> Scripts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<SaveInstance> Instances { get; } = [];
    public bool ScriptsRead { get; private set; }
    public List<string> Problems { get; } = [];

    /// <param name="stringRefBytes">2 or 4: how the script part writes a text's number (SaveHealth finds it out); 0 =
    /// not known, then scripts are left unread.</param>
    public static SaveForms Read(byte[] ess, int stringRefBytes)
    {
        var (body, po, pl, _, _, _) = SaveHealth.ReadEss(ess);
        var r = new SaveForms();
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        void Part(string what, Action read)
        {
            try { read(); }
            catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidDataException or OverflowException)
            {
                r.Problems.Add($"{what}: it does not add up{(e is InvalidDataException ? " (" + e.Message + ")" : "")}");
            }
        }
        Part("the save's plugin list", () => (r.Plugins, r.Light) = SaveList.PluginLists(body, Encoding.GetEncoding(1252).GetString));
        Part("the save's list of record ids", () => r.ReadIds(body));
        Part("what the save changed in records", () => r.ReadChanges(body));
        Part("the save's scripts", () => r.ReadScripts(body, po, pl, stringRefBytes));
        return r;
    }

    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));
    private static ushort U16(byte[] b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at));

    /// <summary>The file location table: its ten numbers, with the offsets turned into places in the body.</summary>
    private static int[] Table(byte[] body)
    {
        var q = 1 + 4 + (int)U32(body, 1);
        var t = new long[10];
        for (var i = 0; i < 10; i++) t[i] = U32(body, q + i * 4);
        var delta = t[2] - (q + 100);
        for (var i = 0; i < 6; i++) t[i] -= delta;
        return t.Select(x => (int)x).ToArray();
    }

    private void ReadIds(byte[] body)
    {
        var at = Table(body)[0];
        if (at <= 0) throw new InvalidDataException("no such list");
        var n = U32(body, at);
        if (n > (body.Length - at - 4) / 4) throw new InvalidDataException($"{n} ids do not fit");
        FormIds = new uint[n];
        for (var i = 0; i < n; i++) FormIds[i] = U32(body, at + 4 + i * 4);
    }

    /// <summary>A three-byte record reference: the top two bits say where it points (the list of ids, the game's own
    /// first plugin, something made in play).</summary>
    private uint Ref(byte[] b, int at)
    {
        var v = (uint)(b[at] << 16 | b[at + 1] << 8 | b[at + 2]);
        var i = v & 0x3FFFFF;
        return (v >> 22) switch
        {
            0 => i == 0 ? 0 : i <= FormIds.Length ? FormIds[i - 1] : 0,
            1 => i,
            2 => 0xFF000000 | i,
            _ => 0,
        };
    }

    private void ReadChanges(byte[] body)
    {
        var t = Table(body);
        var (p, n, end) = (t[4], t[9], t[5]);
        for (var i = 0; i < n; i++)
        {
            if (p + 9 > end) throw new InvalidDataException($"{i} of {n} read");
            var form = Ref(body, p);
            var flags = U32(body, p + 3);
            var type = body[p + 7];
            p += 9;                                    // id, flags, type, version
            long size;
            switch (type >> 6)
            {
                case 0: size = body[p]; p += 2; break;
                case 1: size = U16(body, p); p += 4; break;
                default: size = U32(body, p); p += 8; break;
            }
            if (p + size > end) throw new InvalidDataException($"{i} of {n} read");
            p += (int)size;
            Changes.Add(new SaveChange(form, (byte)(type & 0x3F), flags));
        }
        if (p != end) Problems.Add($"what the save changed in records: {end - p} bytes are left over after the last one");
    }

    private void ReadScripts(byte[] b, int off, int len, int sref)
    {
        var p = off + 2;
        var end = off + len;
        var n = U32(b, p);
        p += 4;
        var names = new List<string>();
        for (var i = 0; i < n; i++)
        {
            var l = U16(b, p);
            if (p + 2 + l > end) throw new InvalidDataException("the texts run past the end");
            names.Add(Encoding.Latin1.GetString(b, p + 2, l));
            p += 2 + l;
        }
        Texts.UnionWith(names);
        if (sref is not (2 or 4)) throw new InvalidDataException("the script list could not be told apart");
        string Name()
        {
            var i = sref == 2 ? U16(b, p) : U32(b, p);
            p += sref;
            return i < names.Count ? names[(int)i] : throw new InvalidDataException("a script name that is not there");
        }
        var scripts = U32(b, p);
        p += 4;
        for (var i = 0; i < scripts; i++)
        {
            Scripts.Add(Name());
            Name();
            var members = U32(b, p);
            p += 4;
            if (members > (end - p) / (2 * sref)) throw new InvalidDataException("a script's list of values runs past the end");
            p += (int)members * 2 * sref;
        }
        var count = U32(b, p);
        p += 4;
        for (var i = 0; i < count; i++)
        {
            p += 8;                                    // the instance's own id
            var script = Name();
            p += 4;
            if (p + 4 > end) throw new InvalidDataException("the scripts in use run past the end");
            Instances.Add(new SaveInstance(script, Ref(b, p)));
            p += 4;                                    // three bytes of id and one more
        }
        ScriptsRead = true;
    }
}
