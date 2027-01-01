using System.Reflection;

namespace Concord.Tests;

/// <summary>Marks a static, parameterless test method.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute;

public sealed class AssertException(string message) : Exception(message);

/// <summary>A test that could not look says so: it counts neither as passed nor as failed.</summary>
public sealed class SkipException(string why) : Exception(why);

public static class Assert
{
    public static void True(bool condition, string what) { if (!condition) throw new AssertException(what); }
    public static void False(bool condition, string what) => True(!condition, what);
    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new AssertException($"{what}: expected <{expected}>, got <{actual}>");
    }
    public static void Null(object? value, string what) { if (value != null) throw new AssertException($"{what}: expected nothing, got <{value}>"); }
    public static T NotNull<T>(T? value, string what) where T : class => value ?? throw new AssertException($"{what}: expected a value, got nothing");
    public static void Contains(string needle, string haystack, string what)
    {
        if (!haystack.Contains(needle, StringComparison.OrdinalIgnoreCase)) throw new AssertException($"{what}: '{needle}' not in '{haystack}'");
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--build-fixtures") return Fixtures.Build(args.Length > 1 ? args[1] : null);
        if (Environment.GetEnvironmentVariable(FakeHouseCarl.ModeVar) is { Length: > 0 } fake) return FakeHouseCarl.Run(fake);
        using var temp = new TestSupport.TestTemp();
        // the user's own folders point into an empty temp folder for the whole run (child processes inherit it), and PATH holds
        // Windows and .NET only: a test never reads the real SkyrimNet.log, LOOT masterlist, MO2 instances or private rule packs,
        // and never reaches a program of this PC
        TestSupport.Fence.Up(Directory.CreateTempSubdirectory("concord-home-").FullName);
        // nor a pack in rules\private of the source tree: its mo2_lock is this PC's real MO2 write lock
        Concord.Core.Util.PrivatePack.Override = [];
        var filter = args.FirstOrDefault();
        var tests = typeof(Program).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.GetCustomAttribute<TestAttribute>() != null))
            .Where(m => filter == null || $"{m.DeclaringType!.Name}.{m.Name}".Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.DeclaringType!.Name).ThenBy(m => m.Name).ToList();
        // a second word "2/4" runs only the second of four parts, so parts can run side by side
        if (args.Length > 1 && args[1].Split('/') is [var part, var of])
            tests = tests.Where((_, i) => i % int.Parse(of) == int.Parse(part) - 1).ToList();
        int passed = 0, failed = 0, skipped = 0;
        foreach (var m in tests)
        {
            var name = $"{m.DeclaringType!.Name}.{m.Name}";
            try
            {
                m.Invoke(null, null);
                if (TestSupport.Fence.Refused() is { Count: > 0 } refused) throw new TargetInvocationException(new AssertException($"a stand-in was given {string.Join(", ", refused)}"));
                passed++;
            }
            catch (TargetInvocationException e) when (e.InnerException is SkipException why)
            {
                skipped++;
                Console.WriteLine($"SKIP {name}: {why.Message}");
            }
            catch (TargetInvocationException e)
            {
                failed++;
                TestSupport.Fence.Refused();
                var inner = e.InnerException!;
                Console.WriteLine($"FAIL {name}: {(inner is AssertException ? inner.Message : inner.ToString())}");
            }
        }
        Console.WriteLine($"{passed} passed, {failed} failed, of {tests.Count}{(skipped > 0 ? $", {skipped} skipped" : "")}");
        return failed == 0 ? 0 : 1;
    }
}

/// <summary>The Papyrus fixtures: compiled once with the Creation Kit's compiler through Concord's locale-proof wrapper,
/// and the .pex committed, so the tests run without the game.</summary>
public static class Fixtures
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static Concord.Core.Formats.PexScript Pex(string name) =>
        Concord.Core.Formats.Pex.Parse(File.ReadAllBytes(Path.Combine(Dir, name + ".pex")));

    public static int Build(string? game)
    {
        game ??= @"C:\Program Files (x86)\Steam\steamapps\common\Skyrim Special Edition";
        var src = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures"));
        var exe = Path.Combine(game, "Papyrus Compiler", "PapyrusCompiler.exe");
        var ok = true;
        // only what changed: a committed .pex newer than its source stays byte for byte
        foreach (var psc in Directory.GetFiles(src, "*.psc").Where(p => !File.Exists(Path.ChangeExtension(p, ".pex")) ||
                                                                         File.GetLastWriteTimeUtc(Path.ChangeExtension(p, ".pex")) < File.GetLastWriteTimeUtc(p)))
        {
            // the fixtures' own stand-ins (another mod's script, a widget API) first, then SKSE's sources (RegisterForKey,
            // UI), then the game's
            var r = Concord.Core.Papyrus.PapyrusCompiler.Compile(exe, psc, src,
                [src, Path.Combine(game, "Data", "Scripts", "Source"), Path.Combine(game, "Data", "Source", "Scripts")], "TESV_Papyrus_Flags.flg");
            Console.WriteLine($"{Path.GetFileName(psc)}: {(r.Ok ? "compiled" : "FAILED")}");
            foreach (var e in r.Errors) Console.WriteLine("  " + e);
            ok &= r.Ok;
        }
        return ok ? 0 : 1;
    }
}
