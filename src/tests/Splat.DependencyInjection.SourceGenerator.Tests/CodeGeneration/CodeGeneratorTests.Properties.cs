// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Splat.DependencyInjection.SourceGenerator.CodeGeneration;
using Splat.DependencyInjection.SourceGenerator.Models;

namespace Splat.DependencyInjection.SourceGenerator.Tests.CodeGeneration;

/// <summary>Property tests of the structure of the code <see cref="CodeGenerator"/> writes for random registrations.</summary>
public sealed partial class CodeGeneratorTests
{
    /// <summary>The most registrations a generated file holds.</summary>
    private const int MaxRegistrations = 8;

    /// <summary>The most constructor parameters a registration takes.</summary>
    private const int MaxParameters = 4;

    /// <summary>The most injected properties a registration has.</summary>
    private const int MaxProperties = 3;

    /// <summary>The number of contract spellings: none and two literals.</summary>
    private const int ContractChoices = 3;

    /// <summary>The number of lazy mode spellings: none and the three modes.</summary>
    private const int ModeChoices = 4;

    /// <summary>The times a lazy local is named: its declaration and the two registrations that read it.</summary>
    private const int LazyMentions = 3;

    /// <summary>The registrations that read a lazy local.</summary>
    private const int LazyReferences = 2;

    /// <summary>The spaces of one indentation level.</summary>
    private const int IndentWidth = 4;

    /// <summary>The declaration of the partial method the generated body implements, which Splat's marker source declares in a real build.</summary>
    private const string PartialMethodDeclaration =
        "namespace Splat { internal static partial class SplatRegistrations { static partial void SetupIOCInternal(Splat.IDependencyResolver resolver); } }";

    /// <summary>The contract spellings, indexed from one; zero means no contract.</summary>
    private static readonly string[] ContractTexts = [string.Empty, "\"a\"", "\"b c\""];

    /// <summary>The lazy mode spellings, indexed from one; zero means none.</summary>
    private static readonly string[] ModeTexts =
    [
        string.Empty,
        "global::System.Threading.LazyThreadSafetyMode.None",
        "global::System.Threading.LazyThreadSafetyMode.PublicationOnly",
        "global::System.Threading.LazyThreadSafetyMode.ExecutionAndPublication",
    ];

    /// <summary>Registrations numbered from zero, each of <c>global::T.I{n}</c> built as <c>global::T.C{n}</c>, depending on the others.</summary>
    private static readonly Gen<RegistrationInfo[]> RegistrationSets =
        Gen.Int[0, MaxRegistrations].SelectMany(static count =>
            count == 0
                ? Gen.Const(Array.Empty<RegistrationInfo>())
                : Gen.Select(
                    Gen.Bool,
                    Gen.Select(Gen.Int[0, 2], Gen.Int[0, count - 1]).Array[0, MaxParameters],
                    Gen.Int[0, count - 1].Array[0, MaxProperties],
                    Gen.Int[0, ContractChoices - 1],
                    Gen.Int[0, ModeChoices - 1])
                .Array[count]
                .Select(ToRegistrations));

    /// <summary>The generated file parses without syntax errors and compiles against Splat with its dependencies declared.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedCodeParsesAndCompiles() =>
        RegistrationSets.SampleAsync(static async registrations =>
        {
            var generated = CodeGenerator.Generate([.. registrations]);

            var tree = CSharpSyntaxTree.ParseText(generated, TestHelper.ParseOptions);
            foreach (var syntaxDiagnostic in tree.GetDiagnostics())
            {
                await Assert.That(syntaxDiagnostic.Id).IsEqualTo(string.Empty);
            }

            var compilation = TestHelper.CreateCompilation([DeclareTypes(registrations), PartialMethodDeclaration, generated]);
            foreach (var diagnostic in compilation.GetDiagnostics())
            {
                await Assert.That(diagnostic.Severity).IsNotEqualTo(DiagnosticSeverity.Error);
            }
        });

