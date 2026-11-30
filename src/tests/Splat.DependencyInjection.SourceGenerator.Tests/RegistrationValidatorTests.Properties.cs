// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using CsCheck;
using Splat.DependencyInjection.SourceGenerator.Models;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>Property tests of the graph helpers behind the graph diagnostics, checked against simple models.</summary>
public sealed partial class RegistrationValidatorTests
{
    /// <summary>The most nodes a generated graph has.</summary>
    private const int MaxNodes = 30;

    /// <summary>The most dependencies a generated node has.</summary>
    private const int MaxEdges = 3;

    /// <summary>The length of the chain that checks the search copes with a long path.</summary>
    private const int LongChain = 50_000;

    /// <summary>The number of nodes in the regression graph.</summary>
    private const int FourNodes = 4;

    /// <summary>The number of names that differ only by case in the case test.</summary>
    private const int CaseVariants = 2;

    /// <summary>Random directed graphs as adjacency lists of node indexes; a node may point at itself.</summary>
    private static readonly Gen<int[][]> Graphs =
        Gen.Int[0, MaxNodes].SelectMany(static nodes =>
            nodes == 0
                ? Gen.Const(Array.Empty<int[]>())
                : Gen.Int[0, nodes - 1].Array[0, MaxEdges].Array[nodes]);

