// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using CsCheck;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Splat.DependencyInjection.Analyzer.Analyzers;
using Splat.DependencyInjection.Analyzer.CodeFixes;

namespace Splat.DependencyInjection.Analyzer.Tests;

/// <summary>Tests the Fix All actions offered by the dependency injection code fixes.</summary>
public class CodeFixProviderTests
{
    /// <summary>The first group outside the starting project.</summary>
    private const int SecondProjectGroup = 2;

    /// <summary>The number of diagnosed members or types in each group.</summary>
    private const int DiagnosticsPerGroup = 2;

    /// <summary>Checks both setter choices in each Fix All scope.</summary>
    /// <param name="scope">The Fix All scope.</param>
    /// <param name="chooseSecondAction">Whether to use the internal setter action.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(FixAllScope.Document, false)]
    [Arguments(FixAllScope.Document, true)]
    [Arguments(FixAllScope.Project, false)]
    [Arguments(FixAllScope.Project, true)]
    [Arguments(FixAllScope.Solution, false)]
    [Arguments(FixAllScope.Solution, true)]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task PropertyFixAll_LeavesOnlyOutOfScopeDiagnostics(FixAllScope scope, bool chooseSecondAction, CancellationToken cancellationToken) =>
        CheckFixAllAsync(new PropertyAnalyzer(), CodeFixTestHelper.GetExportedCodeFixProvider<PropertyCodeFixProvider>(), scope, chooseSecondAction, cancellationToken);

    /// <summary>Checks both constructor choices in each Fix All scope, including constructors in another partial declaration.</summary>
    /// <param name="scope">The Fix All scope.</param>
    /// <param name="chooseSecondAction">Whether to mark the one-parameter constructor.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(FixAllScope.Document, false)]
    [Arguments(FixAllScope.Document, true)]
    [Arguments(FixAllScope.Project, false)]
    [Arguments(FixAllScope.Project, true)]
    [Arguments(FixAllScope.Solution, false)]
    [Arguments(FixAllScope.Solution, true)]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public Task ConstructorFixAll_LeavesOnlyOutOfScopeDiagnostics(FixAllScope scope, bool chooseSecondAction, CancellationToken cancellationToken) =>
        CheckFixAllAsync(new ConstructorAnalyzer(), CodeFixTestHelper.GetExportedCodeFixProvider<ConstructorCodeFixProvider>(), scope, chooseSecondAction, cancellationToken);

