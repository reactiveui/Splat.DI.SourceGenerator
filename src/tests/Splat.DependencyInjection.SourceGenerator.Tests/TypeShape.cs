// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using CsCheck;

namespace Splat.DependencyInjection.SourceGenerator.Tests;

/// <summary>A random class or struct to register: its constructors, marks and injected properties, with the rules that say what is extracted from it.</summary>
/// <param name="IsStruct">Whether the type is a struct.</param>
/// <param name="Constructors">The instance constructors; the one at index <c>i</c> takes <c>i</c> parameters, so their signatures differ.</param>
/// <param name="StaticConstructor">Whether the type declares a static constructor.</param>
/// <param name="HasBase">Whether the type derives from a source base class that holds <paramref name="BaseProperties"/>.</param>
/// <param name="BaseProperties">The properties of the base class.</param>
/// <param name="Properties">The properties of the type itself.</param>
internal sealed record TypeShape(
    bool IsStruct,
    TypeShape.Constructor[] Constructors,
    bool StaticConstructor,
    bool HasBase,
    TypeShape.Property[] BaseProperties,
    TypeShape.Property[] Properties)
{
    /// <summary>The number of constructor accessibilities; the first three are internal or more accessible.</summary>
    internal const int AccessCount = 6;

    /// <summary>The most constructors a type declares.</summary>
    internal const int MaxConstructors = 4;

    /// <summary>The number of property setter forms.</summary>
    internal const int SetterCount = 8;

    /// <summary>The most injected properties on one type.</summary>
    internal const int MaxProperties = 2;

    /// <summary>Generates shapes of any kind.</summary>
    internal static readonly Gen<TypeShape> Shapes =
        Gen.Select(
            Gen.Bool,
            Gen.Int[0, MaxConstructors].SelectMany(static count => ConstructorGen().Array[count]),
            Gen.Bool,
            Gen.Bool,
            PropertyGen().Array[0, MaxProperties],
            PropertyGen().Array[0, MaxProperties],
            static (isStruct, constructors, staticConstructor, hasBase, baseProperties, properties) =>
                isStruct
                    ? new TypeShape(true, [.. NormalizedForStruct(constructors)], staticConstructor, false, [], [])
                    : new TypeShape(false, constructors, staticConstructor, hasBase, hasBase ? baseProperties : [], properties));

    /// <summary>The highest accessibility index that is internal or more accessible.</summary>
    private const int LastAccessible = 2;

    /// <summary>The accessibility index of <c>public</c>.</summary>
    private const int PublicAccess = 0;

    /// <summary>The accessibility index of <c>internal</c>.</summary>
    private const int InternalAccess = 1;

    /// <summary>The accessibility index of <c>private</c>.</summary>
    private const int PrivateAccess = 5;

    /// <summary>The setter forms written after <c>get;</c>; the first has no setter.</summary>
    private static readonly string[] SetterTexts =
    [
        "{ get; }",
        "{ get; private set; }",
        "{ get; protected set; }",
        "{ get; internal set; }",
        "{ get; set; }",
        "{ get; init; }",
        "{ get; private protected set; }",
        "{ get; protected internal set; }",
    ];

    /// <summary>The setter forms that are internal or more accessible.</summary>
    private static readonly bool[] SetterAccessible = [false, false, false, true, true, true, false, true];

    /// <summary>The accessibility keywords, most accessible first.</summary>
    private static readonly string[] AccessTexts = ["public", "internal", "protected internal", "protected", "private protected", "private"];

    /// <summary>Tests whether an accessibility index is internal or more accessible.</summary>
    /// <param name="access">The index.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsAccessible(int access) => access <= LastAccessible;

    /// <summary>Finds the constructor a registration calls: the only one, else the marked one, else the only accessible one.</summary>
    /// <returns>The index of the constructor, or -1 when there is none to choose.</returns>
    internal int SelectedConstructor() => Constructors.Length == 1 ? 0 : ChooseAmongSeveral();

    /// <summary>Tests whether the registration is kept, judged by the constructors alone.</summary>
    /// <returns><see langword="true"/> when there are no constructors or the chosen one is internal or more accessible.</returns>
    internal bool ConstructorsAllowRegistration()
    {
        if (Constructors.Length == 0)
        {
            return true;
        }

        var chosen = SelectedConstructor();
        return chosen >= 0 && IsAccessible(Constructors[chosen].Access);
    }

    /// <summary>Tests whether every property marked for injection can be set from the generated code.</summary>
    /// <returns><see langword="true"/> when no marked property lacks an internal or better setter.</returns>
    internal bool PropertiesAllowRegistration()
    {
        foreach (var property in Properties)
        {
            if (property.Marked && !SetterAccessible[property.Setter])
            {
                return false;
            }
        }

        foreach (var property in BaseProperties)
        {
            if (property.Marked && !SetterAccessible[property.Setter])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Tests whether the type has no constructor that is internal or more accessible and none is marked.</summary>
    /// <returns><see langword="true"/> when the analyzers have nothing to report about the constructors but none can be called.</returns>
    internal bool HasOnlyHiddenConstructors()
    {
        if (Constructors.Length == 0)
        {
            return false;
        }

        foreach (var constructor in Constructors)
        {
            if (constructor.Marked || IsAccessible(constructor.Access))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Lists the properties injected, derived type first and then the base type, each in declaration order.</summary>
    /// <returns>The property names.</returns>
    internal List<string> InjectedPropertyNames()
    {
        var names = new List<string>();
        for (var i = 0; i < Properties.Length; i++)
        {
            if (Properties[i].Marked)
            {
                names.Add($"P{i}");
            }
        }

        for (var i = 0; i < BaseProperties.Length; i++)
        {
            if (BaseProperties[i].Marked)
            {
                names.Add($"B{i}");
            }
        }

        return names;
    }

    /// <summary>Writes the shape as a source file whose one registration is <c>Register&lt;IA, C&gt;()</c>.</summary>
    /// <returns>The source.</returns>
    internal string ToSource()
    {
        var source = new StringBuilder("using System;\nusing System.Collections.Generic;\nusing Splat;\n\nnamespace T\n{\n    public interface IA { }\n    public interface IB { }\n");
        if (HasBase)
        {
            AppendType(source, "public class Base", "B", BaseProperties, []);
        }

        AppendType(source, $"public {(IsStruct ? "struct" : "class")} C : {(HasBase ? "Base, " : string.Empty)}IA", "P", Properties, Constructors);
        return source.Append("    public static class Bootstrapper { public static void Register() { Splat.SplatRegistrations.Register<IA, C>(); } }\n}\n").ToString();
    }

    /// <summary>Generates a constructor with up to the most parameters any can take.</summary>
    /// <returns>The generator.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Gen<Constructor> ConstructorGen() =>
        Gen.Select(
            Gen.Int[0, AccessCount - 1],
            Gen.Bool,
            Gen.Int[0, ParameterPool.Count - 1].Array[MaxConstructors],
            static (access, marked, parameterTypes) => new Constructor(access, marked, parameterTypes));

    /// <summary>Generates a property.</summary>
    /// <returns>The generator.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Gen<Property> PropertyGen() =>
        Gen.Select(Gen.Bool, Gen.Int[0, SetterCount - 1], static (marked, setter) => new Property(marked, setter));

    /// <summary>Restricts the accessibilities to those a struct can declare.</summary>
    /// <param name="constructors">The constructors.</param>
    /// <returns>The constructors with protected forms made private and the parameterless one public.</returns>
    private static IEnumerable<Constructor> NormalizedForStruct(Constructor[] constructors)
    {
        for (var i = 0; i < constructors.Length; i++)
        {
            var constructor = constructors[i];

            // A struct's parameterless constructor must be public.
            if (i == 0)
            {
                yield return constructor with { Access = PublicAccess };
                continue;
            }

            yield return constructor.Access is PublicAccess or InternalAccess ? constructor : constructor with { Access = PrivateAccess };
        }
    }

    /// <summary>Writes a type declaration with its members.</summary>
    /// <param name="source">The text so far.</param>
    /// <param name="header">The declaration up to the opening brace.</param>
    /// <param name="prefix">The prefix of the property names.</param>
    /// <param name="properties">The properties.</param>
    /// <param name="constructors">The constructors.</param>
    private void AppendType(StringBuilder source, string header, string prefix, Property[] properties, Constructor[] constructors)
    {
        _ = source.Append("    ").Append(header).Append("\n    {\n");
        if (StaticConstructor && prefix == "P")
        {
            _ = source.Append("        static C() { }\n");
        }

        for (var i = 0; i < constructors.Length; i++)
        {
            _ = source.Append("        ").Append(constructors[i].Marked ? "[DependencyInjectionConstructor] " : string.Empty)
                .Append(AccessTexts[constructors[i].Access]).Append(" C(");
            for (var p = 0; p < i; p++)
            {
                _ = (p == 0 ? source : source.Append(", ")).Append(ParameterPool.Declaration(constructors[i].ParameterTypes[p])).Append(" p").Append(p);
            }

            _ = source.Append(") { }\n");
        }

        for (var i = 0; i < properties.Length; i++)
        {
            _ = source.Append("        ").Append(properties[i].Marked ? "[DependencyInjectionProperty] " : string.Empty)
                .Append("public IB ").Append(prefix).Append(i).Append(' ').Append(SetterTexts[properties[i].Setter]).Append('\n');
        }

        _ = source.Append("    }\n");
    }

    /// <summary>Picks among several constructors: the marked one, else the only accessible one.</summary>
    /// <returns>The index of the chosen constructor, or -1 when none is chosen.</returns>
    private int ChooseAmongSeveral()
    {
        var marked = -1;
        var markedCount = 0;
        var accessible = -1;
        var accessibleCount = 0;
        for (var i = 0; i < Constructors.Length; i++)
        {
            var isMarked = Constructors[i].Marked;
            var isAccessible = IsAccessible(Constructors[i].Access);
            marked = isMarked ? i : marked;
            markedCount += isMarked ? 1 : 0;
            accessible = isAccessible ? i : accessible;
            accessibleCount += isAccessible ? 1 : 0;
        }

        return markedCount switch
        {
            1 => marked,
            0 when accessibleCount == 1 => accessible,
            _ => -1,
        };
    }

    /// <summary>A constructor of a generated type.</summary>
    /// <param name="Access">The index of its accessibility keyword.</param>
    /// <param name="Marked">Whether it carries <c>[DependencyInjectionConstructor]</c>.</param>
    /// <param name="ParameterTypes">The indexes into <see cref="ParameterPool"/> of up to the most parameters; the constructor at index <c>i</c> uses the first <c>i</c>.</param>
    internal readonly record struct Constructor(int Access, bool Marked, int[] ParameterTypes);

    /// <summary>A property of a generated type.</summary>
    /// <param name="Marked">Whether it carries <c>[DependencyInjectionProperty]</c>.</param>
    /// <param name="Setter">The index of its setter form.</param>
    internal readonly record struct Property(bool Marked, int Setter);
}
