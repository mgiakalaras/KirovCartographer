using System.Diagnostics;
using System.Reflection;

namespace KirovCartographer.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute
{
    /// <summary>The test reads the game's files (needs KC_GAME_DIR).</summary>
    public bool NeedsGame { get; init; }
}

public sealed class SkipException(string why) : Exception(why);

public static class Assert
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: expected {expected}, got {actual}");
    }
}

public static class Runner
{
    public static int Main(string[] args)
    {
        string? filter = args.FirstOrDefault();
        var tests = typeof(Runner).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static).Select(m => (t, m, a: m.GetCustomAttribute<TestAttribute>())))
            .Where(x => x.a is not null && (filter is null || $"{x.t.Name}.{x.m.Name}".Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.t.Name).ThenBy(x => x.m.Name).ToList();

        int passed = 0, failed = 0, skipped = 0;
        foreach (var (type, method, attr) in tests)
        {
            string name = $"{type.Name}.{method.Name}";
            if (attr!.NeedsGame && GameData.Folder is null) { skipped++; Console.WriteLine($"  skip  {name} (set KC_GAME_DIR)"); continue; }
            var sw = Stopwatch.StartNew();
            try
            {
                method.Invoke(null, null);
                passed++;
                Console.WriteLine($"  ok    {name} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (TargetInvocationException e) when (e.InnerException is SkipException s)
            {
                skipped++; Console.WriteLine($"  skip  {name} ({s.Message})");
            }
            catch (TargetInvocationException e)
            {
                failed++;
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"  FAIL  {name}: {e.InnerException?.Message}");
                Console.ResetColor();
            }
        }
        Console.WriteLine($"\n{passed} passed, {failed} failed, {skipped} skipped.");
        return failed == 0 ? 0 : 1;
    }
}
