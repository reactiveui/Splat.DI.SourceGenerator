// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>A constructor parameter of a generated program class.</summary>
/// <param name="Kind">0 for a service, 1 for a <c>Lazy</c> and 2 for an <c>IEnumerable</c>.</param>
/// <param name="Type">The index of the parameter type: interfaces first, then classes.</param>
internal readonly record struct ProgramParameter(int Kind, int Type);
