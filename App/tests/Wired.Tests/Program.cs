using System.Reflection;
using System.Runtime.CompilerServices;

namespace Wired.Tests;

internal sealed class SkippedException(string why) : Exception(why);

internal static class Check
{
    public static void That(bool isTrue, string? what = null, [CallerArgumentExpression(nameof(isTrue))] string? expression = null, [CallerLineNumber] int line = 0)
    {
        if (!isTrue) throw new InvalidOperationException($"line {line}: {what ?? expression}");
    }

    public static void Same<T>(T expected, T found, [CallerArgumentExpression(nameof(found))] string? expression = null, [CallerLineNumber] int line = 0)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, found)) throw new InvalidOperationException($"line {line}: {expression} is <{found}>, not <{expected}>");
    }
}

internal static class Repository
{
    public static string Root { get; } = Find();
    public static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path]));

    private static string Find([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
}

internal static class Program
{
    private static int Main(string[] arguments)
    {
        if (arguments is ["clean", var from, var to]) { PlaceTests.CleanFolder(from, to); return 0; }
        if (arguments is ["live", var host, var port, var folder, var specification]) return new LiveTrial(host, uint.Parse(port, null), folder, specification).Run();
        if (arguments is ["live2", var where, var tunnel, var trial, var protocol, var own]) return new LiveTrial(where, uint.Parse(tunnel, null), trial, protocol).RunMore(uint.Parse(own, null));
        if (arguments is ["live3", var there, var gate, var place, var words]) return new LiveTrial(there, uint.Parse(gate, null), place, words).RunCharge();
        if (arguments is ["live4", var with, var through, var inside, var terms]) return new LiveTrial(with, uint.Parse(through, null), inside, terms).RunNews();
        if (arguments is ["live5", var across, var passage, var hold, var letters, var what]) return new LiveTrial(across, uint.Parse(passage, null), hold, letters).RunUploads(what);
        if (arguments is ["live6", var near, var first, var second, var data6, var spec6]) return new LiveTrial(near, uint.Parse(first, null), data6, spec6).RunLinks(uint.Parse(second, null));
        if (arguments is ["live7", var beside, var entry, var data7, var spec7]) return new LiveTrial(beside, uint.Parse(entry, null), data7, spec7).RunOlder();
        if (arguments is ["mentions", var table, var data, var told]) return LiveTrial.RunTable(table, data, told);
        int passed = 0, failed = 0, skipped = 0;
        var tests = from type in typeof(Program).Assembly.GetTypes()
                    where type.Name.EndsWith("Tests", StringComparison.Ordinal)
                    from method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    where arguments.Length == 0 || $"{type.Name}.{method.Name}".Contains(arguments[0], StringComparison.OrdinalIgnoreCase)
                    orderby type.Name, method.Name
                    select (type, method);
        foreach (var (type, method) in tests)
        {
            var name = $"{type.Name}.{method.Name}";
            try
            {
                method.Invoke(Activator.CreateInstance(type), null);
                passed++;
            }
            catch (TargetInvocationException error) when (error.InnerException is SkippedException skip)
            {
                Console.WriteLine($"skipped {name}: {skip.Message}");
                skipped++;
            }
            catch (TargetInvocationException error)
            {
                Console.WriteLine($"FAILED  {name}: {error.InnerException}");
                failed++;
            }
        }
        Console.WriteLine($"{passed} passed, {failed} failed, {skipped} skipped, on .NET {Environment.Version} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
        return failed == 0 && passed > 0 ? 0 : 1;
    }
}
