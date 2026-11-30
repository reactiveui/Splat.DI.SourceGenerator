// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Splat.DependencyInjection.SourceGenerator.Models;

namespace Splat.DependencyInjection.SourceGenerator.Tests.Models;

/// <summary>Tests the registration key that controls whether the generator emits the file again.</summary>
public sealed class RegistrationInfoTests
{
    /// <summary>A concrete type absent from the generated registrations and parameters.</summary>
    private const string OtherType = "global::T.Other";

    /// <summary>Nonempty mode and property values vary independently of the base registration.</summary>
    private static readonly Gen<RegistrationInfo> Registrations =
        Gen.Select(RegistrationSiteGenerators.Registration, Gen.Bool, Gen.Int[0, 3], static (registration, hasMode, property) =>
            registration with
            {
                LazyThreadSafetyMode = hasMode ? "global::System.Threading.LazyThreadSafetyMode.PublicationOnly" : null,
                PropertyInjections = new([new($"P{property}", $"global::T.Property{property}")]),
            });

    /// <summary>Separately allocated fields produce the same key, and a change to any one field produces a different key.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task EqualityUsesEveryField() =>
        Registrations.SampleAsync(static async registration =>
        {
            var copy = Copy(registration);
            var otherKind = registration.Kind == RegistrationKind.Transient ? RegistrationKind.LazySingleton : RegistrationKind.Transient;
            var otherParameters = RegistrationSiteGenerators.ParametersOf(registration);
            var otherProperty = registration.PropertyInjections[0] with { PropertyName = "Other" };
            var otherContract = registration.ContractValue is null ? "\"x\"" : null;
            var otherMode = registration.LazyThreadSafetyMode is null ? "global::System.Threading.LazyThreadSafetyMode.None" : null;

            if (otherParameters.Length != 0)
            {
                otherParameters[0] = otherParameters[0] with { TypeFullName = OtherType };
            }
            else
            {
                otherParameters = [new(OtherType, DependencyKind.Service, null)];
            }

            await Assert.That(copy).IsEqualTo(registration);
            await Assert.That(copy.GetHashCode()).IsEqualTo(registration.GetHashCode());
            await Assert.That(registration with { Kind = otherKind }).IsNotEqualTo(registration);
            await Assert.That(registration with { InterfaceTypeFullName = "global::T.IOther" }).IsNotEqualTo(registration);
            await Assert.That(registration with { ConcreteTypeFullName = OtherType }).IsNotEqualTo(registration);
            await Assert.That(registration with { ConstructorParameters = new(otherParameters) }).IsNotEqualTo(registration);
            await Assert.That(registration with { PropertyInjections = new([otherProperty]) }).IsNotEqualTo(registration);
            await Assert.That(registration with { ContractValue = otherContract }).IsNotEqualTo(registration);
            await Assert.That(registration with { LazyThreadSafetyMode = otherMode }).IsNotEqualTo(registration);
        });

    /// <summary>Rebuilds the key without sharing backing arrays or strings.</summary>
    /// <param name="registration">The key to copy.</param>
    /// <returns>A key constructed from equal values.</returns>
    private static RegistrationInfo Copy(RegistrationInfo registration)
    {
        var parameters = RegistrationSiteGenerators.ParametersOf(registration);
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            parameters[i] = new(new string(parameter.TypeFullName.AsSpan()), parameter.Kind, CopyText(parameter.InnerTypeFullName));
        }

        var property = registration.PropertyInjections[0];
        return new(
            registration.Kind,
            new string(registration.InterfaceTypeFullName.AsSpan()),
            new string(registration.ConcreteTypeFullName.AsSpan()),
            new(parameters),
            new([new(new string(property.PropertyName.AsSpan()), new string(property.TypeFullName.AsSpan()))]),
            CopyText(registration.ContractValue),
            CopyText(registration.LazyThreadSafetyMode));
    }

    /// <summary>Copies optional text without turning null into an empty string.</summary>
    /// <param name="value">The field to copy.</param>
    /// <returns>A separate string with equal contents, or null.</returns>
    private static string? CopyText(string? value) => value is null ? null : new string(value.AsSpan());
}