    /// <summary>Every line ends with a line feed alone, has no trailing space, is indented by whole levels, and braces balance.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratedLayoutIsRegular() =>
        RegistrationSets.SampleAsync(static async registrations =>
        {
            var generated = CodeGenerator.Generate([.. registrations]);

            await Assert.That(generated).DoesNotContain("\r");
            await Assert.That(generated).EndsWith("\n");
            var open = 0;
            var close = 0;
            foreach (var line in generated.Split('\n')[..^1])
            {
                var trimmed = line.TrimStart(' ');
                await Assert.That((line.Length - trimmed.Length) % IndentWidth).IsEqualTo(0);
                await Assert.That(line).DoesNotEndWith(" ");
                open += Count(line, "{");
                close += Count(line, "}");
            }

            await Assert.That(open).IsEqualTo(close);
        });

    /// <summary>Transients come first then lazy singletons, each kind in source order, with two extra registrations per lazy and its locals numbered in order.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RegistrationsAreOrderedAndCounted() =>
        RegistrationSets.SampleAsync(static async registrations =>
        {
            var generated = CodeGenerator.Generate([.. registrations]);

            var ordered = Emitted(registrations);
            var lazies = 0;
            var lastPosition = -1;
            foreach (var registration in ordered)
            {
                var position = generated.IndexOf($"new {registration.ConcreteTypeFullName}(", lastPosition + 1, StringComparison.Ordinal);
                await Assert.That(position).IsGreaterThan(lastPosition);
                lastPosition = position;
                lazies += registration.Kind == RegistrationKind.LazySingleton ? 1 : 0;
            }

            await Assert.That(Count(generated, "resolver.Register<")).IsEqualTo(ordered.Count + lazies);
            for (var i = 0; i < lazies; i++)
            {
                await Assert.That(CountWord(generated, $"lazy{i}")).IsEqualTo(LazyMentions);
                await Assert.That(Count(generated, $"var lazy{i} = new ")).IsEqualTo(1);
                await Assert.That(Count(generated, $"=> lazy{i}")).IsEqualTo(LazyReferences);
            }

            await Assert.That(CountWord(generated, $"lazy{lazies}")).IsEqualTo(0);
        });

    /// <summary>The throw helper exists exactly when something is resolved, every guarded resolution repeats its type, and collections use the inner type in order.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ResolutionsMatchDependencyModel() =>
        RegistrationSets.SampleAsync(static async registrations =>
        {
            var generated = CodeGenerator.Generate([.. registrations]);

            var guarded = 0;
            var collections = new List<string>();
            foreach (var registration in Emitted(registrations))
            {
                guarded += registration.PropertyInjections.Length;
                for (var i = 0; i < registration.ConstructorParameters.Length; i++)
                {
                    var parameter = registration.ConstructorParameters[i];
                    if (parameter.Kind == DependencyKind.Collection)
                    {
                        collections.Add(parameter.InnerTypeFullName!);
                    }
                    else
                    {
                        guarded++;
                    }
                }
            }

            await Assert.That(generated.Contains($"{CodeGenerator.ThrowNotRegistered}<T>(", StringComparison.Ordinal)).IsEqualTo(guarded > 0);
            await Assert.That(CountRepeatedGuards(generated)).IsEqualTo(guarded);
            await Assert.That(Count(generated, $"{CodeGenerator.ThrowNotRegistered}<") - (guarded > 0 ? 1 : 0)).IsEqualTo(guarded);

            var actual = TypeArguments(generated, "resolver.GetServices<", ">()");
            await Assert.That(actual.Count).IsEqualTo(collections.Count);
            for (var i = 0; i < collections.Count; i++)
            {
                await Assert.That(actual[i]).IsEqualTo(collections[i]);
            }
        });

