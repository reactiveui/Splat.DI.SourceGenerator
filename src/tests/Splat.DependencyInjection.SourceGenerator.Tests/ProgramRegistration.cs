// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>One registration call of a generated program.</summary>
/// <param name="Lazy">Whether it is a <c>RegisterLazySingleton</c> call.</param>
/// <param name="Service">The interface index, or <see cref="RegistrationProgram.SingleTypeArgument"/> for a call with one type argument.</param>
/// <param name="Concrete">The class index.</param>
/// <param name="Contract">0 for no contract, otherwise the contract number.</param>
internal readonly record struct ProgramRegistration(bool Lazy, int Service, int Concrete, int Contract);
