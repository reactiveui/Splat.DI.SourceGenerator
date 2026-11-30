// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Splat.DependencyInjection.Analyzer.CodeFixes;

namespace Splat.DependencyInjection.Analyzer.Tests;

/// <summary>Property tests of the constructor code fix over random classes with several constructors.</summary>
public partial class ConstructorCodeFixProviderTests
{
    /// <summary>The fewest constructors a diagnosed class has.</summary>
    private const int MinConstructors = 2;

    /// <summary>The most constructors a diagnosed class has.</summary>
    private const int MaxConstructors = 5;

    /// <summary>The attribute text the fix writes.</summary>
    private const string FixAttribute = "[DependencyInjectionConstructor]";

    /// <summary>The documentation a constructor may carry.</summary>
    private const string DocComment = "/// <summary>A constructor.</summary>";

    /// <summary>The attribute list a constructor may already carry.</summary>
    private const string ExistingAttribute = "[System.Obsolete(\"old\")]";

    /// <summary>The indentation of a member of the generated class.</summary>
    private const string MemberIndent = "        ";

    /// <summary>Generates the number of constructors with, for each, whether it has documentation and an existing attribute, and whether a static constructor is declared.</summary>
    private static readonly Gen<(int Count, bool[] Docs, bool[] Attributes, bool StaticConstructor)> ConstructorLists =
        Gen.Int[MinConstructors, MaxConstructors].SelectMany(static count =>
            Gen.Select(Gen.Const(count), Gen.Bool.Array[count], Gen.Bool.Array[count], Gen.Bool));

    /// <summary>One action per instance constructor, titled by parameter count; applying one marks only that constructor and keeps its documentation and attributes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task FixMarksTheChosenConstructorOnly() =>
        ConstructorLists.SampleAsync(static async list =>
        {
            var source = Source(list.Count, list.Docs, list.Attributes, list.StaticConstructor);
            var position = source.IndexOf("class TestClass", StringComparison.Ordinal);

            var actions = await CodeFixTestHelper.RegisterCodeFixesAtAsync<ConstructorCodeFixProvider>(
                source,
                position,
                SourceGenerator.DiagnosticWarnings.MultipleConstructorNeedAttribute);

            await Assert.That(actions.Count).IsEqualTo(list.Count);
            await Assert.That(AnalyzerTestHelper.CountCompilerErrors(source)).IsEqualTo(0);
            for (var i = 0; i < list.Count; i++)
            {
                var expectedCount = i == 0 ? "parameterless" : $"{i} parameter(s)";
                await Assert.That(actions[i].Title).Contains(expectedCount);

                var fixedSource = await CodeFixTestHelper.ApplyCodeFixAsync<Analyzers.ConstructorAnalyzer, ConstructorCodeFixProvider>(source, i);

                await Assert.That(CountOccurrences(fixedSource, FixAttribute)).IsEqualTo(1);
                await Assert.That(fixedSource).Contains($"{FixAttribute}{Environment.NewLine}{MemberIndent}{Existing(list, i)}public TestClass({Parameters(i)})");
                await Assert.That(AnalyzerTestHelper.CountCompilerErrors(fixedSource)).IsEqualTo(0);
                await Assert.That(CountOccurrences(fixedSource, DocComment)).IsEqualTo(CountOccurrences(source, DocComment));
                if (list.Docs[i])
                {
                    await Assert.That(fixedSource).Contains($"{DocComment}{Environment.NewLine}{MemberIndent}{FixAttribute}");
                }

                var remaining = await AnalyzerTestHelper.GetDiagnosticsAsync<Analyzers.ConstructorAnalyzer>(fixedSource);
                await Assert.That(remaining).IsEmpty();
            }
        });

    /// <summary>Writes a diagnosed class: constructors with 0, 1, 2 and so on parameters, then a registration of it.</summary>
    /// <param name="count">The number of instance constructors.</param>
    /// <param name="docs">Whether each constructor has a documentation comment.</param>
    /// <param name="attributes">Whether each constructor has an existing attribute list.</param>
    /// <param name="staticConstructor">Whether a static constructor is declared.</param>
    /// <returns>The source.</returns>
    private static string Source(int count, bool[] docs, bool[] attributes, bool staticConstructor)
    {
        var source = new StringBuilder("using Splat;\n\nnamespace Test\n{\n    public class TestClass\n    {\n");
        for (var i = 0; i < count; i++)
        {
            _ = source.Append(docs[i] ? $"{MemberIndent}{DocComment}\n" : string.Empty)
                .Append(attributes[i] ? $"{MemberIndent}{ExistingAttribute}\n" : string.Empty)
                .Append($"{MemberIndent}public TestClass({Parameters(i)}) {{ }}\n");
        }

        _ = source.Append(staticConstructor ? $"{MemberIndent}static TestClass() {{ }}\n" : string.Empty)
            .Append("    }\n\n    public class Startup\n    {\n        public void Run() { SplatRegistrations.Register<TestClass>(); }\n    }\n}\n");
        return source.ToString().ReplaceLineEndings();
    }

    /// <summary>Writes the parameter list of the constructor at an index, which takes that many parameters.</summary>
    /// <param name="count">The number of parameters.</param>
    /// <returns>The parameters.</returns>
    private static string Parameters(int count)
    {
        var parameters = new List<string>();
        for (var i = 0; i < count; i++)
        {
            parameters.Add($"int p{i}");
        }

        return string.Join(", ", parameters);
    }

    /// <summary>Gets the existing attribute line of a constructor, as it reads after the new attribute.</summary>
    /// <param name="list">The generated list.</param>
    /// <param name="index">The constructor index.</param>
    /// <returns>The attribute and line break, or nothing.</returns>
    private static string Existing((int Count, bool[] Docs, bool[] Attributes, bool StaticConstructor) list, int index) =>
        list.Attributes[index] ? $"{ExistingAttribute}{Environment.NewLine}{MemberIndent}" : string.Empty;

    /// <summary>Counts the occurrences of a text.</summary>
    /// <param name="text">The text to search.</param>
    /// <param name="value">The text to count.</param>
    /// <returns>The number of occurrences.</returns>
    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var position = text.IndexOf(value, StringComparison.Ordinal);
        while (position >= 0)
        {
            count++;
            position = text.IndexOf(value, position + value.Length, StringComparison.Ordinal);
        }

        return count;
    }
}
