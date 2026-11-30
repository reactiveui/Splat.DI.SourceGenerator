// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>A program of interfaces, classes with constructors and registration calls, written as C# source.</summary>
/// <param name="Classes">The constructor parameters of each class.</param>
/// <param name="Registrations">The registration calls, in source order.</param>
internal sealed record RegistrationProgram(ProgramParameter[][] Classes, ProgramRegistration[] Registrations)
{
    /// <summary>The number of interfaces, and the number of classes.</summary>
    internal const int InterfaceCount = 3;

    /// <summary>The number of types a parameter can ask for: the interfaces then the classes.</summary>
    internal const int TypeCount = InterfaceCount * 2;

    /// <summary>The <see cref="ProgramRegistration.Service"/> of a registration with one type argument.</summary>
    internal const int SingleTypeArgument = -1;

    /// <summary>The <see cref="ProgramParameter.Kind"/> of a parameter that takes a service directly.</summary>
    internal const int ServiceKind = 0;

    /// <summary>The <see cref="ProgramParameter.Kind"/> of a <c>Lazy</c> parameter.</summary>
    internal const int LazyKind = 1;

    /// <summary>The <see cref="ProgramParameter.Kind"/> of an <c>IEnumerable</c> parameter.</summary>
    internal const int CollectionKind = 2;

    /// <summary>Generates a program over the shared interfaces and classes.</summary>
    internal static readonly Gen<RegistrationProgram> Programs =
        Gen.Select(ClassesGen(), RegistrationGen().Array[0, MaxRegistrations], static (classes, registrations) => new RegistrationProgram(classes, registrations));

    /// <summary>Generates a program whose registrations have distinct services, so registration order changes nothing but report order.</summary>
    internal static readonly Gen<RegistrationProgram> DistinctPrograms =
        Gen.Select(ClassesGen(), DistinctRegistrationsGen(), static (classes, registrations) => new RegistrationProgram(classes, registrations));

    /// <summary>The number of contracts a registration can use besides none.</summary>
    private const int ContractKinds = 2;

    /// <summary>The most constructor parameters a class takes.</summary>
    private const int MaxParameters = 3;

    /// <summary>The most registrations a program makes.</summary>
    private const int MaxRegistrations = 8;

    /// <summary>The line of the source the registration calls are written after.</summary>
    private const string Marker = "// registrations";

    /// <summary>Gets the type name of a type index.</summary>
    /// <param name="type">The index.</param>
    /// <returns>The interface or class name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string TypeName(int type) => type < InterfaceCount ? $"I{type}" : $"C{type - InterfaceCount}";

    /// <summary>Gets the name of the type a registration is made for.</summary>
    /// <param name="registration">The registration.</param>
    /// <returns>The interface name, or the class name for a registration with one type argument.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string ServiceName(ProgramRegistration registration) =>
        registration.Service == SingleTypeArgument ? TypeName(InterfaceCount + registration.Concrete) : TypeName(registration.Service);

    /// <summary>Gets the name of the class a registration constructs.</summary>
    /// <param name="registration">The registration.</param>
    /// <returns>The class name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string ConcreteName(ProgramRegistration registration) => TypeName(InterfaceCount + registration.Concrete);

    /// <summary>Writes the registration call of a registration.</summary>
    /// <param name="registration">The registration.</param>
    /// <returns>The call, ending in a semicolon.</returns>
    internal static string CallText(ProgramRegistration registration)
    {
        var method = registration.Lazy ? "RegisterLazySingleton" : "Register";
        var types = registration.Service == SingleTypeArgument ? ConcreteName(registration) : $"{ServiceName(registration)}, {ConcreteName(registration)}";
        var contract = registration.Contract == 0 ? string.Empty : $"\"c{registration.Contract}\"";
        return $"R.{method}<{types}>({contract});";
    }

