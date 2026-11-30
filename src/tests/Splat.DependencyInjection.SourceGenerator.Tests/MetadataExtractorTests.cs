// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>Property tests of what extraction reads from random type shapes, contracts and modes.</summary>
public sealed class MetadataExtractorTests
{
    /// <summary>The number of ways a contract literal can be written: regular, verbatim and raw.</summary>
    private const int LiteralForms = 3;

    /// <summary>The longest random contract.</summary>
    private const int MaxContract = 12;

    /// <summary>The number of ways a mode and contract can be passed.</summary>
    private const int ArgumentForms = 4;

    /// <summary>The literal form written with doubled quotes.</summary>
    private const int VerbatimForm = 1;

    /// <summary>The literal form written between three or more quotes.</summary>
    private const int RawForm = 2;

    /// <summary>The first argument form that passes a contract before the mode.</summary>
    private const int ContractFirst = 2;

    /// <summary>The arguments of the generated registration that carries a contract: the factory and the contract.</summary>
    private const int ContractCallArguments = 2;

    /// <summary>The fewest quotes around a raw string literal.</summary>
    private const int MinRawQuotes = 3;

    /// <summary>The types a test registration refers to, with static members to pass as a mode.</summary>
    private const string Header = """
        using System;
        using System.Threading;
        using Splat;

        namespace T
        {
            public interface IA { }
            public sealed class A : IA { }
            public static class Keys
            {
                public static readonly LazyThreadSafetyMode ModeField = LazyThreadSafetyMode.None;
                public static LazyThreadSafetyMode ModeProperty => LazyThreadSafetyMode.PublicationOnly;
            }

            public static class Bootstrapper
            {
                public static void Register()
                {
        """;

    /// <summary>The end of the source that <see cref="Header"/> starts.</summary>
    private const string Footer = """
                }
            }
        }
        """;

    /// <summary>Characters that stress literal escaping.</summary>
    private static readonly char[] ContractChars = ['a', 'b', '"', '\\', '{', '}', ' ', '\'', 'é', '日', '0'];

    /// <summary>The fully qualified mode names, in enum order.</summary>
    private static readonly string[] ModeNames =
    [
        "global::System.Threading.LazyThreadSafetyMode.None",
        "global::System.Threading.LazyThreadSafetyMode.PublicationOnly",
        "global::System.Threading.LazyThreadSafetyMode.ExecutionAndPublication",
        "global::T.Keys.ModeField",
        "global::T.Keys.ModeProperty",
    ];

    /// <summary>The mode arguments as written, one for each of <see cref="ModeNames"/>.</summary>
    private static readonly string[] ModeArguments =
    [
        "LazyThreadSafetyMode.None",
        "System.Threading.LazyThreadSafetyMode.PublicationOnly",
        "LazyThreadSafetyMode.ExecutionAndPublication",
        "Keys.ModeField",
        "Keys.ModeProperty",
    ];

    /// <summary>A registration is kept exactly when the model picks a constructor and every marked property can be set, and then its parameters and properties are as declared.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ExtractionMatchesShapeModel() =>
        TypeShape.Shapes.SampleAsync(static async shape =>
        {
            var run = TestHelper.Run(shape.ToSource());
            var kept = shape.ConstructorsAllowRegistration() && shape.PropertiesAllowRegistration();

            await Assert.That(run.RegistrationSource() is not null).IsEqualTo(kept);
            if (!kept)
            {
                return;
            }

            var symbols = WellKnownSymbols.For(run.Output);
            var type = run.Output.GetTypeByMetadataName("T.C")!;
            await Assert.That(MetadataExtractor.TryExtractConstructorParameters(type, symbols, out var parameters)).IsTrue();
            await Assert.That(MetadataExtractor.TryExtractPropertyInjections(type, symbols, out var properties)).IsTrue();

            var selected = shape.Constructors.Length == 0 ? -1 : shape.SelectedConstructor();
            await Assert.That(parameters.Length).IsEqualTo(Math.Max(selected, 0));
            for (var i = 0; i < parameters.Length; i++)
            {
                await Assert.That(ParameterPool.Matches(shape.Constructors[selected].ParameterTypes[i], parameters[i])).IsTrue();
            }

            var names = shape.InjectedPropertyNames();
            await Assert.That(properties.Length).IsEqualTo(names.Count);
            for (var i = 0; i < names.Count; i++)
            {
                await Assert.That(properties[i].PropertyName).IsEqualTo(names[i]);
                await Assert.That(properties[i].TypeFullName).IsEqualTo("global::T.IB");
            }
        });

