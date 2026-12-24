using System.Reflection;

namespace Concord.Desktop.Tests;

/// <summary>Marks a static, parameterless test method (sync or returning Task).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute;

public sealed class AssertException(string message) : Exception(message);

public static class Assert
{
    public static void True(bool condition, string what) { if (!condition) throw new AssertException(what); }
    public static void False(bool condition, string what) => True(!condition, what);
    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new AssertException($"{what}: expected <{expected}>, got <{actual}>");
    }
    public static void Contains(string needle, string haystack, string what)
    {
        if (!haystack.Contains(needle, StringComparison.OrdinalIgnoreCase)) throw new AssertException($"{what}: '{needle}' not in '{haystack}'");
    }
    public static T Throws<T>(Action a, string what) where T : Exception
    {
        try { a(); }
        catch (T e) { return e; }
        catch (Exception e) { throw new AssertException($"{what}: expected {typeof(T).Name}, got {e.GetType().Name}: {e.Message}"); }
        throw new AssertException($"{what}: expected {typeof(T).Name}, nothing was thrown");
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        // a child run as the fake concord.exe (or the fake window of the lifetime test)
        if (Environment.GetEnvironmentVariable(Fake.ModeVar) is { Length: > 0 } mode) return Fake.Run(mode, args);
        if (args.Length > 0 && args[0] == "smoke") return Smoke.Run(args.Skip(1).ToArray());
        // the user's own folders point into an empty temp folder for the whole run (children inherit it): no test reads or
        // writes the real %LOCALAPPDATA%\Concord (window settings, last-workspace.txt) or WebView2 data
        var home = Directory.CreateTempSubdirectory("concord-desktop-home-").FullName;
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(home, "AppData", "Local"));
        Environment.SetEnvironmentVariable("HouseCarl__Mo2InstanceDir", null);
        Environment.SetEnvironmentVariable("CONCORD_OFFLINE", null);
        // a private pack in the source tree names this PC's real MO2 write lock: a child of a test takes one of its own
        Environment.SetEnvironmentVariable("CONCORD_MO2_LOCK", Path.Combine(home, "MO2_WRITE.lock"));
        var filter = args.FirstOrDefault();
        var tests = typeof(Program).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.GetCustomAttribute<TestAttribute>() != null))
            .Where(m => filter == null || $"{m.DeclaringType!.Name}.{m.Name}".Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.DeclaringType!.Name).ThenBy(m => m.Name).ToList();
        int passed = 0, failed = 0;
        foreach (var m in tests)
        {
            var name = $"{m.DeclaringType!.Name}.{m.Name}";
            try
            {
                if (m.Invoke(null, null) is Task t) t.GetAwaiter().GetResult();
                passed++;
            }
            catch (Exception e)
            {
                failed++;
                var inner = e is TargetInvocationException { InnerException: { } i } ? i : e;
                Console.WriteLine($"FAIL {name}: {(inner is AssertException ? inner.Message : inner.ToString())}");
            }
            finally { Environment.SetEnvironmentVariable(Fake.ModeVar, null); }
        }
        Console.WriteLine($"{passed} passed, {failed} failed, of {tests.Count}");
        return failed == 0 ? 0 : 1;
    }
}

/// <summary>A fresh empty folder per test.</summary>
public static class Temp
{
    public static string Dir(string what) => Directory.CreateTempSubdirectory($"concord-desktop-{what}-").FullName;
}
