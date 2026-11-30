// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Diagnostics;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Splat.DependencyInjection.Analyzer.Tests;

/// <summary>Helper for testing Roslyn analyzers without heavy testing framework dependencies.</summary>
internal static class AnalyzerTestHelper
{
    /// <summary>Runs an analyzer on the provided source code and returns diagnostics.</summary>
    /// <typeparam name="TAnalyzer">The type of analyzer to run.</typeparam>
    /// <param name="source">The source code to analyze.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the diagnostics.</returns>
    internal static async Task<ImmutableArray<Diagnostic>> GetDiagnosticsAsync<TAnalyzer>(string source, CancellationToken cancellationToken = default)
        where TAnalyzer : DiagnosticAnalyzer, new()
    {
        var compilation = CreateCompilation(source, cancellationToken);
        var analyzer = new TAnalyzer();

        var compilationWithAnalyzers = compilation.WithAnalyzers(
            [analyzer]);

        var diagnostics = await compilationWithAnalyzers.GetAnalyzerDiagnosticsAsync(cancellationToken);

        // Filter to only analyzer diagnostics (exclude compiler errors)
        var builder = ImmutableArray.CreateBuilder<Diagnostic>(diagnostics.Length);
        foreach (var diagnostic in diagnostics)
        {
            if (IsSupported(analyzer, diagnostic))
            {
                builder.Add(diagnostic);
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>Determines whether a diagnostic is one the analyzer declares as supported.</summary>
    /// <param name="analyzer">The analyzer.</param>
    /// <param name="diagnostic">The diagnostic to check.</param>
    /// <returns><see langword="true"/> if the analyzer supports the diagnostic's ID.</returns>
    internal static bool IsSupported(DiagnosticAnalyzer analyzer, Diagnostic diagnostic)
    {
        foreach (var descriptor in analyzer.SupportedDiagnostics)
        {
            if (descriptor.Id == diagnostic.Id)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Counts the compiler errors in source code, with the Splat stubs referenced.</summary>
    /// <param name="source">The source code to compile.</param>
    /// <returns>The number of errors.</returns>
    internal static int CountCompilerErrors(string source)
    {
        var errors = 0;
        foreach (var diagnostic in CreateCompilation(source).GetDiagnostics())
        {
            errors += diagnostic.Severity == DiagnosticSeverity.Error ? 1 : 0;
        }

        return errors;
    }

    /// <summary>Runs both compiled getters against the same input and checks that the results match.</summary>
    /// <param name="source">The original source, with a static method that reads the property.</param>
    /// <param name="fixedSource">The source after applying the code fix.</param>
    /// <param name="value">The input passed to both getters.</param>
    /// <param name="checkNewSetter">Whether to check that the generated setter stores its input.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    internal static async Task CompareGetterResultsAsync(string source, string fixedSource, int value, bool checkNewSetter, CancellationToken cancellationToken)
    {
        var fixedTree = CSharpSyntaxTree.ParseText(fixedSource.Replace("namespace Test", "namespace Fixed", StringComparison.Ordinal), cancellationToken: cancellationToken);
        const string CheckSetter = """
            var instance = new Fixed.TestClass { Service = 1234 };
            matches &= instance.Service == 1234;
            instance.Service = 0;
            matches &= instance.Service == 0;
            """;
        var checkGetter = FormattableString.Invariant($"var matches = Test.TestClass.Read({value}) == Fixed.TestClass.Read({value});");
        var checkAssignment = checkNewSetter ? CheckSetter : string.Empty;
        var main = CSharpSyntaxTree.ParseText($"{checkGetter}\n{checkAssignment}\nSystem.Console.Write(matches);", cancellationToken: cancellationToken);
        var original = CreateCompilation(source, cancellationToken);
        var compilation = original
            .AddSyntaxTrees(fixedTree, main)
            .AddReferences(MetadataReference.CreateFromFile(typeof(Console).Assembly.Location))
            .WithOptions(original.Options.WithOutputKind(OutputKind.ConsoleApplication));

        var directory = Directory.CreateTempSubdirectory("SplatDI.Getter.");
        try
        {
            var assemblyPath = Path.Combine(directory.FullName, "Getter.dll");
            await using (var image = File.Create(assemblyPath))
            {
                var emit = compilation.Emit(image, cancellationToken: cancellationToken);
                await Assert.That(emit.Success).IsTrue().Because(string.Join("\n", emit.Diagnostics));
            }

            var testAssembly = typeof(AnalyzerTestHelper).Assembly.GetName().Name;
            var runtimeConfig = Path.Combine(AppContext.BaseDirectory, $"{testAssembly}.runtimeconfig.json");
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet") { UseShellExecute = false, RedirectStandardOutput = true };
            start.ArgumentList.Add("exec");
            start.ArgumentList.Add("--runtimeconfig");
            start.ArgumentList.Add(runtimeConfig);
            start.ArgumentList.Add(assemblyPath);
            using var process = Process.Start(start)!;
            var result = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            await Assert.That(result).IsEqualTo(bool.TrueString).Because("the getter must keep its result until the new setter assigns a value");
        }
        finally
        {
            await DeleteGetterDirectoryAsync(directory);
        }
    }

    /// <summary>Removes the fixture once Windows releases its last handle to the assembly.</summary>
    /// <param name="directory">The test-owned temporary directory.</param>
    /// <returns>A task representing the cleanup.</returns>
    private static async Task DeleteGetterDirectoryAsync(DirectoryInfo directory)
    {
        const int RetryIntervalMilliseconds = 50;
        const int CleanupTimeoutSeconds = 5;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(RetryIntervalMilliseconds));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(CleanupTimeoutSeconds));
        await using var stop = timeout.Token.Register(timer.Dispose);
        while (true)
        {
            try
            {
                directory.Delete(recursive: true);
                return;
            }
            catch (Exception exception) when (OperatingSystem.IsWindows() && exception is IOException or UnauthorizedAccessException)
            {
                if (!await timer.WaitForNextTickAsync(CancellationToken.None))
                {
                    throw;
                }
            }
        }
    }

    /// <summary>Creates a CSharpCompilation from source code with necessary references.</summary>
    /// <param name="source">The source code to compile.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The compilation containing the source and the Splat stubs.</returns>
    private static CSharpCompilation CreateCompilation(string source, CancellationToken cancellationToken = default)
    {
        // Add the attribute definitions and SplatRegistrations class so the analyzer can find them
        // Note: Attributes must be at namespace level to match Constants.ConstructorAttribute and Constants.PropertyAttribute
        const string attributeAndExtensionsSource = """
            namespace Splat
            {
                [System.AttributeUsage(System.AttributeTargets.Property)]
                internal sealed class DependencyInjectionPropertyAttribute : System.Attribute
                {
                }

                [System.AttributeUsage(System.AttributeTargets.Constructor)]
                internal sealed class DependencyInjectionConstructorAttribute : System.Attribute
                {
                }

                /// <summary>
                /// Extension methods for the Splat DI source generator.
                /// </summary>
                internal static partial class SplatRegistrations
                {
                    public static void Register<TInterface, TConcrete>() { }
                    public static void Register<TInterface, TConcrete>(string contract) { }
                    public static void RegisterLazySingleton<TInterface, TConcrete>() { }
                    public static void RegisterLazySingleton<TInterface, TConcrete>(System.Threading.LazyThreadSafetyMode mode) { }
                    public static void RegisterLazySingleton<TInterface, TConcrete>(string contract) { }
                    public static void RegisterLazySingleton<TInterface, TConcrete>(string contract, System.Threading.LazyThreadSafetyMode mode) { }
                    public static void Register<T>() { }
                    public static void Register<T>(string contract) { }
                    public static void RegisterLazySingleton<T>() { }
                    public static void RegisterLazySingleton<T>(string contract) { }
                    public static void RegisterConstant<T>(T instance) { }
                    public static void RegisterConstant<T>(T instance, string contract) { }
                }
            }
            """;

        var syntaxTree = CSharpSyntaxTree.ParseText(source, cancellationToken: cancellationToken);
        var attributeTree = CSharpSyntaxTree.ParseText(attributeAndExtensionsSource, cancellationToken: cancellationToken);

        // Get references for the current runtime
        // Add core framework references, plus Splat for testing DI attributes
        var references = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Attribute).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(IReadonlyDependencyResolver).Assembly.Location),
        };

        // Add System.Runtime reference (needed for netstandard2.0 compatibility)
        var systemRuntime = TestUtilities.FindSystemRuntimeAssembly();
        if (systemRuntime is not null)
        {
            references.Add(MetadataReference.CreateFromFile(systemRuntime.Location));
        }

        return CSharpCompilation.Create(
            "TestAssembly",
            [syntaxTree, attributeTree],
            references,
            new(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
    }
}
