// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.CodeAnalysis.CSharp;
using Splat.DependencyInjection.SourceGenerator.Models;

namespace Splat.DependencyInjection.SourceGenerator.Tests.Models;

/// <summary>Checks value equality and diagnostic positions across different source layouts.</summary>
public sealed partial class LocationInfoTests
{
    /// <summary>Locations compare across parses of a file and round trip its path, text span, and line span.</summary>
    /// <param name="cancellationToken">Cancels parsing and syntax traversal.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task LocationsCompareAcrossTreesAndRoundTrip(CancellationToken cancellationToken) =>
        Gen.Select(Gen.Int[0, 80], Gen.Int[0, 80], Gen.Bool, Gen.Bool, Gen.Const(cancellationToken)).SampleAsync(static async (line, column, multiline, crlf, token) =>
        {
            var newline = crlf ? "\r\n" : "\n";
            var argument = multiline ? $"{newline}1{newline}" : "1";
            var source = $"class C {{ void M() =>{string.Concat(Enumerable.Repeat(newline, line))}{new string(' ', column)}N({argument}); }}";
            var firstTree = CSharpSyntaxTree.ParseText(source, path: FilePath, cancellationToken: token);
            var secondTree = CSharpSyntaxTree.ParseText(source, path: FilePath, cancellationToken: token);
            var first = await TestHelper.FindInvocationAsync(firstTree, "N(", token);
            var second = await TestHelper.FindInvocationAsync(secondTree, "N(", token);
            var info = LocationInfo.From(first);
            var equal = LocationInfo.From(second);
            var roundTrip = info.ToLocation();

            await Assert.That(info).IsEqualTo(equal);
            await Assert.That(info.GetHashCode()).IsEqualTo(equal.GetHashCode());
            await Assert.That(roundTrip.SourceSpan).IsEqualTo(first.Span);
            await Assert.That(roundTrip.GetLineSpan()).IsEqualTo(first.GetLocation().GetLineSpan());
        });
}
