// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>The diagnostics a <see cref="RegistrationProgram"/> should produce, worked out from the documented rules.</summary>
internal static class RegistrationProgramModel
{
    /// <summary>Gets the registrations in the order the generated code makes them: transients, then lazy singletons.</summary>
    /// <param name="program">The program.</param>
    /// <returns>The indexes into the program's registrations.</returns>
    internal static List<int> RegistrationOrder(RegistrationProgram program)
    {
        var order = new List<int>();
        for (var i = 0; i < program.Registrations.Length; i++)
        {
            if (!program.Registrations[i].Lazy)
            {
                order.Add(i);
            }
        }

        for (var i = 0; i < program.Registrations.Length; i++)
        {
            if (program.Registrations[i].Lazy)
            {
                order.Add(i);
            }
        }

        return order;
    }

    /// <summary>Works out SPLATDI006: every registration of a service and contract used more than once.</summary>
    /// <param name="program">The program.</param>
    /// <returns>The <c>SPLATDI006@line</c> tokens in report order.</returns>
    internal static List<string> Duplicates(RegistrationProgram program)
    {
        var keys = new List<string>();
        var linesByKey = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var index in RegistrationOrder(program))
        {
            var registration = program.Registrations[index];
            var key = $"{RegistrationProgram.ServiceName(registration)}|{registration.Contract}";
            ref var lines = ref CollectionsMarshal.GetValueRefOrAddDefault(linesByKey, key, out var exists);
            if (!exists)
            {
                keys.Add(key);
                lines = [];
            }

            lines!.Add(index + 1);
        }

        var tokens = new List<string>();
        foreach (var key in keys)
        {
            if (linesByKey[key].Count < 2)
            {
                continue;
            }

            foreach (var line in linesByKey[key])
            {
                tokens.Add($"SPLATDI006@{line}");
            }
        }

        return tokens;
    }

    /// <summary>Works out SPLATDI007: every lazy parameter whose type is not registered with <c>RegisterLazySingleton</c>.</summary>
    /// <param name="program">The program.</param>
    /// <returns>The <c>SPLATDI007@line</c> tokens in report order.</returns>
    internal static List<string> LazyParameters(RegistrationProgram program)
    {
        var lazilyRegistered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var registration in program.Registrations)
        {
            if (!registration.Lazy)
            {
                continue;
            }

            _ = lazilyRegistered.Add(RegistrationProgram.ServiceName(registration));
            _ = lazilyRegistered.Add(RegistrationProgram.ConcreteName(registration));
        }

        var tokens = new List<string>();
        foreach (var index in RegistrationOrder(program))
        {
            foreach (var parameter in program.Classes[program.Registrations[index].Concrete])
            {
                if (parameter.Kind != RegistrationProgram.LazyKind || lazilyRegistered.Contains(RegistrationProgram.TypeName(parameter.Type)))
                {
                    continue;
                }

                tokens.Add($"SPLATDI007@{index + 1}");
            }
        }

        return tokens;
    }

    /// <summary>Works out SPLATDI005: the first registration of every class on a cycle of direct dependencies.</summary>
    /// <param name="program">The program.</param>
    /// <returns>The <c>SPLATDI005@line</c> tokens, sorted by text because the report order is not part of the contract.</returns>
    internal static List<string> Cycles(RegistrationProgram program)
    {
        var order = RegistrationOrder(program);
        var constructedFor = new Dictionary<string, string>(StringComparer.Ordinal);
        var firstLine = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var index in order)
        {
            var registration = program.Registrations[index];
            constructedFor[RegistrationProgram.ServiceName(registration)] = RegistrationProgram.ConcreteName(registration);
            constructedFor[RegistrationProgram.ConcreteName(registration)] = RegistrationProgram.ConcreteName(registration);
            _ = firstLine.TryAdd(RegistrationProgram.ConcreteName(registration), index + 1);
        }

        var tokens = new List<string>();
        foreach (var concrete in firstLine.Keys)
        {
            if (ReachesItself(program, constructedFor, concrete))
            {
                tokens.Add($"SPLATDI005@{firstLine[concrete]}");
            }
        }

        tokens.Sort(StringComparer.Ordinal);
        return tokens;
    }

    /// <summary>Tests whether a class reaches itself through direct (service) constructor parameters.</summary>
    /// <param name="program">The program.</param>
    /// <param name="constructedFor">The class constructed for each registered type name.</param>
    /// <param name="start">The class name.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    private static bool ReachesItself(RegistrationProgram program, Dictionary<string, string> constructedFor, string start)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(start);
        var first = true;
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!first && node == start)
            {
                return true;
            }

            if (!seen.Add(node) && !first)
            {
                continue;
            }

            first = false;
            var classIndex = node[1] - '0';
            foreach (var parameter in program.Classes[classIndex])
            {
                if (parameter.Kind == RegistrationProgram.ServiceKind && constructedFor.TryGetValue(RegistrationProgram.TypeName(parameter.Type), out var next))
                {
                    pending.Push(next);
                }
            }
        }

        return false;
    }
}
