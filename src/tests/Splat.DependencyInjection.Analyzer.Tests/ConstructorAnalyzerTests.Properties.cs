// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace Splat.DependencyInjection.Analyzer.Tests;

/// <summary>Property tests of the constructor diagnostics over random constructor lists and registration counts.</summary>
public partial class ConstructorAnalyzerTests
{
    /// <summary>The most instance constructors a generated class declares.</summary>
    private const int MaxConstructors = 5;

    /// <summary>The most times a generated class is registered.</summary>
    private const int MaxRegistrations = 3;

    /// <summary>The number of constructor accessibilities; the first three are internal or more accessible.</summary>
    private const int AccessCount = 6;

    /// <summary>The highest accessibility index that is internal or more accessible.</summary>
    private const int LastAccessible = 2;

    /// <summary>The diagnostic for several marked constructors.</summary>
    private const string MultipleMarkedId = "SPLATDI003";

    /// <summary>The diagnostic for a marked constructor that is hidden.</summary>
    private const string HiddenMarkedId = "SPLATDI004";

    /// <summary>The diagnostic for several accessible constructors with none marked.</summary>
    private const string UnmarkedId = "SPLATDI001";

    /// <summary>The accessibility keywords, most accessible first.</summary>
    private static readonly string[] AccessTexts = ["public", "internal", "protected internal", "protected", "private protected", "private"];

    /// <summary>The diagnostics reported match the model: each marked constructor when several, one hidden marked one, one for several unmarked accessible ones, repeated per registration.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task DiagnosticsMatchConstructorModel() =>
        Gen.Int[0, MaxConstructors].SelectMany(static count =>
            Gen.Select(
                Gen.Const(count),
                Gen.Int[0, AccessCount - 1].Array[count],
                Gen.Bool.Array[count],
                Gen.Bool,
                Gen.Int[1, MaxRegistrations]))
            .SampleAsync(static async (count, access, marked, staticConstructor, registrations) =>
            {
                var source = Source(access, marked, staticConstructor, registrations);

                var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync<Analyzers.ConstructorAnalyzer>(source);

                var markedCount = 0;
                var accessibleCount = 0;
                var hiddenMarked = false;
                for (var i = 0; i < count; i++)
                {
                    markedCount += marked[i] ? 1 : 0;
                    accessibleCount += access[i] <= LastAccessible ? 1 : 0;
                    hiddenMarked |= marked[i] && access[i] > LastAccessible;
                }

                // A class that declares no constructor has the implicit public one.
                accessibleCount += count == 0 ? 1 : 0;
                var expectedMultiple = markedCount > 1 ? markedCount : 0;
                var expectedHidden = markedCount == 1 && hiddenMarked ? 1 : 0;
                var expectedUnmarked = markedCount == 0 && accessibleCount > 1 ? 1 : 0;

                await Assert.That(Count(diagnostics, MultipleMarkedId)).IsEqualTo(expectedMultiple * registrations);
                await Assert.That(Count(diagnostics, HiddenMarkedId)).IsEqualTo(expectedHidden * registrations);
                await Assert.That(Count(diagnostics, UnmarkedId)).IsEqualTo(expectedUnmarked * registrations);
                await Assert.That(diagnostics.Length).IsEqualTo((expectedMultiple + expectedHidden + expectedUnmarked) * registrations);
            });

    /// <summary>Writes a class with the constructors, and the registrations of it.</summary>
    /// <param name="access">The accessibility index of each instance constructor; the one at index <c>i</c> takes <c>i</c> parameters.</param>
    /// <param name="marked">Whether each constructor carries the attribute.</param>
    /// <param name="staticConstructor">Whether a static constructor is declared.</param>
    /// <param name="registrations">The number of registrations of the class.</param>
    /// <returns>The source.</returns>
    private static string Source(int[] access, bool[] marked, bool staticConstructor, int registrations)
    {
        var source = new StringBuilder("using Splat;\n\nnamespace Test\n{\n    public class TestClass\n    {\n");
        for (var i = 0; i < access.Length; i++)
        {
            var parameters = new List<string>();
            for (var p = 0; p < i; p++)
            {
                parameters.Add($"int p{p}");
            }

            _ = source.Append(marked[i] ? "        [DependencyInjectionConstructor]\n" : string.Empty)
                .Append($"        {AccessTexts[access[i]]} TestClass({string.Join(", ", parameters)}) {{ }}\n");
        }

        _ = source.Append(staticConstructor ? "        static TestClass() { }\n" : string.Empty).Append("    }\n\n    public class Startup\n    {\n        public void Run()\n        {\n");
        for (var i = 0; i < registrations; i++)
        {
            _ = source.Append("            SplatRegistrations.Register<TestClass>();\n");
        }

        return source.Append("        }\n    }\n}\n").ToString();
    }

    /// <summary>Counts the diagnostics with an ID.</summary>
    /// <param name="diagnostics">The diagnostics.</param>
    /// <param name="id">The ID.</param>
    /// <returns>The number with that ID.</returns>
    private static int Count(IEnumerable<Microsoft.CodeAnalysis.Diagnostic> diagnostics, string id)
    {
        var count = 0;
        foreach (var diagnostic in diagnostics)
        {
            count += diagnostic.Id == id ? 1 : 0;
        }

        return count;
    }
}
