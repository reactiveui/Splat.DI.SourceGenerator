// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>Property tests of the graph diagnostics over random registration programs run through the generator.</summary>
public sealed partial class RegistrationValidatorTests
{
    /// <summary>The prefix of the duplicate registration diagnostics.</summary>
    private const string DuplicateId = "SPLATDI006";

    /// <summary>The prefix of the lazy parameter diagnostics.</summary>
    private const string LazyId = "SPLATDI007";

    /// <summary>The prefix of the circular dependency diagnostics.</summary>
    private const string CycleId = "SPLATDI005";

    /// <summary>The diagnostics a program reports match the documented rules, grouped duplicates then lazies then cycles.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GraphDiagnosticsMatchProgramModel() =>
        RegistrationProgram.Programs.SampleAsync(static async program =>
        {
            var run = TestHelper.Run(program.ToSource(out var firstLine));

            var actual = new List<string>(run.DiagnosticLines(firstLine).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var duplicates = Matching(actual, DuplicateId, sort: false);
            var lazies = Matching(actual, LazyId, sort: false);
            var cycles = Matching(actual, CycleId, sort: true);

            await Assert.That(duplicates.Count + lazies.Count + cycles.Count).IsEqualTo(actual.Count);
            await Assert.That(AreSame(duplicates, RegistrationProgramModel.Duplicates(program))).IsTrue();
            await Assert.That(AreSame(lazies, RegistrationProgramModel.LazyParameters(program))).IsTrue();
            await Assert.That(AreSame(cycles, RegistrationProgramModel.Cycles(program))).IsTrue();

            var grouped = new List<string>(duplicates);
            grouped.AddRange(lazies);
            grouped.AddRange(Matching(actual, CycleId, sort: false));
            await Assert.That(AreSame(grouped, actual)).IsTrue();
        });

    /// <summary>Every diagnostic has a message that formats and names what it is about, and sits on a registration line.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GraphDiagnosticMessagesFormat() =>
        RegistrationProgram.Programs.SampleAsync(static async program =>
        {
            var run = TestHelper.Run(program.ToSource(out var firstLine));

            foreach (var diagnostic in run.Result.Diagnostics)
            {
                var line = diagnostic.Location.GetLineSpan().StartLinePosition.Line - firstLine;
                await Assert.That(line >= 0 && line < program.Registrations.Length).IsTrue();
                await Assert.That(diagnostic.GetMessage()).IsNotEmpty();
                if (diagnostic.Id == DuplicateId)
                {
                    await Assert.That(diagnostic.GetMessage().Contains($"global::T.{RegistrationProgram.ServiceName(program.Registrations[line])}", StringComparison.Ordinal)).IsTrue();
                }
            }
        });

    /// <summary>With distinct services, writing the registrations in reverse reports the same diagnostics, up to report order.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GraphDiagnosticsDoNotDependOnRegistrationOrder() =>
        RegistrationProgram.DistinctPrograms.SampleAsync(static async program =>
        {
            var reversedRegistrations = new ProgramRegistration[program.Registrations.Length];
            for (var i = 0; i < reversedRegistrations.Length; i++)
            {
                reversedRegistrations[i] = program.Registrations[reversedRegistrations.Length - 1 - i];
            }

            var reversed = program with { Registrations = reversedRegistrations };

            var original = Signature(program);
            var other = Signature(reversed);

            await Assert.That(AreSame(original, other)).IsTrue();
        });

    /// <summary>Reduces the diagnostics of a program to the order-free facts: what was reported and about which registration.</summary>
    /// <param name="program">The program.</param>
    /// <returns>The sorted facts.</returns>
    private static List<string> Signature(RegistrationProgram program)
    {
        var run = TestHelper.Run(program.ToSource(out var firstLine));
        var facts = new List<string>();
        foreach (var diagnostic in run.Result.Diagnostics)
        {
            var registration = program.Registrations[diagnostic.Location.GetLineSpan().StartLinePosition.Line - firstLine];
            facts.Add(diagnostic.Id == CycleId
                ? $"{diagnostic.Id}:{RegistrationProgram.ConcreteName(registration)}"
                : $"{diagnostic.Id}:{RegistrationProgram.CallText(registration)}");
        }

        facts.Sort(StringComparer.Ordinal);
        return facts;
    }

    /// <summary>Picks the tokens of one diagnostic ID.</summary>
    /// <param name="tokens">The <c>ID@line</c> tokens.</param>
    /// <param name="id">The ID.</param>
    /// <param name="sort">Whether to sort the result by text.</param>
    /// <returns>The matching tokens.</returns>
    private static List<string> Matching(List<string> tokens, string id, bool sort)
    {
        var matching = new List<string>();
        foreach (var token in tokens)
        {
            if (token.StartsWith(id, StringComparison.Ordinal))
            {
                matching.Add(token);
            }
        }

        if (sort)
        {
            matching.Sort(StringComparer.Ordinal);
        }

        return matching;
    }

    /// <summary>Tests whether two lists hold the same strings in the same order.</summary>
    /// <param name="left">The first list.</param>
    /// <param name="right">The second list.</param>
    /// <returns><see langword="true"/> when they match.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool AreSame(List<string> left, List<string> right) => SameSequence(left, right);
}
