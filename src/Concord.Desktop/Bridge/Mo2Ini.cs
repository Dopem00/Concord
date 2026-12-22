using System.Reflection;
using System.Runtime.Loader;

namespace Concord.Desktop.Bridge;

/// <summary>MO2's selected profile, read by Concord's own code: Concord.Core.Mo2.Instance from the Concord.Core.dll beside
/// concord.exe, loaded into its own load context (DESIGN 8, "ModOrganizer.ini, read the way Concord reads it"). The
/// window's pre-check before records / hccheck then sees exactly what Concord sees: Qt's @ByteArray(...), quotes,
/// backslash escapes and \xHH bytes of a non-ASCII profile name. Only a nicer, earlier message: Concord's own refusal in
/// HouseCarlClient.Start stays the guard.</summary>
public sealed class Mo2Ini(string concordFolder)
{
    private Type? _instance;

    private Type InstanceType()
    {
        if (_instance != null) return _instance;
        var dll = Path.Combine(concordFolder, "Concord.Core.dll");
        if (!File.Exists(dll)) throw new BridgeError("concord-missing", $"no Concord.Core.dll beside concord.exe in {concordFolder}");
        var ctx = new AssemblyLoadContext("ConcordCore", isCollectible: false);
        ctx.Resolving += (c, name) => File.Exists(Path.Combine(concordFolder, name.Name + ".dll")) ? c.LoadFromAssemblyPath(Path.Combine(concordFolder, name.Name + ".dll")) : null;
        var asm = ctx.LoadFromAssemblyPath(dll);
        return _instance = asm.GetType("Concord.Core.Mo2.Instance", throwOnError: true)!;
    }

    public string SelectedProfile(string instanceFolder)
    {
        try
        {
            var inst = Activator.CreateInstance(InstanceType(), instanceFolder)!;
            return (string)InstanceType().GetProperty("SelectedProfile")!.GetValue(inst)!;
        }
        catch (TargetInvocationException e) when (e.InnerException is IOException or UnauthorizedAccessException)
        {
            throw new BridgeError("not-mo2", e.InnerException.Message);
        }
    }
}