    /// <summary>Applies an action twice and checks diagnostics, compilation and the exact text of every document.</summary>
    /// <param name="analyzer">The analyzer that reports diagnostics.</param>
    /// <param name="provider">The provider being tested.</param>
    /// <param name="scope">The Fix All scope.</param>
    /// <param name="chooseSecondAction">Whether to choose the second code action.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static Task CheckFixAllAsync(DiagnosticAnalyzer analyzer, CodeFixProvider provider, FixAllScope scope, bool chooseSecondAction, CancellationToken cancellationToken) =>
        Gen.Select(Gen.Bool, Gen.Int[1, 1000]).Array[3, 5].SampleAsync(
        async groups =>
        {
            using var workspace = new AdhocWorkspace();
            var project = CodeFixTestHelper.AddProject(workspace.CurrentSolution, "First");
            var firstProject = project.Id;
            var expectedTexts = new Dictionary<DocumentId, string>();
            DocumentId? start = null;
            var remaining = 0;
            for (var i = 0; i < groups.Length; i++)
            {
                if (i == SecondProjectGroup)
                {
                    project = CodeFixTestHelper.AddProject(project.Solution, "Second");
                }

                var inScope = scope == FixAllScope.Solution || (scope == FixAllScope.Project && project.Id == firstProject) || i == 0;
                var (isInternal, number) = groups[i];
                var name = $"Service{i}_{number}";
                var source = Sources(name, isInternal, false, false, chooseSecondAction);
                var expected = inScope ? Sources(name, isInternal, provider is PropertyCodeFixProvider, provider is ConstructorCodeFixProvider, chooseSecondAction) : source;
                var document = project.AddDocument($"{name}.cs", source.Primary, filePath: $"{name}.cs");
                var partial = document.Project.AddDocument($"{name}.Nested.cs", source.Nested, filePath: $"{name}.Nested.cs");
                start ??= document.Id;
                expectedTexts.Add(document.Id, expected.Primary);
                expectedTexts.Add(partial.Id, expected.Nested);
                project = partial.Project;
                remaining += inScope ? 0 : DiagnosticsPerGroup;
            }

            var original = project.Solution;
            var diagnostics = await FixAllDiagnostics.CreateAsync(original, analyzer, cancellationToken);
            await Assert.That(diagnostics.Count).IsEqualTo(groups.Length * DiagnosticsPerGroup);
            var startDocument = original.GetDocument(start!)!;
            var firstDiagnostic = (await diagnostics.GetDocumentDiagnosticsAsync(startDocument, cancellationToken)).MinBy(static diagnostic => diagnostic.Location.SourceSpan.Start)!;
            var actions = new List<CodeAction>();
            await provider.RegisterCodeFixesAsync(new(startDocument, firstDiagnostic, (action, _) => actions.Add(action), cancellationToken));
            var equivalenceKey = actions[chooseSecondAction ? 1 : 0].EquivalenceKey;

            var fixedSolution = await ApplyFixAllAsync(startDocument, provider, scope, equivalenceKey, diagnostics, cancellationToken);
            var after = await FixAllDiagnostics.CreateAsync(fixedSolution, analyzer, cancellationToken);
            await Assert.That(after.Count).IsEqualTo(remaining);

            var repeated = await ApplyFixAllAsync(fixedSolution.GetDocument(start!)!, provider, scope, equivalenceKey, after, cancellationToken);
            await Assert.That(repeated.GetChanges(fixedSolution).GetProjectChanges()).IsEmpty();

            foreach (var originalProject in original.Projects)
            {
                foreach (var document in originalProject.Documents)
                {
                    var expected = expectedTexts.TryGetValue(document.Id, out var text) ? text : (await document.GetTextAsync(cancellationToken)).ToString();
                    var actual = await fixedSolution.GetDocument(document.Id)!.GetTextAsync(cancellationToken);
                    await Assert.That(actual.ToString()).IsEqualTo(expected).Because(document.Name);
                }
            }
        },
        iter: 4);

    /// <summary>Creates two diagnosed classes and unrelated code, with the nested class split across files.</summary>
    /// <param name="name">The outer class name.</param>
    /// <param name="isInternal">Whether the first property is internal.</param>
    /// <param name="fixProperties">Whether to render fixed properties.</param>
    /// <param name="fixConstructors">Whether to render fixed constructors.</param>
    /// <param name="chooseSecondAction">Whether to choose the second action.</param>
    /// <returns>The main and nested source files.</returns>
    private static (string Primary, string Nested) Sources(string name, bool isInternal, bool fixProperties, bool fixConstructors, bool chooseSecondAction)
    {
        var access = isInternal ? "internal" : "public";
        var requestedSetter = chooseSecondAction && !isInternal ? "internal set" : "set";
        var requestedInit = chooseSecondAction ? "internal init" : "init";
        var setter = fixProperties ? requestedSetter : "private set";
        var nestedSetter = fixProperties ? requestedInit : "protected init";
        const string Attribute = "[DependencyInjectionConstructor]";
        var marker = fixConstructors ? $"{Attribute}\n    " : string.Empty;
        var markFirst = chooseSecondAction ? string.Empty : marker;
        var markSecond = chooseSecondAction ? marker : string.Empty;
        const string NestedMarker = "[Splat.DependencyInjectionConstructor]\n        ";
        var markNestedFirst = markFirst.Replace($"{Attribute}\n    ", NestedMarker, StringComparison.Ordinal);
        var markNestedSecond = markSecond.Replace($"{Attribute}\n    ", NestedMarker, StringComparison.Ordinal);

        // Match Roslyn's default line endings without normalizing away changes to unrelated text.
        return ($$"""
            using Splat;

            public partial class {{name}}
            {
                // Leave the spacing in this member alone.
                public  int Unrelated( ) =>  {{name.Length}};
                {{markFirst}}public {{name}}() { }
                private {{name}}(int first, int second) { }
                {{markSecond}}internal {{name}}(int value) { }
                public {{name}}(string value) { }

                [DependencyInjectionProperty]
                {{access}} int Value { get; {{setter}}; }

                public partial class Nested
                {
                    private int _value;

                    [DependencyInjectionProperty]
                    public int Value { get => _value; {{nestedSetter}} { _value = value; } }
                }

                public static void Register()
                {
                    SplatRegistrations.Register<{{name}}>();
                    SplatRegistrations.Register<Nested>();
                }
            }
            """.ReplaceLineEndings(), $$"""
            public partial class {{name}}
            {
                public partial class Nested
                {
                    {{markNestedFirst}}internal Nested() { }
                    {{markNestedSecond}}public Nested(string value) { }
                }
            }
            """.ReplaceLineEndings());
    }

