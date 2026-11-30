// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Splat.DependencyInjection.SourceGenerator.Models;

namespace Splat.DependencyInjection.SourceGenerator.Tests.Models;

/// <summary>Tests the key that controls reuse of diagnostics with a source position.</summary>
public sealed class RegistrationSiteTests
{
    /// <summary>Both the registration and its location matter, even if only one of them changes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task EqualityUsesRegistrationAndLocation() =>
        Gen.Select(RegistrationSiteGenerators.Registration, Gen.Int[0, 80]).SampleAsync(static async (registration, line) =>
        {
            var location = RegistrationSiteGenerators.CreateLocation(line);
            var site = new RegistrationSite(registration, location);
            var equal = new RegistrationSite(registration with { }, RegistrationSiteGenerators.CreateLocation(line));
            var moved = site with { Location = RegistrationSiteGenerators.CreateLocation(line + 1) };
            var different = site with { Registration = registration with { ConcreteTypeFullName = "global::T.Other" } };

            await Assert.That(site).IsEqualTo(equal);
            await Assert.That(site.GetHashCode()).IsEqualTo(equal.GetHashCode());
            await Assert.That(site).IsNotEqualTo(moved);
            await Assert.That(site).IsNotEqualTo(different);
        });
}
