// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Splat.DependencyInjection.SourceGenerator.Models;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>The constructor parameter types a <see cref="TypeShape"/> draws from, with what extraction should read from each.</summary>
internal static class ParameterPool
{
    /// <summary>Each type as written in a constructor, the name expected, its kind and its type argument; a null name or argument is not checked.</summary>
    private static readonly (string Declaration, string? FullName, DependencyKind Kind, string? Inner)[] Entries =
    [
        ("IB", "global::T.IB", DependencyKind.Service, null),
        ("System.Lazy<IB>", "global::System.Lazy<global::T.IB>", DependencyKind.Lazy, "global::T.IB"),
        ("IEnumerable<IB>", "global::System.Collections.Generic.IEnumerable<global::T.IB>", DependencyKind.Collection, "global::T.IB"),
        (
            "System.Lazy<IEnumerable<IB>>",
            "global::System.Lazy<global::System.Collections.Generic.IEnumerable<global::T.IB>>",
            DependencyKind.Lazy,
            "global::System.Collections.Generic.IEnumerable<global::T.IB>"),
        (
            "IEnumerable<System.Lazy<IB>>",
            "global::System.Collections.Generic.IEnumerable<global::System.Lazy<global::T.IB>>",
            DependencyKind.Collection,
            "global::System.Lazy<global::T.IB>"),
        ("IB[]", "global::T.IB[]", DependencyKind.Service, null),
        ("int?", null, DependencyKind.Service, null),

        // Non-nullable value types such as tuples are left out: the generated "GetService<T>() ?? throw" does not compile for them.
        ("Dictionary<string, IB>", null, DependencyKind.Service, null),
        ("List<IB>", "global::System.Collections.Generic.List<global::T.IB>", DependencyKind.Service, null),
        (
            "IEnumerable<IEnumerable<IB>>",
            "global::System.Collections.Generic.IEnumerable<global::System.Collections.Generic.IEnumerable<global::T.IB>>",
            DependencyKind.Collection,
            "global::System.Collections.Generic.IEnumerable<global::T.IB>"),
    ];

    /// <summary>Gets the number of types in the pool.</summary>
    internal static int Count => Entries.Length;

    /// <summary>Gets a type as written in a constructor.</summary>
    /// <param name="index">The pool index.</param>
    /// <returns>The type.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Declaration(int index) => Entries[index].Declaration;

    /// <summary>Tests whether an extracted parameter is what the pool says its type should give.</summary>
    /// <param name="index">The pool index.</param>
    /// <param name="parameter">The extracted parameter.</param>
    /// <returns><see langword="true"/> when kind, type argument and (where known) name match.</returns>
    internal static bool Matches(int index, ConstructorParameter parameter)
    {
        var (_, fullName, kind, inner) = Entries[index];
        return parameter.Kind == kind
            && parameter.InnerTypeFullName == inner
            && (fullName is null || parameter.TypeFullName == fullName);
    }
}
