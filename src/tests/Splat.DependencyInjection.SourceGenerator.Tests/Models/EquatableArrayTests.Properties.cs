// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using CsCheck;
using Splat.DependencyInjection.SourceGenerator.Models;

namespace Splat.DependencyInjection.SourceGenerator.Tests.Models;

/// <summary>Property tests of the value equality <see cref="EquatableArray{T}"/> gives for any content.</summary>
public sealed partial class EquatableArrayTests
{
    /// <summary>The largest element value, kept small so independently generated arrays often match.</summary>
    private const int MaxElement = 3;

    /// <summary>The longest generated array.</summary>
    private const int MaxLength = 5;

    /// <summary>Small arrays that often equal one another.</summary>
    private static readonly Gen<int[]> SmallArrays = Gen.Int[0, MaxElement].Array[0, MaxLength];

    /// <summary>Equality agrees with element-wise comparison, is symmetric, and equal arrays hash alike.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task EqualityMatchesSequenceModel() =>
        Gen.Select(SmallArrays, SmallArrays).SampleAsync(static async (left, right) =>
        {
            var a = new EquatableArray<int>(left);
            var b = new EquatableArray<int>(right);
            var expected = left.AsSpan().SequenceEqual(right);

            await Assert.That(a.Equals(b)).IsEqualTo(expected);
            await Assert.That(b.Equals(a)).IsEqualTo(expected);
            await Assert.That(a == b).IsEqualTo(expected);
            await Assert.That(a != b).IsEqualTo(!expected);
            await Assert.That(a.Equals((object)b)).IsEqualTo(expected);
            if (expected)
            {
                await Assert.That(a.GetHashCode()).IsEqualTo(b.GetHashCode());
            }
        });

    /// <summary>A copy of the content always equals the original, which equals itself.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task CopyEqualsOriginal() =>
        SmallArrays.SampleAsync(static async values =>
        {
            var original = new EquatableArray<int>(values);
            var copy = new EquatableArray<int>([.. values]);

            await Assert.That(original.Equals(original)).IsTrue();
            await Assert.That(original.Equals(copy)).IsTrue();
            await Assert.That(original.GetHashCode()).IsEqualTo(copy.GetHashCode());
        });

    /// <summary>The length and indexer reproduce the wrapped array, and an empty or default array is equal to any empty one.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task LengthAndIndexerReproduceArray() =>
        SmallArrays.SampleAsync(static async values =>
        {
            var array = new EquatableArray<int>(values);

            await Assert.That(array.Length).IsEqualTo(values.Length);
            for (var i = 0; i < values.Length; i++)
            {
                await Assert.That(array[i]).IsEqualTo(values[i]);
            }

            if (values.Length == 0)
            {
                await Assert.That(array.Equals(default)).IsTrue();
                await Assert.That(array.Equals(EquatableArray<int>.Empty)).IsTrue();
            }
            else
            {
                await Assert.That(array.Equals(default)).IsFalse();
            }
        });
}
