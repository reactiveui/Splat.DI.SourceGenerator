// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Splat.DependencyInjection.Analyzer.CodeFixes;

namespace Splat.DependencyInjection.Analyzer.Tests;

/// <summary>Property tests of the property code fix over random accessibilities and accessor shapes.</summary>
public partial class PropertyCodeFixProviderTests
{
    /// <summary>The number of property accessibilities generated: public, internal and protected internal.</summary>
    private const int AccessCount = 3;

    /// <summary>The index of the accessor shape with a protected setter, which a property that is only internal cannot have.</summary>
    private const int ProtectedSetterShape = 5;

    /// <summary>The index of the expression bodied accessor shape.</summary>
    private const int ExpressionBodyShape = 1;

    /// <summary>The index of the accessor shape whose getter has a block body.</summary>
    private const int GetterBodyShape = 2;

    /// <summary>The index of the internal property accessibility.</summary>
    private const int InternalAccess = 1;

    /// <summary>The keyword for internal accessibility.</summary>
    private const string InternalKeyword = "internal";

    /// <summary>The text before the property of the generated class, which the fix must leave alone.</summary>
    private const string Prefix = """
        using Splat;

        namespace Test
        {
            public class TestClass
            {
                public int Before { get; set; }

        """;

    /// <summary>The text after the property of the generated class, which the fix must leave alone.</summary>
    private const string Suffix = """

                public int After { get; set; }
            }

            public interface IService { }
        }
        """;

    /// <summary>The accessibility keywords of the property.</summary>
    private static readonly string[] Accessibilities = ["public", InternalKeyword, $"protected {InternalKeyword}"];

    /// <summary>The accessor shapes the analyzer reports: no setter, an expression body, a getter body and each hidden setter.</summary>
    private static readonly string[] Shapes =
    [
        "{ get; }",
        "=> default!;",
        "{ get { return null; } }",
        "{ get; private set; }",
        "{ get; private protected set; }",
        "{ get; protected set; }",
        "{ get; private init; }",
    ];

    /// <summary>Every code action leaves the getter and the rest of the file as written, compiles, and clears the diagnostic.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task FixClearsDiagnosticAndKeepsCode() =>
        Gen.Select(Gen.Int[0, AccessCount - 1], Gen.Int[0, Shapes.Length - 1], Gen.Int[0, 1])
            .Where(static combination => combination.Item1 != InternalAccess || combination.Item2 != ProtectedSetterShape)
            .SampleAsync(static async (access, shape, action) =>
            {
                var property = $"        [DependencyInjectionProperty]\n        {Accessibilities[access]} IService Service {Shapes[shape]}";
                var source = $"{Prefix}{property}{Suffix}";

                var fixedSource = await CodeFixTestHelper.ApplyCodeFixAsync<Analyzers.PropertyAnalyzer, PropertyCodeFixProvider>(source, action);

                await Assert.That(fixedSource).StartsWith(Prefix);
                await Assert.That(fixedSource).EndsWith(Suffix);
                await Assert.That(AnalyzerTestHelper.CountCompilerErrors(source)).IsEqualTo(0);
                await Assert.That(await AnalyzerTestHelper.GetDiagnosticsAsync<Analyzers.PropertyAnalyzer>(fixedSource)).IsEmpty();

                // A getter with a body gets a bodiless setter, which the user must finish; only auto properties compile as fixed.
                if (shape is not (ExpressionBodyShape or GetterBodyShape))
                {
                    await Assert.That(AnalyzerTestHelper.CountCompilerErrors(fixedSource)).IsEqualTo(0);
                }

                if (Shapes[shape].Contains("default!", StringComparison.Ordinal))
                {
                    await Assert.That(fixedSource).Contains("get => default!;");
                }

                if (Shapes[shape].Contains("return null;", StringComparison.Ordinal))
                {
                    await Assert.That(fixedSource).Contains("get { return null; }");
                }
            });

    /// <summary>The setter modifier is empty when the property already has it or a public setter would be more accessible than an internal property, else exactly the requested token.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task BuildSetterModifiersMatchesModel() =>
        Gen.Select(Gen.OneOf(["public", InternalKeyword, $"protected {InternalKeyword}", "private", "protected", "private protected"]), Gen.Bool)
            .SampleAsync(static async (modifiers, requestPublic) =>
            {
                var property = (PropertyDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration($"{modifiers} int P {{ get; }}")!;
                var requested = requestPublic ? SyntaxKind.PublicKeyword : SyntaxKind.InternalKeyword;
                var keyword = requestPublic ? "public" : InternalKeyword;

                var tokens = PropertyCodeFixProvider.BuildSetterModifiers(property, requested);

                var hasKeyword = Array.IndexOf(modifiers.Split(' '), keyword) >= 0;
                var isInternal = modifiers.Contains(InternalKeyword, StringComparison.Ordinal);
                var expectEmpty = hasKeyword || (requestPublic && isInternal);
                await Assert.That(tokens.Count).IsEqualTo(expectEmpty ? 0 : 1);
                if (!expectEmpty)
                {
                    await Assert.That(tokens[0].IsKind(requested)).IsTrue();
                }
            });
}
