using System.Buffers.Binary;
using System.IO.Compression;


namespace Concord.Core.Formats;

/// <summary>A plugin's records by type, read from the plugin file itself: the records it DEFINES (its own FormIDs) and
/// the ones it only touches (an override of a master's record). Type names are the record library's (houseCARL's
/// aggregate group_by type): REFR = PlacedObject, INFO = DialogResponses, GMST and GLOB by their value type. Only the
/// 24-byte record and group headers are walked; a body is read for GMST (EditorID) and GLOB (FNAM) alone. Equal to
/// houseCARL's two aggregate calls per plugin (proven on the 3,687 plugins of the author's 4,213-mod list), without starting a read of the
/// whole load order for each plugin.</summary>
public static class EspCensus
{
    /// <summary>Defined and touched (defined + overridden) counts by type name. Null when the file is not a plugin this
    /// walk can read (the caller asks houseCARL then).</summary>
    public static (Dictionary<string, int> Defined, Dictionary<string, int> Touched)? Count(string path)
    {
        byte[] data;
        try { data = File.ReadAllBytes(path); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        return Count(data);
    }

    public static (Dictionary<string, int> Defined, Dictionary<string, int> Touched)? Count(ReadOnlySpan<byte> data)
    {
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x34534554) return null; // "TES4"
        var headerSize = EspRecords.Size(data[4..]);
        if (24L + headerSize > data.Length) return null;
        var masters = 0;
        var h = data.Slice(24, headerSize);
        for (var i = 0; i + 6 <= h.Length;)
        {
            int len = BinaryPrimitives.ReadUInt16LittleEndian(h[(i + 4)..]);
            if (h[i] == 'M' && h[i + 1] == 'A' && h[i + 2] == 'S' && h[i + 3] == 'T') masters++;
            i += 6 + len;
        }
        var defined = new Dictionary<uint, int>();
        var touched = new Dictionary<uint, int>();
        var named = new Dictionary<string, (int Defined, int Touched)>(StringComparer.Ordinal);
        var pos = 24 + headerSize;
        // open groups: end, type, and (world children, type 1) whether an exterior block (type 4) came already. The record
        // library reads a world's persistent cell only before the blocks; a later one is dropped with its references,
        // so it is not counted here either (Dousing Off - Lux Orbis Patch.esp)
        var groups = new Stack<(long End, int Type, bool Blocks)>();
        uint lateCell = 0;
        var hasLateCell = false;
        while (pos < data.Length)
        {
            if (pos + 24 > data.Length) return null;
            while (groups.Count > 0 && pos >= groups.Peek().End) groups.Pop();
            var sig = BinaryPrimitives.ReadUInt32LittleEndian(data[pos..]);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 4)..]);
            if (sig == Grup)
            {
                if (size < 24 || pos + (long)size > data.Length) return null;
                var label = BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 8)..]);
                var type = BinaryPrimitives.ReadInt32LittleEndian(data[(pos + 12)..]);
                if (type == 6 && hasLateCell && label == lateCell && groups.Count > 0 && groups.Peek().Type == 1)
                {
                    pos += (int)size; // the dropped cell's references
                    continue;
                }
                if (type == 4 && groups.Count > 0 && groups.Peek() is { Type: 1, Blocks: false } w) { groups.Pop(); groups.Push(w with { Blocks = true }); }
                groups.Push((pos + (long)size, type, false));
                pos += 24; // the group's records follow its header
                continue;
            }
            if (pos + 24L + size > data.Length) return null;
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 8)..]);
            var formId = BinaryPrimitives.ReadUInt32LittleEndian(data[(pos + 12)..]);
            if (sig == Cell && groups.Count > 0 && groups.Peek() is { Type: 1, Blocks: true })
            {
                (lateCell, hasLateCell) = (formId, true);
                pos += 24 + (int)size;
                continue;
            }
            var own = (formId >> 24) >= masters;
            if (sig is Gmst or Glob)
            {
                var name = Variant(sig, data.Slice(pos + 24, (int)size), (flags & 0x40000) != 0);
                if (name == null) return null;
                var c = named.GetValueOrDefault(name);
                named[name] = (c.Defined + (own ? 1 : 0), c.Touched + 1);
            }
            else
            {
                touched[sig] = touched.GetValueOrDefault(sig) + 1;
                if (own) defined[sig] = defined.GetValueOrDefault(sig) + 1;
            }
            pos += 24 + (int)size;
        }
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        var t = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (sig, n) in touched)
        {
            if (!Names.TryGetValue(sig, out var name)) return null; // a type the record library does not know
            t[name] = n;
            if (defined.TryGetValue(sig, out var dn)) d[name] = dn;
        }
        foreach (var (name, (dn, tn)) in named)
        {
            t[name] = tn;
            if (dn > 0) d[name] = dn;
        }
        return (Ordered(d), Ordered(t));
    }

    /// <summary>houseCARL's aggregate order: the largest count first, ties by name.</summary>
    public static Dictionary<string, int> Ordered(Dictionary<string, int> counts) =>
        counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

    private const uint Grup = 0x50555247, Gmst = 0x54534D47, Glob = 0x424F4C47, Cell = 0x4C4C4543;

    /// <summary>GMST: the value type is the EditorID's first letter; GLOB: the FNAM byte.</summary>
    private static string? Variant(uint sig, ReadOnlySpan<byte> body, bool compressed)
    {
        byte[]? inflated = null;
        if (compressed)
        {
            if (body.Length < 4) return null;
            try
            {
                using var z = new ZLibStream(new MemoryStream(body[4..].ToArray()), CompressionMode.Decompress);
                using var ms = new MemoryStream();
                z.CopyTo(ms);
                inflated = ms.ToArray();
            }
            catch (InvalidDataException) { return null; }
            body = inflated;
        }
        for (var i = 0; i + 6 <= body.Length;)
        {
            var sub = BinaryPrimitives.ReadUInt32LittleEndian(body[i..]);
            int len = BinaryPrimitives.ReadUInt16LittleEndian(body[(i + 4)..]);
            if (i + 6 + len > body.Length) break;
            var v = body.Slice(i + 6, len);
            if (sig == Gmst && sub == Edid)
                return (v.Length > 0 ? char.ToLowerInvariant((char)v[0]) : '\0') switch
                {
                    'b' => "GameSettingBool", 'f' => "GameSettingFloat", 'i' or 'u' => "GameSettingInt", 's' => "GameSettingString",
                    _ => null,
                };
            if (sig == Glob && sub == Fnam)
                return (v.Length > 0 ? (char)v[0] : '\0') switch
                {
                    's' => "GlobalShort", 'l' => "GlobalInt", 'f' => "GlobalFloat", _ => "GlobalUnknown",
                };
            i += 6 + len;
        }
        return sig == Glob ? "GlobalUnknown" : null;
    }

    private const uint Edid = 0x44494445, Fnam = 0x4D414E46;

    private static uint Sig(string s) => (uint)(s[0] | s[1] << 8 | s[2] << 16 | s[3] << 24);

    /// <summary>Record signature -> the record library's type name (mutagen-reference index; GMST / GLOB by Variant).</summary>
    private static readonly Dictionary<uint, string> Names = new[]
    {
        "AACT ActionRecord", "ACHR PlacedNpc", "ACTI Activator", "ADDN AddonNode", "ALCH Ingestible", "AMMO Ammunition",
        "ANIO AnimatedObject", "APPA AlchemicalApparatus", "ARMA ArmorAddon", "ARMO Armor", "ARTO ArtObject",
        "ASPC AcousticSpace", "ASTP AssociationType", "AVIF ActorValueInformation", "BOOK Book", "BPTD BodyPartData",
        "CAMS CameraShot", "CELL Cell", "CLAS Class", "CLFM ColorRecord", "CLMT Climate", "COBJ ConstructibleObject",
        "COLL CollisionLayer", "CONT Container", "CPTH CameraPath", "CSTY CombatStyle", "DEBR Debris", "DIAL DialogTopic",
        "DLBR DialogBranch", "DLVW DialogView", "DOBJ DefaultObjectManager", "DOOR Door", "DUAL DualCastData",
        "ECZN EncounterZone", "EFSH EffectShader", "ENCH ObjectEffect", "EQUP EquipType", "EXPL Explosion", "EYES Eyes",
        "FACT Faction", "FLOR Flora", "FLST FormList", "FSTP Footstep", "FSTS FootstepSet", "FURN Furniture",
        "GRAS Grass", "HAIR Hair", "HAZD Hazard", "HDPT HeadPart", "IDLE IdleAnimation", "IDLM IdleMarker",
        "IMAD ImageSpaceAdapter", "IMGS ImageSpace", "INFO DialogResponses", "INGR Ingredient", "IPCT Impact",
        "IPDS ImpactDataSet", "KEYM Key", "KYWD Keyword", "LAND Landscape", "LCRT LocationReferenceType", "LCTN Location",
        "LENS LensFlare", "LGTM LightingTemplate", "LIGH Light", "LSCR LoadScreen", "LTEX LandscapeTexture",
        "LVLI LeveledItem", "LVLN LeveledNpc", "LVSP LeveledSpell", "MATO MaterialObject", "MATT MaterialType",
        "MESG Message", "MGEF MagicEffect", "MISC MiscItem", "MOVT MovementType", "MSTT MoveableStatic", "MUSC MusicType",
        "MUST MusicTrack", "NAVI NavigationMeshInfoMap", "NAVM NavigationMesh", "NPC_ Npc", "OTFT Outfit", "PACK Package",
        "PARW PlacedArrow", "PBAR PlacedBarrier", "PBEA PlacedBeam", "PCON PlacedCone", "PERK Perk", "PFLA PlacedFlame",
        "PGRE PlacedTrap", "PHZD PlacedHazard", "PMIS PlacedMissile", "PROJ Projectile", "QUST Quest", "RACE Race",
        "REFR PlacedObject", "REGN Region", "RELA Relationship", "REVB ReverbParameters", "RFCT VisualEffect", "SCEN Scene",
        "SCRL Scroll", "SHOU Shout", "SLGM SoulGem", "SMBN StoryManagerBranchNode", "SMEN StoryManagerEventNode",
        "SMQN StoryManagerQuestNode", "SNCT SoundCategory", "SNDR SoundDescriptor", "SOPM SoundOutputModel",
        "SOUN SoundMarker", "SPEL Spell", "SPGD ShaderParticleGeometry", "STAT Static", "TACT TalkingActivator", "TREE Tree",
        "TXST TextureSet", "VOLI VolumetricLighting", "VTYP VoiceType", "WATR Water", "WEAP Weapon", "WOOP WordOfPower",
        "WRLD Worldspace", "WTHR Weather",
    }.ToDictionary(x => Sig(x[..4]), x => x[5..]);
}
