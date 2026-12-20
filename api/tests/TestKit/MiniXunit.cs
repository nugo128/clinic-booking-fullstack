// Zero-package test kit: the small subset of the xUnit API these tests use, plus a console runner.
// The test files are plain xUnit; build with -p:UseXunit=true to run them under xunit.v3 with dotnet test instead.
#pragma warning disable CA1050, CA1062, CA1515, CA1716, CA1720, CA1819, CA2007, CS1591
using System.Collections;
using System.Diagnostics;
using System.Reflection;

namespace Xunit
{
    [AttributeUsage(AttributeTargets.Method)]
    public class FactAttribute : Attribute { public string? Skip { get; set; } }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class TheoryAttribute : FactAttribute { }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class MemberDataAttribute(string memberName) : Attribute { public string MemberName { get; } = memberName; }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    public sealed class InlineDataAttribute(params object?[] data) : Attribute { public object?[] Data { get; } = data; }

    public class TheoryData<T> : IEnumerable<object?[]>
    {
        private readonly List<object?[]> _rows = [];
        public void Add(T value) => _rows.Add([value]);
        public IEnumerator<object?[]> GetEnumerator() => _rows.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public sealed class XunitException(string message) : Exception(message);

    public static class Assert
    {
        public static void Equal<T>(T expected, T actual)
        {
            if (expected is IEnumerable e && actual is IEnumerable a && expected is not string)
            {
                var x = e.Cast<object?>().ToList();
                var y = a.Cast<object?>().ToList();
                if (x.Count != y.Count) throw new XunitException($"Expected {x.Count} items, got {y.Count}.\n  expected: [{string.Join(", ", x)}]\n  actual:   [{string.Join(", ", y)}]");
                for (var i = 0; i < x.Count; i++)
                {
                    if (!Equals(x[i], y[i])) throw new XunitException($"Item {i} differs.\n  expected: {x[i]}\n  actual:   {y[i]}");
                }
                return;
            }
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new XunitException($"Assert.Equal failed.\n  expected: {expected}\n  actual:   {actual}");
        }

        public static void True(bool condition, string? message = null) { if (!condition) throw new XunitException(message ?? "Expected true."); }
        public static void False(bool condition, string? message = null) { if (condition) throw new XunitException(message ?? "Expected false."); }
        public static void Null(object? value) { if (value is not null) throw new XunitException($"Expected null, got {value}."); }
        public static T NotNull<T>(T? value) where T : class => value ?? throw new XunitException("Expected a value, got null.");
        public static void Contains(string expected, string? actual) { if (actual is null || !actual.Contains(expected, StringComparison.Ordinal)) throw new XunitException($"\"{actual}\" does not contain \"{expected}\"."); }
        public static void Contains<T>(IEnumerable<T> items, Func<T, bool> predicate) { if (!items.Any(predicate)) throw new XunitException("No item matched."); }
        public static void DoesNotContain<T>(IEnumerable<T> items, Func<T, bool> predicate) { if (items.Any(predicate)) throw new XunitException("An item matched unexpectedly."); }
        public static T Single<T>(IEnumerable<T> items) { var l = items.ToList(); return l.Count == 1 ? l[0] : throw new XunitException($"Expected 1 item, got {l.Count}."); }
        public static void Empty<T>(IEnumerable<T> items) { if (items.Any()) throw new XunitException("Expected an empty collection."); }
    }
}

namespace Clinic.TestKit
{
    /// <summary>Discovers [Fact]/[Theory] methods in this assembly and runs them; exit code 1 on any failure.</summary>
    public static class Runner
    {
        public static async Task<int> Main(string[] args)
        {
            var filter = args.FirstOrDefault();
            int passed = 0, failed = 0, skipped = 0;
            var sw = Stopwatch.StartNew();
            var types = Assembly.GetEntryAssembly()!.GetTypes()
                .Where(t => t.IsClass && !t.IsAbstract && t.GetMethods().Any(m => m.GetCustomAttribute<Xunit.FactAttribute>() is not null))
                .OrderBy(t => t.FullName, StringComparer.Ordinal);
            foreach (var type in types)
            {
                foreach (var method in type.GetMethods().Where(m => m.GetCustomAttribute<Xunit.FactAttribute>() is not null).OrderBy(m => m.MetadataToken))
                {
                    var fact = method.GetCustomAttribute<Xunit.FactAttribute>()!;
                    var rows = Rows(type, method);
                    foreach (var row in rows)
                    {
                        var name = $"{type.Name}.{method.Name}" + (row.Length > 0 ? $"({string.Join(", ", row.Select(r => r is string s ? $"\"{s}\"" : r))})" : "");
                        if (filter is not null && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                        if (fact.Skip is not null) { skipped++; Console.WriteLine($"  skip {name}: {fact.Skip}"); continue; }
                        var instance = method.IsStatic ? null : Activator.CreateInstance(type);
                        try
                        {
                            var result = method.Invoke(instance, row);
                            if (result is Task t) await t.ConfigureAwait(false);
                            passed++;
                        }
                        catch (Exception ex)
                        {
                            failed++;
                            var inner = ex is TargetInvocationException { InnerException: { } i } ? i : ex;
                            Console.WriteLine($"  FAIL {name}\n       {inner.GetType().Name}: {inner.Message.Replace("\n", "\n       ", StringComparison.Ordinal)}");
                        }
                        finally
                        {
                            if (instance is IAsyncDisposable ad) await ad.DisposeAsync().ConfigureAwait(false);
                            else if (instance is IDisposable d) d.Dispose();
                        }
                    }
                }
            }
            Console.WriteLine($"{Assembly.GetEntryAssembly()!.GetName().Name}: {passed} passed, {failed} failed, {skipped} skipped ({sw.Elapsed.TotalSeconds:0.0}s)");
            return failed == 0 ? 0 : 1;
        }

        private static List<object?[]> Rows(Type type, MethodInfo method)
        {
            var rows = new List<object?[]>();
            foreach (var inline in method.GetCustomAttributes<Xunit.InlineDataAttribute>()) rows.Add(inline.Data);
            foreach (var md in method.GetCustomAttributes<Xunit.MemberDataAttribute>())
            {
                var member = (object?)type.GetProperty(md.MemberName, BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
                    ?? type.GetMethod(md.MemberName, BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null);
                rows.AddRange(((IEnumerable)member!).Cast<object?[]>());
            }
            if (rows.Count == 0) rows.Add([]);
            return rows;
        }
    }
}
