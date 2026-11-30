// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace Splat.DependencyInjection.Analyzer.Tests;

/// <summary>Property tests of the setter diagnostic over random property accessibilities and accessor shapes.</summary>
public partial class PropertyAnalyzerTests
{
    /// <summary>The index of the first accessor shape that has an explicit setter modifier, which only a public property can use.</summary>
    private const int FirstModifiedSetter = 3;

    /// <summary>The property accessibilities: public, internal, protected internal and private, indexed from zero.</summary>
    private static readonly string[] Accessibilities = ["public", "internal", "protected internal", "private"];

    /// <summary>Whether each property accessibility is internal or more accessible.</summary>
    private static readonly bool[] AccessibilityIsVisible = [true, true, true, false];

    /// <summary>The accessor shapes: no setter, an expression body, a public setter, then each setter modifier and an init.</summary>
    private static readonly string[] Shapes =
    [
        "{ get; }",
        "=> default!;",
        "{ get; set; }",
        "{ get; private set; }",
        "{ get; protected set; }",
        "{ get; internal set; }",
        "{ get; protected internal set; }",
        "{ get; private protected set; }",
        "{ get; private init; }",
        "{ get; init; }",
    ];

    /// <summary>Whether the setter each shape declares is internal or more accessible when the property is public; the first two have no setter.</summary>
    private static readonly bool[] SetterIsVisible = [false, false, true, false, false, true, true, false, false, true];

    /// <summary>A marked property is reported exactly when it has no setter or one below internal; an unmarked property never is.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ReportsExactlyWhenSetterIsHidden() =>
        Gen.Select(Gen.Int[0, Accessibilities.Length - 1], Gen.Int[0, Shapes.Length - 1], Gen.Bool)
            .Where(static combination => combination.Item1 == 0 || combination.Item2 < FirstModifiedSetter)
            .SampleAsync(static async (access, shape, marked) =>
            {
                var attribute = marked ? "[DependencyInjectionProperty] " : string.Empty;
                var property = $"{attribute}{Accessibilities[access]} IService Service {Shapes[shape]}";
                var source = $"using Splat;\n\nnamespace Test\n{{\n    public class TestClass\n    {{\n        {property}\n    }}\n\n    public interface IService {{ }}\n}}\n";

                var diagnostics = await AnalyzerTestHelper.GetDiagnosticsAsync<Analyzers.PropertyAnalyzer>(source);

                // Without a setter modifier the setter has the property's own accessibility.
                var hasSetter = shape > 1;
                var visible = shape < FirstModifiedSetter ? AccessibilityIsVisible[access] : SetterIsVisible[shape];
                var expected = marked && (!hasSetter || !visible);
                await Assert.That(diagnostics.Length).IsEqualTo(expected ? 1 : 0);
            });
}
