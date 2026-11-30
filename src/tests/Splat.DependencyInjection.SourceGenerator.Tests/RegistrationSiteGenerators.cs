// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using CsCheck;
using Splat.DependencyInjection.SourceGenerator.Models;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>CsCheck generators of the registration models the generator stages pass between each other.</summary>
internal static class RegistrationSiteGenerators
{
    /// <summary>The prefix of a generated <see cref="DependencyKind.Lazy"/> parameter type.</summary>
    internal const string LazyPrefix = "global::System.Lazy<";

    /// <summary>The prefix of a generated <see cref="DependencyKind.Collection"/> parameter type.</summary>
    internal const string CollectionPrefix = "global::System.Collections.Generic.IEnumerable<";

    /// <summary>The service types a generated registration is made for.</summary>
    internal static readonly ImmutableArray<string> Interfaces = ["global::T.I0", "global::T.I1", "global::T.I2", "global::T.I3"];

    /// <summary>The constructed types a generated registration builds.</summary>
    internal static readonly ImmutableArray<string> Concretes = ["global::T.C0", "global::T.C1", "global::T.C2", "global::T.C3"];

    /// <summary>Every type a generated parameter can ask for, including one no registration provides.</summary>
    internal static readonly ImmutableArray<string> ParameterTypes = [.. Interfaces, .. Concretes, "global::T.Unregistered"];

    /// <summary>The contracts a generated registration can carry; most have none.</summary>
    internal static readonly ImmutableArray<string?> Contracts = [null, null, "\"a\"", "\"b\""];

    /// <summary>Generates one constructor parameter of any kind over <see cref="ParameterTypes"/>.</summary>
    internal static readonly Gen<ConstructorParameter> Parameter =
        Gen.Select(Gen.Int[0, 2], Gen.OneOf([.. ParameterTypes]), CreateParameter);

    /// <summary>Generates a registration over the shared type pools.</summary>
    internal static readonly Gen<RegistrationInfo> Registration =
        Gen.Select(
            Gen.Bool,
            Gen.OneOf([.. Interfaces]),
            Gen.OneOf([.. Concretes]),
            Parameter.Array[0, 3],
            Gen.OneOf([.. Contracts]),
            static (lazy, service, concrete, parameters, contract) => new RegistrationInfo(
                lazy ? RegistrationKind.LazySingleton : RegistrationKind.Transient,
                service,
                concrete,
                new(parameters),
                default,
                contract,
                null));

    /// <summary>Generates up to twelve registrations as sites, each on its own line.</summary>
    internal static readonly Gen<RegistrationSite[]> Sites =
        Registration.Array[0, 12].Select(ToSites);

    /// <summary>Wraps registrations as sites placed on consecutive lines of one file.</summary>
    /// <param name="registrations">The registrations, in source order.</param>
    /// <returns>The sites.</returns>
    internal static RegistrationSite[] ToSites(RegistrationInfo[] registrations)
    {
        var sites = new RegistrationSite[registrations.Length];
        for (var i = 0; i < sites.Length; i++)
        {
            sites[i] = new(registrations[i], CreateLocation(i));
        }

        return sites;
    }

    /// <summary>Copies the constructor parameters of a registration into an array.</summary>
    /// <param name="registration">The registration.</param>
    /// <returns>The parameters, in declaration order.</returns>
    internal static ConstructorParameter[] ParametersOf(RegistrationInfo registration)
    {
        var parameters = new ConstructorParameter[registration.ConstructorParameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            parameters[i] = registration.ConstructorParameters[i];
        }

        return parameters;
    }

    /// <summary>Creates a site array in the nullable shape the validator takes.</summary>
    /// <param name="sites">The sites.</param>
    /// <returns>The immutable array.</returns>
    internal static ImmutableArray<RegistrationSite?> Immutable(RegistrationSite[] sites)
    {
        var builder = ImmutableArray.CreateBuilder<RegistrationSite?>(sites.Length);
        foreach (var site in sites)
        {
            builder.Add(site);
        }

        return builder.MoveToImmutable();
    }

    /// <summary>Creates a parameter whose type spells the kind the way the extractor does.</summary>
    /// <param name="kind">The <see cref="DependencyKind"/> value.</param>
    /// <param name="type">The service type, or the type argument for a lazy or collection.</param>
    /// <returns>The parameter.</returns>
    internal static ConstructorParameter CreateParameter(int kind, string type) =>
        (DependencyKind)kind switch
        {
            DependencyKind.Lazy => new($"{LazyPrefix}{type}>", DependencyKind.Lazy, type),
            DependencyKind.Collection => new($"{CollectionPrefix}{type}>", DependencyKind.Collection, type),
            _ => new(type, DependencyKind.Service, null),
        };

    /// <summary>Creates the location of the site at an index: line <c>index</c>, column zero.</summary>
    /// <param name="index">The index of the site.</param>
    /// <returns>The location.</returns>
    internal static LocationInfo CreateLocation(int index) =>
        new("Generated.cs", new(index, 1), new(new(index, 0), new(index, 1)));
}