    /// <summary>A registration with nothing to resolve is written on one line, with its contract or mode as the trailing argument.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task ParameterlessRegistrationsAreOneLine() =>
        RegistrationSets.SampleAsync(static async registrations =>
        {
            var generated = CodeGenerator.Generate([.. registrations]);

            var lazyIndex = 0;
            foreach (var registration in Emitted(registrations))
            {
                var contract = registration.ContractValue is null ? string.Empty : $", {registration.ContractValue}";
                if (registration.Kind == RegistrationKind.LazySingleton)
                {
                    var mode = registration.LazyThreadSafetyMode is null ? string.Empty : $", {registration.LazyThreadSafetyMode}";
                    if (registration.ConstructorParameters.Length + registration.PropertyInjections.Length == 0)
                    {
                        var lazyType = $"global::System.Lazy<{registration.InterfaceTypeFullName}>";
                        await Assert.That(generated).Contains($"var lazy{lazyIndex} = new {lazyType}(() => new {registration.ConcreteTypeFullName}(){mode});\n");
                    }

                    await Assert.That(generated).Contains($"resolver.Register<global::System.Lazy<{registration.InterfaceTypeFullName}>>(() => lazy{lazyIndex}{contract});\n");
                    await Assert.That(generated).Contains($"resolver.Register<{registration.InterfaceTypeFullName}>(() => lazy{lazyIndex}.Value{contract});\n");
                    lazyIndex++;
                }
                else if (registration.ConstructorParameters.Length + registration.PropertyInjections.Length == 0)
                {
                    await Assert.That(generated).Contains($"resolver.Register<{registration.InterfaceTypeFullName}>(() => new {registration.ConcreteTypeFullName}(){contract});\n");
                }
            }
        });

    /// <summary>Generating the same input twice gives the same text, even with other input generated between, so the pooled builder leaks nothing.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GenerateIsDeterministicWithReusedBuilder() =>
        Gen.Select(RegistrationSets, RegistrationSets).SampleAsync(static async (first, second) =>
        {
            var before = CodeGenerator.Generate([.. first]);
            _ = CodeGenerator.Generate([.. second]);
            var after = CodeGenerator.Generate([.. first]);

            await Assert.That(after).IsEqualTo(before);
        });

    /// <summary>Counts the guarded resolutions that name the same type in the lookup and in the exception.</summary>
    /// <param name="text">The generated source.</param>
    /// <returns>The number of such resolutions.</returns>
    private static int CountRepeatedGuards(string text)
    {
        const string open = "resolver.GetService<";
        const string between = $">() ?? {CodeGenerator.ThrowNotRegistered}<";
        var count = 0;
        var position = text.IndexOf(open, StringComparison.Ordinal);
        while (position >= 0)
        {
            var start = position + open.Length;
            var end = text.IndexOf(between, start, StringComparison.Ordinal);
            var type = text[start..end];
            var repeated = $"{type}>(\"{type}\")";
            count += string.CompareOrdinal(text, end + between.Length, repeated, 0, repeated.Length) == 0 ? 1 : 0;
            position = text.IndexOf(open, end, StringComparison.Ordinal);
        }

        return count;
    }

    /// <summary>Lists the text between each occurrence of a prefix and the next suffix.</summary>
    /// <param name="text">The text to search.</param>
    /// <param name="prefix">The text before each item.</param>
    /// <param name="suffix">The text after each item.</param>
    /// <returns>The items in order.</returns>
    private static List<string> TypeArguments(string text, string prefix, string suffix)
    {
        var items = new List<string>();
        var position = text.IndexOf(prefix, StringComparison.Ordinal);
        while (position >= 0)
        {
            var start = position + prefix.Length;
            var end = text.IndexOf(suffix, start, StringComparison.Ordinal);
            items.Add(text[start..end]);
            position = text.IndexOf(prefix, end, StringComparison.Ordinal);
        }

        return items;
    }

    /// <summary>Counts the occurrences of a word that are not part of a longer identifier.</summary>
    /// <param name="text">The text to search.</param>
    /// <param name="word">The word.</param>
    /// <returns>The number of whole word occurrences.</returns>
    private static int CountWord(string text, string word)
    {
        var count = 0;
        var position = text.IndexOf(word, StringComparison.Ordinal);
        while (position >= 0)
        {
            var after = position + word.Length;
            var startsWord = position == 0 || !char.IsLetterOrDigit(text[position - 1]);
            var endsWord = after == text.Length || !char.IsLetterOrDigit(text[after]);
            count += startsWord && endsWord ? 1 : 0;
            position = text.IndexOf(word, after, StringComparison.Ordinal);
        }

        return count;
    }