    /// <summary>Gets and applies the provider's Fix All action, leaving the solution alone if it has nothing to fix.</summary>
    /// <param name="document">The document where Fix All starts.</param>
    /// <param name="provider">The code fix provider.</param>
    /// <param name="scope">The Fix All scope.</param>
    /// <param name="equivalenceKey">The key of the chosen code action.</param>
    /// <param name="diagnostics">The current diagnostics.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The solution after Fix All.</returns>
    private static async Task<Solution> ApplyFixAllAsync(
        Document document,
        CodeFixProvider provider,
        FixAllScope scope,
        string? equivalenceKey,
        FixAllDiagnostics diagnostics,
        CancellationToken cancellationToken)
    {
        var fixAll = await Assert.That(provider.GetFixAllProvider()).IsNotNull();
        var context = new FixAllContext(document, provider, scope, equivalenceKey, provider.FixableDiagnosticIds, diagnostics, cancellationToken);
        var action = await fixAll.GetFixAsync(context);
        return action is null
            ? document.Project.Solution
            : CodeFixTestHelper.SingleApplyChangesOperation(await action.GetOperationsAsync(cancellationToken)).ChangedSolution;
    }

    /// <summary>Serves real analyzer diagnostics from a snapshot of the test solution.</summary>
    /// <param name="diagnostics">The diagnostics indexed by project.</param>
    /// <param name="count">The number of diagnostics in the solution.</param>
    private sealed class FixAllDiagnostics(Dictionary<ProjectId, System.Collections.Immutable.ImmutableArray<Diagnostic>> diagnostics, int count) : FixAllContext.DiagnosticProvider
    {
        /// <summary>Gets the number of diagnostics in the solution.</summary>
        internal int Count { get; } = count;

        /// <inheritdoc/>
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            var tree = await document.GetSyntaxTreeAsync(cancellationToken);
            return diagnostics[document.Project.Id].Where(diagnostic => diagnostic.Location.SourceTree == tree);
        }

        /// <inheritdoc/>
        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult(diagnostics[project.Id].Where(static diagnostic => !diagnostic.Location.IsInSource));

        /// <inheritdoc/>
        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken) =>
            Task.FromResult<IEnumerable<Diagnostic>>(diagnostics[project.Id]);

        /// <summary>Compiles and analyzes each project in the solution.</summary>
        /// <param name="solution">The solution to analyze.</param>
        /// <param name="analyzer">The analyzer to run.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The collected diagnostics.</returns>
        internal static async Task<FixAllDiagnostics> CreateAsync(Solution solution, DiagnosticAnalyzer analyzer, CancellationToken cancellationToken)
        {
            var byProject = new Dictionary<ProjectId, System.Collections.Immutable.ImmutableArray<Diagnostic>>();
            var count = 0;
            foreach (var project in solution.Projects)
            {
                var compilation = (await project.GetCompilationAsync(cancellationToken))!;
                foreach (var diagnostic in compilation.GetDiagnostics(cancellationToken))
                {
                    await Assert.That(diagnostic.Severity).IsNotEqualTo(DiagnosticSeverity.Error).Because(diagnostic.ToString());
                }

                var entries = await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync(cancellationToken);
                byProject.Add(project.Id, entries);
                count += entries.Length;
            }

            return new(byProject, count);
        }
    }
}
