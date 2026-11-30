// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;
using Splat.DependencyInjection.SourceGenerator.CodeGeneration;

namespace Splat.DependencyInjection.SourceGenerator.Tests.CodeGeneration;

/// <summary>Checks consecutive pool operations against a model of the thread's slot.</summary>
public sealed partial class PooledBuilderTests
{
    /// <summary>Each rent matches a one-slot pool model, with no stale text or sharing between live rents.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task RentAndReturnMatchSingleSlotModel() =>
        Gen.Select(Gen.Int[1, 128], Gen.Int[0, 256], Gen.Bool).Array[1, 12].SampleAsync(static async steps =>
        {
            // Keep each sequence on one thread; only await assertions once all pool operations are done.
            var initial = PooledBuilder.Rent(Capacity);
            StringBuilder? expected = null;
            var matchesSlot = true;
            var rentsStartEmptyAndFit = true;
            var textMatches = true;
            foreach (var (capacity, length, oversized) in steps)
            {
                var first = PooledBuilder.Rent(capacity);
                var secondCapacity = PooledBuilder.MaxRetainedCapacity + (oversized ? 1 : 0);
                var second = PooledBuilder.Rent(secondCapacity);

                matchesSlot &= !ReferenceEquals(first, initial)
                    && !ReferenceEquals(first, second)
                    && (expected is null || ReferenceEquals(first, expected));
                rentsStartEmptyAndFit &= first.Length == 0 && first.Capacity >= capacity
                    && second.Length == 0 && second.Capacity >= secondCapacity;

                _ = first.Append('a', length);
                _ = second.Append('b', length);
                textMatches &= PooledBuilder.ToStringAndReturn(first) == new string('a', length);
                textMatches &= PooledBuilder.ToStringAndReturn(second) == new string('b', length);
                expected = oversized ? first : second;
            }

            matchesSlot &= ReferenceEquals(PooledBuilder.Rent(Capacity), expected);
            await Assert.That(matchesSlot).IsTrue();
            await Assert.That(rentsStartEmptyAndFit).IsTrue();
            await Assert.That(textMatches).IsTrue();
        });
}
