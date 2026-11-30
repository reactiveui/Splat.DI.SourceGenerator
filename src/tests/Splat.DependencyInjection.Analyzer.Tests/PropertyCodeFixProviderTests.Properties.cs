// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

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

    /// <summary>The index of the internal property accessibility.</summary>
    private const int InternalAccess = 1;

    /// <summary>The keyword for internal accessibility.</summary>
    private const string InternalKeyword = "internal";

    /// <summary>The text before the property of the generated class, which the fix must leave alone.</summary>
    private static readonly string Prefix = """
        using Splat;

        namespace Test
        {
            public class TestClass
            {
                private int _splatValue_Service;

        """.ReplaceLineEndings();

    /// <summary>The text after the property of the generated class, which the fix must leave alone.</summary>
    private static readonly string Suffix = """

                public static (int First, int Next) Read(int value)
                {
                    var instance = new TestClass { _splatValue_Service = value };
                    var first = instance.Service;
                    instance._splatValue_Service++;
                    return (first, instance.Service);
                }
            }
        }
        """.ReplaceLineEndings();

    /// <summary>The accessibility keywords of the property.</summary>
    private static readonly string[] Accessibilities = ["public", InternalKeyword, $"protected {InternalKeyword}"];

    /// <summary>The accessor shapes the analyzer reports: no setter, an expression body, a getter body and each hidden setter.</summary>
    private static readonly (string Accessors, bool HasComputedGetterOnly, bool AllowsInternalProperty)[] Shapes =
    [
        ("{ get; }", false, true),
        ("=> _splatValue_Service * 2;", true, true),
        ("{ get { return _splatValue_Service + 3; } }", true, true),
        ("{ get => _splatValue_Service - 8; }", true, true),
        ("{ get => _splatValue_Service; private set => _splatValue_Service = value + 4; }", false, true),
        ("{ get { return _splatValue_Service - 5; } private protected set { _splatValue_Service = value; } }", false, true),
        ("{ get => _splatValue_Service + 6; protected set { _splatValue_Service = value; } }", false, false),
        ("{ get { return _splatValue_Service + 7; } private init { _splatValue_Service = value; } }", false, true),
    ];

    /// <summary>Every code action leaves the getter and the rest of the file as written, compiles, and clears the diagnostic.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task FixClearsDiagnosticAndKeepsCode(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, AccessCount - 1], Gen.Int[0, 1], Gen.Int[-1000, 1000], Gen.Const(cancellationToken))
            .SampleAsync(
                static async (access, action, value, token) =>
                {
                    foreach (var (accessors, hasComputedGetterOnly, allowsInternalProperty) in Shapes)
                    {
                        if (access == InternalAccess && !allowsInternalProperty)
                        {
                            continue;
                        }

                        var decorations = "        /// <summary>Gets the service.</summary>\n        [DependencyInjectionProperty]\n        [System.Obsolete(\"Example\")]".ReplaceLineEndings();
                        var property = $"{decorations}{Environment.NewLine}        {Accessibilities[access]} int Service {accessors}";
                        var source = $"{Prefix}{property}{Suffix}";
                        var fixedSource = await CodeFixTestHelper.ApplyCodeFixAsync<Analyzers.PropertyAnalyzer, PropertyCodeFixProvider>(source, action, token);

                        await Assert.That(fixedSource).StartsWith(Prefix);
                        await Assert.That(fixedSource).EndsWith(Suffix);
                        await Assert.That(fixedSource).Contains(decorations);
                        await Assert.That(await AnalyzerTestHelper.GetDiagnosticsAsync<Analyzers.PropertyAnalyzer>(fixedSource, token)).IsEmpty();
                        await AnalyzerTestHelper.CompareGetterResultsAsync(source, fixedSource, value, hasComputedGetterOnly, token);
                    }
                },
                iter: 6);

    /// <summary>The setter modifier is empty when the property already has it or a public setter would be more accessible than an internal property, else exactly the requested token.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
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