    /// <summary>Cycle search finds exactly the nodes that can reach themselves, once each, all of them graph nodes.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task FindNodesInCyclesMatchesReachabilityModel() =>
        Graphs.SampleAsync(static async adjacency =>
        {
            var graph = ToGraph(adjacency);

            var found = RegistrationValidator.FindNodesInCycles(graph, CancellationToken.None);

            var expected = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < adjacency.Length; i++)
            {
                if (CanReachItself(adjacency, i))
                {
                    _ = expected.Add(Name(i));
                }
            }

            var distinct = new HashSet<string>(found, StringComparer.Ordinal);
            await Assert.That(found.Count).IsEqualTo(distinct.Count);
            await Assert.That(AllKeysOf(graph, found)).IsTrue();
            await Assert.That(distinct.SetEquals(expected)).IsTrue();
        });

    /// <summary>A ring of thousands of nodes is one cycle containing every node and the search does not overflow the stack.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindNodesInCyclesHandlesLongRing(CancellationToken cancellationToken)
    {
        var adjacency = new int[LongChain][];
        for (var i = 0; i < adjacency.Length; i++)
        {
            adjacency[i] = [(i + 1) % adjacency.Length];
        }

        var found = RegistrationValidator.FindNodesInCycles(ToGraph(adjacency), cancellationToken);

        await Assert.That(found.Count).IsEqualTo(LongChain);
    }

    /// <summary>A long chain with no way back has no cycle.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindNodesInCyclesHandlesLongChain(CancellationToken cancellationToken)
    {
        var adjacency = new int[LongChain][];
        for (var i = 0; i < adjacency.Length; i++)
        {
            adjacency[i] = i + 1 < adjacency.Length ? [i + 1] : [];
        }

        var found = RegistrationValidator.FindNodesInCycles(ToGraph(adjacency), cancellationToken);

        await Assert.That(found).IsEmpty();
    }

    /// <summary>A node whose way back to a cycle goes through an already finished node is still found on a cycle.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task FindNodesInCyclesFindsNodeReachingCycleThroughFinishedNode()
    {
        // N0 -> N1 -> N2 -> N0 closes one cycle; N1 -> N3 -> N2 closes a second one through N3.
        const int start = 0;
        const int fork = 1;
        const int back = 2;
        const int detour = 3;
        var found = RegistrationValidator.FindNodesInCycles(ToGraph([[fork], [back, detour], [start], [back]]), CancellationToken.None);

        await Assert.That(found.Count).IsEqualTo(FourNodes);
        await Assert.That(found.Contains(Name(detour))).IsTrue();
    }

    /// <summary>The graph has one node per concrete type in first-seen order, with the service-parameter edges merged and deduplicated.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task BuildGraphMatchesDependencyModel() =>
        RegistrationSiteGenerators.Sites.SampleAsync(static async sites =>
        {
            var immutable = RegistrationSiteGenerators.Immutable(sites);
            var constructedFor = ConstructedFor(sites);

            var graph = RegistrationValidator.BuildGraph(immutable, constructedFor);

            var expectedKeys = new List<string>();
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            var expectedEdges = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var site in sites)
            {
                var registration = site.Registration;
                if (seenKeys.Add(registration.ConcreteTypeFullName))
                {
                    expectedKeys.Add(registration.ConcreteTypeFullName);
                    expectedEdges.Add(registration.ConcreteTypeFullName, []);
                }

                var edges = expectedEdges[registration.ConcreteTypeFullName];
                foreach (var parameter in RegistrationSiteGenerators.ParametersOf(registration))
                {
                    if (parameter.Kind == DependencyKind.Service
                        && constructedFor.TryGetValue(parameter.TypeFullName, out var dependency)
                        && !edges.Contains(dependency))
                    {
                        edges.Add(dependency);
                    }
                }
            }

            List<string> actualKeys = [.. graph.Keys];
            await Assert.That(SameSequence(actualKeys, expectedKeys)).IsTrue();
            foreach (var key in expectedKeys)
            {
                var actual = graph[key];
                var expected = expectedEdges[key];
                await Assert.That(actual is null).IsEqualTo(expected.Count == 0);
                if (actual is null)
                {
                    continue;
                }

                await Assert.That(SameSequence(actual, expected)).IsTrue();
                await Assert.That(AllKeysOf(graph, actual)).IsTrue();
            }
        });

    /// <summary>The cycle search never throws over a graph built from registrations, and agrees with the reachability model on it.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task FindNodesInCyclesOverBuiltGraphMatchesModel() =>
        RegistrationSiteGenerators.Sites.SampleAsync(static async sites =>
        {
            var graph = RegistrationValidator.BuildGraph(RegistrationSiteGenerators.Immutable(sites), ConstructedFor(sites));

            var found = RegistrationValidator.FindNodesInCycles(graph, CancellationToken.None);

            var expected = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in graph.Keys)
            {
                if (CanReachItself(graph, node))
                {
                    _ = expected.Add(node);
                }
            }

            await Assert.That(new HashSet<string>(found, StringComparer.Ordinal).SetEquals(expected)).IsTrue();
            await Assert.That(found.Count).IsEqualTo(expected.Count);
        });

    /// <summary>Reordering is a stable partition of transients then lazy singletons, and an already ordered input comes back uncopied.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task TransientsFirstIsStablePartition() =>
        RegistrationSiteGenerators.Sites.SampleAsync(static async sites =>
        {
            var immutable = RegistrationSiteGenerators.Immutable(sites);

            var ordered = RegistrationValidator.TransientsFirst(immutable);

            var expected = OfKind(sites, RegistrationKind.Transient);
            expected.AddRange(OfKind(sites, RegistrationKind.LazySingleton));
            await Assert.That(ordered.Length).IsEqualTo(expected.Count);

            var alreadyOrdered = ordered.Length == sites.Length;
            for (var i = 0; i < expected.Count; i++)
            {
                await Assert.That(ReferenceEquals(ordered[i], expected[i])).IsTrue();
                alreadyOrdered &= ReferenceEquals(sites[i], expected[i]);
            }

            await Assert.That(ordered.Equals(immutable)).IsEqualTo(alreadyOrdered);
        });

    /// <summary>A service parameter is found exactly when some registration has one.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task HasServiceParameterMatchesAnyModel() =>
        RegistrationSiteGenerators.Sites.SampleAsync(static async sites =>
        {
            var expected = false;
            foreach (var site in sites)
            {
                foreach (var parameter in RegistrationSiteGenerators.ParametersOf(site.Registration))
                {
                    expected |= parameter.Kind == DependencyKind.Service;
                }
            }

            await Assert.That(RegistrationValidator.HasServiceParameter(RegistrationSiteGenerators.Immutable(sites))).IsEqualTo(expected);
        });

    /// <summary>The lazily registered types are the service and constructed types of the lazy singleton registrations only.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task LazilyRegisteredTypesMatchesLazySingletonModel() =>
        RegistrationSiteGenerators.Sites.SampleAsync(static async sites =>
        {
            var expected = new HashSet<string>(StringComparer.Ordinal);
            foreach (var site in OfKind(sites, RegistrationKind.LazySingleton))
            {
                _ = expected.Add(site.Registration.InterfaceTypeFullName);
                _ = expected.Add(site.Registration.ConcreteTypeFullName);
            }

            var actual = RegistrationValidator.LazilyRegisteredTypes(RegistrationSiteGenerators.Immutable(sites));

            await Assert.That(actual.SetEquals(expected)).IsTrue();
            await Assert.That(actual.Count).IsEqualTo(expected.Count);
        });

    /// <summary>Names that differ only by case stay distinct in the lazily registered types.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task LazilyRegisteredTypesIsCaseSensitive()
    {
        var registration = new RegistrationInfo(RegistrationKind.LazySingleton, "global::T.a", "global::T.A", default, default, null, null);
        ImmutableArray<RegistrationSite?> sites = [new RegistrationSite(registration, RegistrationSiteGenerators.CreateLocation(0))];

        var types = RegistrationValidator.LazilyRegisteredTypes(sites);

        await Assert.That(types.Count).IsEqualTo(CaseVariants);
        await Assert.That(types.Contains("global::T.a")).IsTrue();
        await Assert.That(types.Contains("global::T.A")).IsTrue();
        await Assert.That(types.Contains("global::T.b")).IsFalse();
    }

    /// <summary>Gets the node name of an index.</summary>
    /// <param name="index">The node index.</param>
    /// <returns>The name.</returns>
    private static string Name(int index) => $"N{index}";

    /// <summary>Tests whether every node is a key of the graph.</summary>
    /// <param name="graph">The graph.</param>
    /// <param name="nodes">The nodes.</param>
    /// <returns><see langword="true"/> when every node is a key.</returns>
    private static bool AllKeysOf(Dictionary<string, List<string>?> graph, List<string> nodes)
    {
        foreach (var node in nodes)
        {
            if (!graph.ContainsKey(node))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Tests whether two lists hold the same strings in the same order.</summary>
    /// <param name="left">The first list.</param>
    /// <param name="right">The second list.</param>
    /// <returns><see langword="true"/> when they match.</returns>
    private static bool SameSequence(List<string> left, List<string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Gets the sites of one registration kind, in order.</summary>
    /// <param name="sites">The sites.</param>
    /// <param name="kind">The kind to keep.</param>
    /// <returns>The matching sites.</returns>
    private static List<RegistrationSite> OfKind(RegistrationSite[] sites, RegistrationKind kind)
    {
        var matching = new List<RegistrationSite>();
        foreach (var site in sites)
        {
            if (site.Registration.Kind == kind)
            {
                matching.Add(site);
            }
        }

        return matching;
    }

    /// <summary>Builds the graph the cycle search takes from adjacency lists, with no edges as <see langword="null"/>.</summary>
    /// <param name="adjacency">The adjacency lists.</param>
    /// <returns>The graph.</returns>
    private static Dictionary<string, List<string>?> ToGraph(int[][] adjacency)
    {
        var graph = new Dictionary<string, List<string>?>(StringComparer.Ordinal);
        for (var i = 0; i < adjacency.Length; i++)
        {
            List<string>? edges = null;
            foreach (var target in adjacency[i])
            {
                (edges ??= []).Add(Name(target));
            }

            graph[Name(i)] = edges;
        }

        return graph;
    }

    /// <summary>Tests whether a node reaches itself by one or more edges.</summary>
    /// <param name="adjacency">The adjacency lists.</param>
    /// <param name="start">The node index.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    private static bool CanReachItself(int[][] adjacency, int start)
    {
        var seen = new bool[adjacency.Length];
        var pending = new Stack<int>(adjacency[start]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node == start)
            {
                return true;
            }

            if (seen[node])
            {
                continue;
            }

            seen[node] = true;
            foreach (var next in adjacency[node])
            {
                pending.Push(next);
            }
        }

        return false;
    }

    /// <summary>Tests whether a graph node reaches itself by one or more edges.</summary>
    /// <param name="graph">The graph.</param>
    /// <param name="start">The node.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    private static bool CanReachItself(Dictionary<string, List<string>?> graph, string start)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(graph[start] ?? []);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node == start)
            {
                return true;
            }

            if (!seen.Add(node))
            {
                continue;
            }

            foreach (var next in graph[node] ?? [])
            {
                pending.Push(next);
            }
        }

        return false;
    }

    /// <summary>Maps each service and constructed type to the type constructed for it, the way the circular dependency report does.</summary>
    /// <param name="sites">The sites in registration order.</param>
    /// <returns>The map.</returns>
    private static Dictionary<string, string> ConstructedFor(RegistrationSite[] sites)
    {
        var constructedFor = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var site in sites)
        {
            constructedFor[site.Registration.InterfaceTypeFullName] = site.Registration.ConcreteTypeFullName;
            constructedFor[site.Registration.ConcreteTypeFullName] = site.Registration.ConcreteTypeFullName;
        }

        return constructedFor;
    }
}
