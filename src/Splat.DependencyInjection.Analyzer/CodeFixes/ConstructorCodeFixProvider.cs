// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Simplification;

namespace Splat.DependencyInjection.Analyzer.CodeFixes;

/// <summary>Code fix provider that adds [DependencyInjectionConstructor] attribute to a constructor.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ConstructorCodeFixProvider))]
[Shared]
public class ConstructorCodeFixProvider : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds =>
        [SourceGenerator.DiagnosticWarnings.MultipleConstructorNeedAttribute.Id];

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        // This provider is exported for C# only, and C# documents always support syntax trees, so the root is never null.
        var root = (await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false))!;

        var diagnostic = context.Diagnostics[0];

        // Every token found in a syntax tree has a parent node (at least the compilation unit).
        var typeDeclaration = root.FindToken(diagnostic.Location.SourceSpan.Start).Parent!.FirstAncestorOrSelf<TypeDeclarationSyntax>();
        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (typeDeclaration is null || semanticModel?.GetDeclaredSymbol(typeDeclaration, context.CancellationToken) is not INamedTypeSymbol type)
        {
            return;
        }

        var overloadsByParameterCount = new Dictionary<int, int>();
        foreach (var member in type.InstanceConstructors)
        {
            // Only accessible constructors can satisfy the registration. Their declarations can be in another partial file.
            if (member.DeclaredAccessibility < Accessibility.Internal || member.DeclaringSyntaxReferences.IsEmpty)
            {
                continue;
            }

            var declaration = await member.DeclaringSyntaxReferences[0].GetSyntaxAsync(context.CancellationToken).ConfigureAwait(false);
            if (declaration is not ConstructorDeclarationSyntax constructor
                || context.Document.Project.GetDocument(constructor.SyntaxTree) is not { } constructorDocument)
            {
                continue;
            }

            var parameterCount = member.Parameters.Length;
            _ = overloadsByParameterCount.TryGetValue(parameterCount, out var overloadIndex);
            overloadsByParameterCount[parameterCount] = overloadIndex + 1;
            var title = parameterCount == 0
                ? $"Add [{SourceGenerator.Constants.ConstructorAttributeShortName}] to parameterless constructor"
                : $"Add [{SourceGenerator.Constants.ConstructorAttributeShortName}] to constructor with {parameterCount} parameter(s)";

            // BatchFixer matches choices by key. The ordinal distinguishes overloads with the same arity.
            var equivalenceKey = $"{parameterCount}:{overloadIndex}";
            context.RegisterCodeFix(
                CodeAction.Create(
                    title: title,
                    createChangedDocument: c => AddAttributeAsync(constructorDocument, constructor, c),
                    equivalenceKey: equivalenceKey),
                diagnostic);
        }
    }

    /// <summary>Adds the [DependencyInjectionConstructor] attribute to the specified constructor.</summary>
    /// <param name="document">The document containing the constructor.</param>
    /// <param name="constructor">The constructor syntax to add the attribute to.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The modified document with the attribute added.</returns>
    internal static async Task<Document> AddAttributeAsync(
        Document document,
        ConstructorDeclarationSyntax constructor,
        CancellationToken cancellationToken)
    {
        // Only C# documents reach this method, and C# documents always support syntax trees, so the root is never null.
        var root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;

        // A constructor can live in a partial file that does not import Splat.
        var attributeName = SyntaxFactory.ParseName($"global::{SourceGenerator.Constants.NamespaceName}.{SourceGenerator.Constants.ConstructorAttributeShortName}");
        var attribute = SyntaxFactory.Attribute(attributeName.WithAdditionalAnnotations(Simplifier.Annotation));

        // The new attribute list goes first, so it takes the constructor's leading trivia (XML documentation and
        // indentation). Left where it was, the documentation would end up between the attribute lists.
        var attributeList = SyntaxFactory.AttributeList(
            SyntaxFactory.SingletonSeparatedList(attribute))
            .WithLeadingTrivia(constructor.GetLeadingTrivia());

        var withoutTrivia = constructor.WithoutLeadingTrivia();
        var newConstructor = withoutTrivia.WithAttributeLists(withoutTrivia.AttributeLists.Insert(0, attributeList));

        // Replace old constructor with new one
        var newRoot = root.ReplaceNode(constructor, newConstructor);

        return document.WithSyntaxRoot(newRoot);
    }
}