    /// <summary>A contract written as a regular, verbatim or raw literal is copied as written, compiles, and keeps its value.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ContractLiteralRoundTrips() =>
        Gen.Select(Gen.OneOf(ContractChars).Array[0, MaxContract], Gen.Int[0, LiteralForms - 1]).SampleAsync(static async (chars, form) =>
        {
            var value = new string(chars);
            var literal = Literal(value, form);

            var run = TestHelper.Run(Program($"SplatRegistrations.Register<IA, A>({literal});"));

            await Assert.That(run.RegistrationSource()).Contains($"() => new global::T.A(), {literal});\n");
            await Assert.That(run.Errors()).IsEmpty();
            await Assert.That(ContractValue(run.RegistrationSource()!)).IsEqualTo(value);
        });

    /// <summary>Each mode spelling maps to its qualified name, whether positional or named, alone or after a contract.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ModeArgumentMapsToQualifiedName() =>
        Gen.Select(Gen.Int[0, ModeNames.Length - 1], Gen.Int[0, ArgumentForms - 1]).SampleAsync(static async (mode, form) =>
        {
            var arguments = form switch
            {
                0 => ModeArguments[mode],
                1 => $"mode: {ModeArguments[mode]}",
                ContractFirst => $"\"c\", {ModeArguments[mode]}",
                _ => $"mode: {ModeArguments[mode]}, contract: \"c\"",
            };

            var run = TestHelper.Run(Program($"SplatRegistrations.RegisterLazySingleton<IA, A>({arguments});"));

            var source = run.RegistrationSource()!;
            await Assert.That(source).Contains($"() => new global::T.A(), {ModeNames[mode]});\n");
            await Assert.That(source.Contains("() => lazy0, \"c\");\n", StringComparison.Ordinal)).IsEqualTo(form >= ContractFirst);
            await Assert.That(run.Errors()).IsEmpty();
        });

    /// <summary>The symbols are the same instance for one compilation and a different instance for another.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task WellKnownSymbolsAreCachedPerCompilation()
    {
        var first = TestHelper.CreateCompilation("class A { }");
        var second = TestHelper.CreateCompilation("class A { }");

        await Assert.That(WellKnownSymbols.For(first)).IsSameReferenceAs(WellKnownSymbols.For(first));
        await Assert.That(WellKnownSymbols.For(first)).IsNotSameReferenceAs(WellKnownSymbols.For(second));
    }

    /// <summary>Writes a program with one registration statement.</summary>
    /// <param name="statement">The statement.</param>
    /// <returns>The source.</returns>
    private static string Program(string statement) => $"{Header}\n{statement}\n{Footer}";

    /// <summary>Writes a string as one of the literal forms.</summary>
    /// <param name="value">The value.</param>
    /// <param name="form">0 for regular, 1 for verbatim, 2 for raw.</param>
    /// <returns>The literal.</returns>
    private static string Literal(string value, int form)
    {
        if (form == VerbatimForm)
        {
            return $"@\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        // A raw literal cannot be empty or blank, and cannot start or end with the quote that would join its delimiter.
        if (form == RawForm && !string.IsNullOrWhiteSpace(value) && value[0] != '"' && value[^1] != '"')
        {
            var quotes = new string('"', Math.Max(MinRawQuotes, LongestQuoteRun(value) + 1));
            return $"{quotes}{value}{quotes}";
        }

        return $"\"{value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
    }

    /// <summary>Finds the longest run of quote characters.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The length of the longest run.</returns>
    private static int LongestQuoteRun(string value)
    {
        var longest = 0;
        var run = 0;
        foreach (var character in value)
        {
            run = character == '"' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return longest;
    }

    /// <summary>Reads the value of the contract literal in the generated registration.</summary>
    /// <param name="generated">The generated source.</param>
    /// <returns>The literal's value.</returns>
    private static string ContractValue(string generated)
    {
        var root = CSharpSyntaxTree.ParseText(generated, TestHelper.ParseOptions).GetRoot();
        var value = new StringBuilder();
        foreach (var node in root.DescendantNodes())
        {
            if (node is LiteralExpressionSyntax literal
                && literal.IsKind(SyntaxKind.StringLiteralExpression)
                && literal.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Arguments.Count: ContractCallArguments } })
            {
                _ = value.Append(literal.Token.ValueText);
            }
        }

        return value.ToString();
    }
}