    /// <summary>Writes the program as a source file with one registration per line.</summary>
    /// <param name="firstLine">The zero-based line of the first registration, which is <c>line one</c> of the registrations.</param>
    /// <returns>The source text.</returns>
    internal string ToSource(out int firstLine)
    {
        var source = new StringBuilder();
        _ = source.Append("using System;\nusing System.Collections.Generic;\nusing R = Splat.SplatRegistrations;\n\nnamespace T\n{\n");
        for (var i = 0; i < InterfaceCount; i++)
        {
            _ = source.Append("    public interface ").Append(TypeName(i)).Append(" { }\n");
        }

        for (var c = 0; c < Classes.Length; c++)
        {
            _ = source.Append("    public sealed class ").Append(TypeName(InterfaceCount + c)).Append(" : ");
            for (var i = 0; i < InterfaceCount; i++)
            {
                _ = (i == 0 ? source : source.Append(", ")).Append(TypeName(i));
            }

            _ = source.Append(" { public ").Append(TypeName(InterfaceCount + c)).Append('(');
            for (var p = 0; p < Classes[c].Length; p++)
            {
                _ = (p == 0 ? source : source.Append(", ")).Append(ParameterText(Classes[c][p])).Append(" p").Append(p);
            }

            _ = source.Append(") { } }\n");
        }

        _ = source.Append("    public static class Bootstrapper\n    {\n        public static void Register()\n        {\n            ").Append(Marker).Append('\n');
        firstLine = CountLines(source);
        foreach (var registration in Registrations)
        {
            _ = source.Append("            ").Append(CallText(registration)).Append('\n');
        }

        _ = source.Append("        }\n    }\n}\n");
        return source.ToString();
    }

    /// <summary>Writes the type of a parameter.</summary>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The type as written in a constructor.</returns>
    private static string ParameterText(ProgramParameter parameter) =>
        parameter.Kind switch
        {
            LazyKind => $"Lazy<{TypeName(parameter.Type)}>",
            CollectionKind => $"IEnumerable<{TypeName(parameter.Type)}>",
            _ => TypeName(parameter.Type),
        };

    /// <summary>Counts the lines written so far.</summary>
    /// <param name="source">The text.</param>
    /// <returns>The number of line breaks.</returns>
    private static int CountLines(StringBuilder source)
    {
        var lines = 0;
        for (var i = 0; i < source.Length; i++)
        {
            if (source[i] == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    /// <summary>Generates the constructor parameters of each class.</summary>
    /// <returns>The generator.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Gen<ProgramParameter[][]> ClassesGen() =>
        Gen.Select(Gen.Int[ServiceKind, CollectionKind], Gen.Int[0, TypeCount - 1], static (kind, type) => new ProgramParameter(kind, type))
            .Array[0, MaxParameters]
            .Array[InterfaceCount];

    /// <summary>Generates one registration call.</summary>
    /// <returns>The generator.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Gen<ProgramRegistration> RegistrationGen() =>
        Gen.Select(
            Gen.Bool,
            Gen.Int[SingleTypeArgument, InterfaceCount - 1],
            Gen.Int[0, InterfaceCount - 1],
            Gen.Int[0, ContractKinds],
            static (lazy, service, concrete, contract) => new ProgramRegistration(lazy, service, concrete, contract));

    /// <summary>Generates registrations where each service name is registered at most once.</summary>
    /// <returns>The generator.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Gen<ProgramRegistration[]> DistinctRegistrationsGen() =>
        Gen.Select(Gen.Bool, Gen.Bool, Gen.Int[0, InterfaceCount - 1], Gen.Int[0, ContractKinds])
            .Array[TypeCount]
            .Select(static slots =>
            {
                var registrations = new List<ProgramRegistration>();
                for (var slot = 0; slot < slots.Length; slot++)
                {
                    var (present, lazy, concrete, contract) = slots[slot];
                    if (!present)
                    {
                        continue;
                    }

                    // Slots below the interface count register an interface; the rest register a class with one type argument.
                    registrations.Add(slot < InterfaceCount
                        ? new(lazy, slot, concrete, contract)
                        : new(lazy, SingleTypeArgument, slot - InterfaceCount, contract));
                }

                return registrations.ToArray();
            });
}
