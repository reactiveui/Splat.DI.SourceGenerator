// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.CodeAnalysis;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>Property tests that incremental runs match fresh runs and that edits which change nothing reuse the cache.</summary>
public sealed partial class GeneratorTests
{
    /// <summary>The kind of edit that adds a blank line above the program.</summary>
    private const int AddBlankLine = 0;

    /// <summary>The kind of edit that replaces the program with another.</summary>
    private const int ReplaceProgram = 1;

    /// <summary>The kind of edit that adds a comment below the program.</summary>
    private const int AppendComment = 2;

    /// <summary>The number of kinds of edit.</summary>
    private const int EditKinds = 3;

    /// <summary>The most edits in a sequence.</summary>
    private const int MaxEdits = 5;

    /// <summary>Generates a first program and a sequence of edits, each with the program it may switch to.</summary>
    private static readonly Gen<(RegistrationProgram First, (int Kind, RegistrationProgram Program)[] Edits)> EditSequences =
        Gen.Select(
            RegistrationProgram.Programs,
            Gen.Select(Gen.Int[0, EditKinds - 1], RegistrationProgram.Programs).Array[1, MaxEdits]);

    /// <summary>After any edits the incremental output equals a fresh run; edits that change no registration reuse the cache; the marker and registrations files are added as expected.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task IncrementalRunsMatchFreshRuns() =>
        EditSequences.SampleAsync(static async sequence =>
        {
            var program = sequence.First;
            var prefix = new System.Text.StringBuilder();
            var suffix = new System.Text.StringBuilder();
            Compilation compilation = TestHelper.CreateCompilation(program.ToSource(out _));
            var driver = TestHelper.Run(compilation).Driver;

            foreach (var (kind, replacement) in sequence.Edits)
            {
                _ = kind == AddBlankLine ? prefix.Append('\n') : prefix;
                _ = kind == AppendComment ? suffix.Append("// edited\n") : suffix;
                program = kind == ReplaceProgram ? replacement : program;

                compilation = ReplaceFile(compilation, FirstFile, $"{prefix}{program.ToSource(out _)}{suffix}");
                driver = driver.RunGenerators(compilation);
                if (kind == ReplaceProgram)
                {
                    continue;
                }

                // Nothing a registration is made of changed, so the collected registrations are reused.
                var reasons = OutputReasons(driver.GetRunResult().Results[0], Generator.CollectedRegistrationsStep);
                await Assert.That(reasons).DoesNotContain(IncrementalStepRunReason.Modified);
                await Assert.That(reasons).DoesNotContain(IncrementalStepRunReason.New);
            }

            var incremental = new GeneratorRun(driver, driver.GetRunResult().Results[0], compilation);
            var fresh = TestHelper.Run(compilation);

            await Assert.That(incremental.RegistrationSource()).IsEqualTo(fresh.RegistrationSource());
            await Assert.That(Diagnostics(incremental)).IsEquivalentTo(Diagnostics(fresh));
            await Assert.That(fresh.HintNames()).Contains(Constants.ExtensionMethodFileName);
            await Assert.That(fresh.RegistrationSource() is not null).IsEqualTo(program.Registrations.Length > 0);
        });

    /// <summary>Lists the diagnostics a run reported as text.</summary>
    /// <param name="run">The run.</param>
    /// <returns>The diagnostics.</returns>
    private static List<string> Diagnostics(GeneratorRun run)
    {
        var diagnostics = new List<string>();
        foreach (var diagnostic in run.Result.Diagnostics)
        {
            diagnostics.Add(diagnostic.ToString());
        }

        return diagnostics;
    }
}
