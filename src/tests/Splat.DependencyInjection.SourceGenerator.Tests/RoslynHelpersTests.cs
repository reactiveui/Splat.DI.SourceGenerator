// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>Property tests of the syntax predicate and string helpers, fed spellings and text the library does not control.</summary>
public sealed class RoslynHelpersTests
{
    /// <summary>The most type arguments or arguments a generated call has.</summary>
    private const int MaxParts = 3;

    /// <summary>The most arguments a marker takes.</summary>
    private const int MarkerArguments = 2;

    /// <summary>The longest random text.</summary>
    private const int MaxText = 60;

    /// <summary>The conditional access receiver, whose call is never a marker call.</summary>
    private const string ConditionalReceiver = "a?.";

    /// <summary>The name of the class the markers are declared on, fully qualified.</summary>
    private const string MarkerClass = "global::Splat.SplatRegistrations.";

    /// <summary>A program whose every prefix is a hostile, truncated input.</summary>
    private const string Program = "using R = Splat.SplatRegistrations; class C { void M() { R.Register<IA, A>(\"c\"); SplatRegistrations.RegisterLazySingleton<A>(); a?.Register<T>(); } }";

    /// <summary>The ways a call can be reached.</summary>
    private static readonly string[] Receivers =
        [string.Empty, "SplatRegistrations.", "Splat.SplatRegistrations.", "global::Splat.SplatRegistrations.", "R.", "resolver.", ConditionalReceiver];

    /// <summary>Method names, including the markers, other methods and case variants.</summary>
    private static readonly string[] Names = ["Register", "RegisterLazySingleton", "RegisterConstant", "Other", "register", "REGISTER", "RegisterLazy"];

    /// <summary>Arguments, including each kind of anonymous function and named arguments.</summary>
    private static readonly string[] Arguments =
        ["1", "\"a\"", "x", "() => 1", "delegate { }", "contract: \"a\"", "(a) => a", "async () => { }", "x => x", "default", "typeof(int)"];

    /// <summary>Whether each entry of <see cref="Arguments"/> is an anonymous function.</summary>
    private static readonly bool[] IsAnonymous = [false, false, false, true, true, false, true, true, true, false, false];

    /// <summary>Pieces that make hostile source when joined at random.</summary>
    private static readonly string[] Tokens =
        ["Register", "RegisterLazySingleton", "<", ">", "(", ")", "T", ",", ".", "?", "=>", "{", "}", "SplatRegistrations", "x", " ", "::", "global", "[", "]", "\"", "//", "@"];

    /// <summary>The marker method with a contract and a mode, whose parameters are bound by name.</summary>
    private static readonly IMethodSymbol LazyMarker = FindLazyMarker();

    /// <summary>Generates a call from the grammar of receivers, names, type arguments and arguments.</summary>
    private static readonly Gen<(string Receiver, string Name, int TypeArguments, int[] Arguments)> Calls =
        Gen.Select(
            Gen.OneOf([.. Receivers]),
            Gen.OneOf([.. Names]),
            Gen.Int[0, MaxParts],
            Gen.Int[0, Arguments.Length - 1].Array[0, MaxParts]);

    /// <summary>Generates source text from random printable characters or from random pieces of C# syntax.</summary>
    private static readonly Gen<string> HostileText =
        Gen.OneOf(
            Gen.Char[' ', '~'].Array[0, MaxText].Select(static chars => new string(chars)),
            Gen.OneOf([.. Tokens]).Array[0, MaxText].Select(string.Concat<string>));

    /// <summary>The predicate accepts exactly a marker name with one or two type arguments, at most two arguments, none anonymous, reached by name or member access.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task IsRegistrationInvocationMatchesGrammarModel() =>
        Calls.SampleAsync(static async call =>
        {
            var invocation = FirstInvocation(SyntaxFactory.ParseExpression(CallText(call.Receiver, call.Name, call.TypeArguments, call.Arguments)));

            var anonymous = false;
            foreach (var argument in call.Arguments)
            {
                anonymous |= IsAnonymous[argument];
            }

            var expected = call.Receiver != ConditionalReceiver
                && (call.Name is "Register" or "RegisterLazySingleton")
                && call.TypeArguments is >= 1 and <= MarkerArguments
                && call.Arguments.Length <= MarkerArguments
                && !anonymous;

            await Assert.That(RoslynHelpers.IsRegistrationInvocation(invocation!)).IsEqualTo(expected);
        });

    /// <summary>The predicate never throws over any node of random or truncated source, and says false for every node that is not a call.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task IsRegistrationInvocationSurvivesHostileSource() =>
        Gen.Select(HostileText, Gen.Int[0, Program.Length]).SampleAsync(static async (text, cut) =>
        {
            foreach (var source in new[] { text, Program[..cut] })
            {
                var root = await CSharpSyntaxTree.ParseText(source, TestHelper.ParseOptions).GetRootAsync();
                foreach (var node in root.DescendantNodesAndSelf())
                {
                    var accepted = RoslynHelpers.IsRegistrationInvocation(node);
                    await Assert.That(accepted && node is not InvocationExpressionSyntax).IsFalse();
                }
            }
        });

