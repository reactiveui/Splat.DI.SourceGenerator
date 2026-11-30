// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Composition;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Formatting;

namespace Splat.DependencyInjection.Analyzer.CodeFixes;

/// <summary>Code fix provider that fixes property setter accessibility for dependency injection.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(PropertyCodeFixProvider))]
[Shared]
public class PropertyCodeFixProvider : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds =>
        [SourceGenerator.DiagnosticWarnings.PropertyMustPublicBeSettable.Id];

    /// <inheritdoc/>
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc/>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        // This provider is exported for C# only, and C# documents always support syntax trees, so the root is never null.
        var root = (await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false))!;

        var diagnostic = context.Diagnostics[0];

        // Manual ancestor walk to find PropertyDeclarationSyntax
        var node = root.FindToken(diagnostic.Location.SourceSpan.Start).Parent;
        PropertyDeclarationSyntax? propertyDeclaration = null;
        while (node is not null)
        {
            if (node is PropertyDeclarationSyntax pds)
            {
                propertyDeclaration = pds;
                break;
            }

            node = node.Parent;
        }

        if (propertyDeclaration is null)
        {
            return;
        }

        // Offer to add public setter
        context.RegisterCodeFix(
            CodeAction.Create(
                title: Constants.CodeFixAddPublicSetter,
                createChangedDocument: c => AddSetterAsync(context.Document, propertyDeclaration, SyntaxKind.PublicKeyword, c),
                equivalenceKey: Constants.CodeFixAddPublicSetter),
            diagnostic);

        // Offer to add internal setter
        context.RegisterCodeFix(
            CodeAction.Create(
                title: Constants.CodeFixAddInternalSetter,
                createChangedDocument: c => AddSetterAsync(context.Document, propertyDeclaration, SyntaxKind.InternalKeyword, c),
                equivalenceKey: Constants.CodeFixAddInternalSetter),
            diagnostic);
    }

    /// <summary>
    /// Orchestrates adding or updating a property setter with the specified accessibility modifier.
    /// Determines the property shape and delegates to the appropriate transformation method.
    /// </summary>
    /// <param name="document">The document containing the property.</param>
    /// <param name="property">The property syntax to modify.</param>
    /// <param name="accessorModifier">The <see cref="SyntaxKind"/> accessibility modifier for the setter.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The modified document with the updated setter.</returns>
    internal static async Task<Document> AddSetterAsync(
        Document document,
        PropertyDeclarationSyntax property,
        SyntaxKind accessorModifier,
        CancellationToken cancellationToken)
    {
        // Only C# documents reach this method, and C# documents always support syntax trees, so the root is never null.
        var root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;

        var setterModifiers = BuildSetterModifiers(property, accessorModifier);

        if (property.AccessorList is null)
        {
            return await AddComputedSetterAsync(document, root, property, null, setterModifiers, cancellationToken).ConfigureAwait(false);
        }

        // An init accessor is also a setter. Adding another one beside it would not compile.
        AccessorDeclarationSyntax? getter = null;
        foreach (var accessor in property.AccessorList.Accessors)
        {
            if (accessor.Kind() is SyntaxKind.SetAccessorDeclaration or SyntaxKind.InitAccessorDeclaration)
            {
                var updated = UpdateExistingSetterModifiers(property, accessor, setterModifiers);
                return document.WithSyntaxRoot(root.ReplaceNode(property, updated));
            }

            if (accessor.IsKind(SyntaxKind.GetAccessorDeclaration))
            {
                getter = accessor;
            }
        }

        return getter is { Body: not null } or { ExpressionBody: not null }
            ? await AddComputedSetterAsync(document, root, property, getter, setterModifiers, cancellationToken).ConfigureAwait(false)
            : document.WithSyntaxRoot(root.ReplaceNode(property, AddSetterToGetterOnlyProperty(property, setterModifiers)));
    }

    /// <summary>
    /// Builds the setter modifier token list, omitting the modifier if the property already
    /// has the same accessibility (to avoid redundant modifiers like <c>public int Foo { get; public set; }</c>).
    /// </summary>
    /// <param name="property">The property to check modifiers on.</param>
    /// <param name="accessorModifier">The desired accessibility modifier.</param>
    /// <returns>A token list containing the modifier, or an empty list if redundant.</returns>
    internal static SyntaxTokenList BuildSetterModifiers(PropertyDeclarationSyntax property, SyntaxKind accessorModifier)
    {
        var modifiers = property.Modifiers;
        var isInternalProperty = false;
        for (var i = 0; i < modifiers.Count; i++)
        {
            if (modifiers[i].IsKind(accessorModifier))
            {
                return SyntaxFactory.TokenList();
            }

            isInternalProperty |= modifiers[i].IsKind(SyntaxKind.InternalKeyword);
        }

        // An accessor cannot be more accessible than its property (CS0273), so on an internal or protected internal
        // property a public setter can only be the property's own accessibility.
        return accessorModifier == SyntaxKind.PublicKeyword && isInternalProperty
            ? SyntaxFactory.TokenList()
            : SyntaxFactory.TokenList(SyntaxFactory.Token(accessorModifier));
    }

    /// <summary>Makes a computed property return the injected value when assigned, or its original value otherwise.</summary>
    /// <param name="property">The property to update.</param>
    /// <param name="getter">The getter, or null for an expression-bodied property.</param>
    /// <param name="setterModifiers">The modifier tokens for the setter.</param>
    /// <param name="storage">The expression that accesses the backing field.</param>
    /// <returns>The property with the updated accessors.</returns>
    internal static PropertyDeclarationSyntax AddSetterToComputedProperty(
        PropertyDeclarationSyntax property,
        AccessorDeclarationSyntax? getter,
        in SyntaxTokenList setterModifiers,
        string storage)
    {
        getter ??= SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
            .WithExpressionBody(property.ExpressionBody)
            .WithSemicolonToken(property.SemicolonToken.WithoutTrivia());

        var updatedGetter = AddInjectedValueRead(getter, storage);
        var setter = SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration)
            .WithModifiers(setterModifiers)
            .WithExpressionBody(SyntaxFactory.ArrowExpressionClause(SyntaxFactory.ParseExpression($"{storage} = (true, value)")))
            .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
        var accessorList = property.AccessorList is { } existingList
            ? existingList.WithAccessors(existingList.Accessors.Replace(getter, updatedGetter).Add(setter))
            : SyntaxFactory.AccessorList(SyntaxFactory.List(new[] { updatedGetter, setter }));

        return property
            .WithAccessorList(accessorList)
            .WithExpressionBody(null)
            .WithSemicolonToken(default)
            .WithTrailingTrivia(property.GetTrailingTrivia())
            .WithAdditionalAnnotations(Formatter.Annotation);
    }

    /// <summary>Adds a setter accessor to a property that only has a getter.</summary>
    /// <param name="property">The getter-only property.</param>
    /// <param name="setterModifiers">The modifier tokens for the setter.</param>
    /// <returns>The property with the setter added.</returns>
    internal static PropertyDeclarationSyntax AddSetterToGetterOnlyProperty(
        PropertyDeclarationSyntax property,
        in SyntaxTokenList setterModifiers)
    {
        var setter = SyntaxFactory.AccessorDeclaration(
                SyntaxKind.SetAccessorDeclaration)
            .WithModifiers(setterModifiers)
            .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));

        var newAccessorList = property.AccessorList!.AddAccessors(setter);
        return property.WithAccessorList(newAccessorList);
    }

    /// <summary>Updates the accessibility modifiers on an existing setter accessor.</summary>
    /// <param name="property">The property containing the setter.</param>
    /// <param name="existingSetter">The existing setter accessor to update.</param>
    /// <param name="setterModifiers">The new modifier tokens for the setter.</param>
    /// <returns>The property with the updated setter modifiers.</returns>
    internal static PropertyDeclarationSyntax UpdateExistingSetterModifiers(
        PropertyDeclarationSyntax property,
        AccessorDeclarationSyntax existingSetter,
        in SyntaxTokenList setterModifiers)
    {
        var newSetter = existingSetter.WithModifiers(setterModifiers);
        var newAccessorList = property.AccessorList!.ReplaceNode(existingSetter, newSetter);
        return property.WithAccessorList(newAccessorList);
    }

    /// <summary>Adds storage for a computed property's injected value and updates its accessors.</summary>
    /// <param name="document">The document that contains the property.</param>
    /// <param name="root">The document's syntax root.</param>
    /// <param name="property">The computed property.</param>
    /// <param name="getter">The getter, or null for an expression-bodied property.</param>
    /// <param name="setterModifiers">The modifier tokens for the setter.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The updated document.</returns>
    private static async Task<Document> AddComputedSetterAsync(
        Document document,
        SyntaxNode root,
        PropertyDeclarationSyntax property,
        AccessorDeclarationSyntax? getter,
        SyntaxTokenList setterModifiers,
        CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);

        // Roslyn can bind misplaced properties for error recovery, but a backing field is not legal there.
        if (property.Parent is BaseNamespaceDeclarationSyntax
            || (property.Parent is CompilationUnitSyntax && document.SourceCodeKind == SourceCodeKind.Regular)
            || model?.GetDeclaredSymbol(property, cancellationToken) is not IPropertySymbol symbol)
        {
            return document;
        }

        var fieldName = $"_splatValue_{symbol.Name}";
        while (!symbol.ContainingType.GetMembers(fieldName).IsEmpty)
        {
            fieldName = $"_{fieldName}";
        }

        var owner = symbol.IsStatic ? symbol.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) : "this";
        var staticModifier = symbol.IsStatic ? "static " : string.Empty;

        // Keep the original getter until the first assignment. A separate flag allows injecting null or default.
        var field = SyntaxFactory.ParseMemberDeclaration($"private {staticModifier}(bool HasValue, {property.Type} Value) {fieldName};")!
            .WithTrailingTrivia(SyntaxFactory.ElasticLineFeed)
            .WithAdditionalAnnotations(Formatter.Annotation);
        var updated = AddSetterToComputedProperty(property, getter, setterModifiers, $"{owner}.{fieldName}");
        return document.WithSyntaxRoot(root.ReplaceNode(property, [field, updated]));
    }

    /// <summary>Makes a getter return the injected value before evaluating its original code.</summary>
    /// <param name="getter">The getter to update.</param>
    /// <param name="storage">The expression that accesses the backing field.</param>
    /// <returns>The updated getter.</returns>
    private static AccessorDeclarationSyntax AddInjectedValueRead(AccessorDeclarationSyntax getter, string storage)
    {
        var hasValue = SyntaxFactory.ParseExpression($"{storage}.HasValue");
        var value = SyntaxFactory.ParseExpression($"{storage}.Value");
        if (getter.Body is { } body)
        {
            var read = SyntaxFactory.IfStatement(hasValue, SyntaxFactory.Block(SyntaxFactory.ReturnStatement(value)));
            return getter.WithBody(body.WithStatements(body.Statements.Insert(0, read)));
        }

        var expression = getter.ExpressionBody!;
        return getter.WithExpressionBody(expression.WithExpression(SyntaxFactory.ConditionalExpression(hasValue, value, expression.Expression)));
    }
}