    /// <summary>Counts the non-overlapping occurrences of a text.</summary>
    /// <param name="text">The text to search.</param>
    /// <param name="value">The text to count.</param>
    /// <returns>The number of occurrences.</returns>
    private static int Count(string text, string value)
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

    /// <summary>Lists the registrations in the order they are written: transients, then lazy singletons.</summary>
    /// <param name="registrations">The registrations in source order.</param>
    /// <returns>The registrations in written order.</returns>
    private static List<RegistrationInfo> Emitted(RegistrationInfo[] registrations)
    {
        var ordered = new List<RegistrationInfo>();
        foreach (var registration in registrations)
        {
            if (registration.Kind == RegistrationKind.Transient)
            {
                ordered.Add(registration);
            }
        }

        foreach (var registration in registrations)
        {
            if (registration.Kind == RegistrationKind.LazySingleton)
            {
                ordered.Add(registration);
            }
        }

        return ordered;
    }

    /// <summary>Turns generated specs into registrations numbered by position.</summary>
    /// <param name="specs">The kind, parameters, properties, contract and mode of each registration.</param>
    /// <returns>The registrations.</returns>
    private static RegistrationInfo[] ToRegistrations(
        (bool Lazy, (int Kind, int Type)[] Parameters, int[] Properties, int Contract, int Mode)[] specs)
    {
        var registrations = new RegistrationInfo[specs.Length];
        for (var i = 0; i < specs.Length; i++)
        {
            var spec = specs[i];
            var parameters = new ConstructorParameter[spec.Parameters.Length];
            for (var p = 0; p < parameters.Length; p++)
            {
                parameters[p] = RegistrationSiteGenerators.CreateParameter(spec.Parameters[p].Kind, $"global::T.I{spec.Parameters[p].Type}");
            }

            var properties = new PropertyInjection[spec.Properties.Length];
            for (var p = 0; p < properties.Length; p++)
            {
                properties[p] = new($"P{p}", $"global::T.I{spec.Properties[p]}");
            }

            registrations[i] = new(
                spec.Lazy ? RegistrationKind.LazySingleton : RegistrationKind.Transient,
                $"global::T.I{i}",
                $"global::T.C{i}",
                new(parameters),
                new(properties),
                spec.Contract == 0 ? null : ContractTexts[spec.Contract],
                spec.Lazy && spec.Mode != 0 ? ModeTexts[spec.Mode] : null);
        }

        return registrations;
    }

    /// <summary>Declares the interfaces and classes the registrations refer to, with constructors and properties that fit.</summary>
    /// <param name="registrations">The registrations.</param>
    /// <returns>The source.</returns>
    private static string DeclareTypes(RegistrationInfo[] registrations)
    {
        var source = new StringBuilder("namespace T\n{\n");
        for (var i = 0; i < registrations.Length; i++)
        {
            var registration = registrations[i];
            _ = source.Append($"    public interface I{i} {{ }}\n    public class C{i} : I{i}\n    {{\n        public C{i}(");
            for (var p = 0; p < registration.ConstructorParameters.Length; p++)
            {
                _ = (p == 0 ? source : source.Append(", ")).Append(registration.ConstructorParameters[p].TypeFullName).Append(" p").Append(p);
            }

            _ = source.Append(") { }\n");
            for (var p = 0; p < registration.PropertyInjections.Length; p++)
            {
                var property = registration.PropertyInjections[p];
                _ = source.Append("        public ").Append(property.TypeFullName).Append(' ').Append(property.PropertyName).Append(" { get; set; }\n");
            }

            _ = source.Append("    }\n");
        }

        return source.Append("}\n").ToString();
    }
}