    /// <summary>A receiver spelled as the marker class, alone or qualified, is accepted without binding.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RegistrationsReceiverAcceptsClassNameFromSyntax() =>
        Gen.Char['a', 'z'].Array[1, MaxParts].Array[0, MaxParts].SampleAsync(static async qualifiers =>
        {
            var text = new System.Text.StringBuilder();
            foreach (var qualifier in qualifiers)
            {
                _ = text.Append("n_").Append(new string(qualifier)).Append('.');
            }

            var receiver = SyntaxFactory.ParseExpression(text.Append(Constants.ClassName).ToString());
            var unrelated = TestHelper.CreateCompilation("class Unrelated { }");
            var model = unrelated.GetSemanticModel(unrelated.SyntaxTrees[0]);

            await Assert.That(MetadataExtractor.IsRegistrationsReceiver(receiver, model, CancellationToken.None)).IsTrue();
        });

    /// <summary>The type argument is recovered from a name built around any text, including text with angle brackets.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task TypeArgumentNameRecoversInnerText() =>
        Gen.Select(
            Gen.OneOf(Gen.String, Gen.OneOf('<', '>', 'a').Array[0, MaxText].Select(static chars => new string(chars))),
            Gen.Bool).SampleAsync(static async (inner, lazy) =>
        {
            var prefix = lazy ? "global::System.Lazy<" : "global::System.Collections.Generic.IEnumerable<";

            await Assert.That(MetadataExtractor.TypeArgumentName($"{prefix}{inner}>", prefix.Length)).IsEqualTo(inner);
        });

    /// <summary>The parameter name is the argument's own name when it has one, otherwise the parameter at its position.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GetParameterNameMatchesNamedOrPositionalModel() =>
        Gen.Bool.Array[1, MarkerArguments].SampleAsync(static async named =>
        {
            for (var position = 0; position < named.Length; position++)
            {
                var written = named[position] ? $"mode{position}: v" : "v";
                var argument = SyntaxFactory.ParseExpression($"M({written})") is InvocationExpressionSyntax call ? call.ArgumentList.Arguments[0] : null;

                var expected = named[position] ? $"mode{position}" : LazyMarker.Parameters[position].Name;

                await Assert.That(RoslynHelpers.GetParameterName(argument!, LazyMarker, position)).IsEqualTo(expected);
            }
        });

    /// <summary>The qualified invocation is the marker class, the name with its type arguments and the argument list, whatever the receiver was.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task FullyQualifiedInvocationIgnoresReceiver() =>
        Calls.Where(static call => call.Receiver != ConditionalReceiver).SampleAsync(static async call =>
        {
            var text = CallText(call.Receiver, "Register", MarkerArguments, call.Arguments);
            var invocation = FirstInvocation(SyntaxFactory.ParseExpression(text));
            var name = invocation!.Expression is MemberAccessExpressionSyntax memberAccess ? memberAccess.Name.ToString() : invocation.Expression.ToString();

            var qualified = RoslynHelpers.GetFullyQualifiedMethodInvocation(LazyMarker, invocation);

            await Assert.That(qualified).IsEqualTo($"{MarkerClass}{name}{invocation.ArgumentList}");
        });

    /// <summary>Writes a call as source text.</summary>
    /// <param name="receiver">The text before the name.</param>
    /// <param name="name">The method name.</param>
    /// <param name="typeArguments">How many type arguments to write.</param>
    /// <param name="arguments">The indexes of the arguments in <see cref="Arguments"/>.</param>
    /// <returns>The call.</returns>
    private static string CallText(string receiver, string name, int typeArguments, int[] arguments)
    {
        var types = new List<string>();
        for (var i = 0; i < typeArguments; i++)
        {
            types.Add($"T{i}");
        }

        var values = new List<string>();
        foreach (var argument in arguments)
        {
            values.Add(Arguments[argument]);
        }

        var typeList = typeArguments == 0 ? string.Empty : $"<{string.Join(", ", types)}>";
        return $"{receiver}{name}{typeList}({string.Join(", ", values)})";
    }

    /// <summary>Finds the first call in an expression.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The call, or <see langword="null"/> when there is none.</returns>
    private static InvocationExpressionSyntax? FirstInvocation(SyntaxNode expression)
    {
        foreach (var node in expression.DescendantNodesAndSelf())
        {
            if (node is InvocationExpressionSyntax invocation)
            {
                return invocation;
            }
        }

        return null;
    }

    /// <summary>Finds the lazy singleton marker that takes a contract and a mode.</summary>
    /// <returns>The method symbol.</returns>
    /// <exception cref="InvalidOperationException">The generator's marker source has no such method.</exception>
    private static IMethodSymbol FindLazyMarker()
    {
        var output = TestHelper.Run("class Empty { }").Output;
        var markerClass = output.GetTypeByMetadataName($"{Constants.NamespaceName}.{Constants.ClassName}")!;
        foreach (var member in markerClass.GetMembers(Constants.MethodNameRegisterLazySingleton))
        {
            if (member is IMethodSymbol { TypeParameters.Length: MarkerArguments, Parameters.Length: MarkerArguments } method)
            {
                return method;
            }
        }

        throw new InvalidOperationException("The marker method with a contract and a mode was not found.");
    }
}
