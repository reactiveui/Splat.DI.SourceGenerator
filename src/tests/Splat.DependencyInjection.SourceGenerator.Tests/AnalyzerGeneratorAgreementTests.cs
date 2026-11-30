// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.CodeAnalysis;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>Property tests that the analyzers and the generator agree on which types can be registered.</summary>
public sealed class AnalyzerGeneratorAgreementTests
{
    /// <summary>The constructor diagnostics: several unmarked constructors, several marked, and a marked one that is hidden.</summary>
    private static readonly string[] ConstructorIds = ["SPLATDI001", "SPLATDI003", "SPLATDI004"];

    /// <summary>The property diagnostic: a marked property without an accessible setter.</summary>
    private static readonly string[] PropertyIds = ["SPLATDI002"];

    /// <summary>The diagnostic for a single marked constructor that is hidden.</summary>
    private static readonly string[] HiddenConstructorIds = ["SPLATDI004"];

    /// <summary>The generator keeps a registration only when no analyzer reports a problem, and drops it silently only when no constructor can be called at all.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task GeneratorDropsRegistrationWhenAnalyzersReportOrNothingCanBeCalled() =>
        TypeShape.Shapes.SampleAsync(static async shape =>
        {
            var run = TestHelper.Run(shape.ToSource());
            var diagnostics = await TestHelper.GetAnalyzerDiagnosticsAsync(run.Output);

            var dropped = run.RegistrationSource() is null;
            var reported = Contains(diagnostics, ConstructorIds) || Contains(diagnostics, PropertyIds);

            await Assert.That(reported && !dropped).IsFalse();
            await Assert.That(dropped && !reported && !shape.HasOnlyHiddenConstructors()).IsFalse();
        });

    /// <summary>A registration that is kept and has no analyzer diagnostic produces code that compiles.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task KeptRegistrationWithoutDiagnosticsCompiles() =>
        TypeShape.Shapes.SampleAsync(static async shape =>
        {
            var run = TestHelper.Run(shape.ToSource());
            var diagnostics = await TestHelper.GetAnalyzerDiagnosticsAsync(run.Output);

            if (run.RegistrationSource() is null || Contains(diagnostics, ConstructorIds) || Contains(diagnostics, PropertyIds))
            {
                return;
            }

            await Assert.That(run.Errors()).IsEmpty();
        });

    /// <summary>Constructors and setters share one threshold: the analyzers report a hidden marked constructor or setter exactly when the generator drops it.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task AccessibilityThresholdIsShared() =>
        Gen.Select(Gen.Int[0, TypeShape.AccessCount - 1], Gen.Int[0, TypeShape.SetterCount - 1]).SampleAsync(static async (access, setter) =>
        {
            var shape = new TypeShape(false, [new(access, true, new int[TypeShape.MaxConstructors])], false, false, [], [new(true, setter)]);
            var run = TestHelper.Run(shape.ToSource());
            var diagnostics = await TestHelper.GetAnalyzerDiagnosticsAsync(run.Output);

            await Assert.That(Contains(diagnostics, HiddenConstructorIds)).IsEqualTo(!TypeShape.IsAccessible(access));
            await Assert.That(Contains(diagnostics, PropertyIds)).IsEqualTo(!shape.PropertiesAllowRegistration());
            await Assert.That(run.RegistrationSource() is not null).IsEqualTo(TypeShape.IsAccessible(access) && shape.PropertiesAllowRegistration());
        });

    /// <summary>Tests whether any diagnostic has one of the IDs.</summary>
    /// <param name="diagnostics">The diagnostics.</param>
    /// <param name="ids">The IDs.</param>
    /// <returns><see langword="true"/> when one matches.</returns>
    private static bool Contains(ImmutableArray<Diagnostic> diagnostics, string[] ids)
    {
        foreach (var diagnostic in diagnostics)
        {
            if (Array.IndexOf(ids, diagnostic.Id) >= 0)
            {
                return true;
            }
        }

        return false;
    }
}
