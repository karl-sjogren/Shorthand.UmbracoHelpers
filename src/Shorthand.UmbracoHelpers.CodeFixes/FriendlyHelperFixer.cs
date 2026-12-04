using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;
using Shorthand.UmbracoHelpers.Analyzers;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Shorthand.UmbracoHelpers.CodeFixes;

/// <summary>
/// Rewrites calls to Umbraco's friendly extension methods into calls on an injected helper
/// interface, injecting the helper into the containing type when needed.
/// </summary>
internal static class FriendlyHelperFixer {
    public static async Task<bool> CanFixAsync(Document document, Diagnostic diagnostic, CancellationToken cancellationToken) {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if(root is null || semanticModel is null) {
            return false;
        }

        var plans = CreatePlans(root, semanticModel, [diagnostic], cancellationToken);
        return plans.Any(plan => plan.Calls.Count > 0);
    }

    public static async Task<Document> FixAsync(Document document, ImmutableArray<Diagnostic> diagnostics, CancellationToken cancellationToken) {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if(root is null || semanticModel is null) {
            return document;
        }

        var plans = CreatePlans(root, semanticModel, diagnostics, cancellationToken);
        if(plans.All(plan => plan.Calls.Count == 0)) {
            return document;
        }

        var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);
        foreach(var plan in plans) {
            ApplyPlan(editor, plan);
        }

        var changed = editor.GetChangedDocument();
        changed = await ImportAdder.AddImportsAsync(changed, Simplifier.AddImportsAnnotation, cancellationToken: cancellationToken).ConfigureAwait(false);
        changed = await Simplifier.ReduceAsync(changed, Simplifier.Annotation, cancellationToken: cancellationToken).ConfigureAwait(false);
        changed = await Formatter.FormatAsync(changed, Formatter.Annotation, cancellationToken: cancellationToken).ConfigureAwait(false);
        return changed;
    }

    private static List<TypePlan> CreatePlans(
            SyntaxNode root,
            SemanticModel semanticModel,
            IEnumerable<Diagnostic> diagnostics,
            CancellationToken cancellationToken) {
        var plans = new Dictionary<TypeDeclarationSyntax, TypePlan>();
        var orderedPlans = new List<TypePlan>();

        foreach(var diagnostic in diagnostics) {
            if(diagnostic.Location.SourceTree != root.SyntaxTree ||
                !diagnostic.Properties.TryGetValue(FriendlyExtensionUsageAnalyzer.HelperNameProperty, out var helperName) ||
                helperName is null) {
                continue;
            }

            var call = TryGetCall(root, semanticModel, diagnostic, helperName, cancellationToken);
            if(call is null) {
                continue;
            }

            if(!plans.TryGetValue(call.TypeDeclaration, out var plan)) {
                var typeSymbol = semanticModel.GetDeclaredSymbol(call.TypeDeclaration, cancellationToken);
                if(typeSymbol is null) {
                    continue;
                }

                plan = new TypePlan(call.TypeDeclaration, typeSymbol);
                plans.Add(call.TypeDeclaration, plan);
                orderedPlans.Add(plan);
            }

            var helper = plan.GetOrCreateHelper(call.HelperType);
            if(helper is null || (call.InInitializer && !helper.IsPrimaryConstructorParameter)) {
                continue;
            }

            if(plan.Calls.All(existing => existing.Invocation != call.Invocation)) {
                plan.Calls.Add(call);
            }
        }

        return orderedPlans;
    }

    private static CallSite? TryGetCall(
            SyntaxNode root,
            SemanticModel semanticModel,
            Diagnostic diagnostic,
            string helperName,
            CancellationToken cancellationToken) {
        var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        var invocation = node.AncestorsAndSelf().OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(candidate => candidate.Span == diagnostic.Location.SourceSpan);
        if(invocation is null) {
            return null;
        }

        var helperType = semanticModel.Compilation.GetTypeByMetadataName(FriendlyHelperMappings.GetHelperMetadataName(helperName));
        if(helperType is null) {
            return null;
        }

        if(semanticModel.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method) {
            return null;
        }

        CallForm form;
        if(method.ReducedFrom is not null) {
            // content.Url() - the receiver must be an ordinary expression we can pass as an argument.
            if(invocation.Expression is not MemberAccessExpressionSyntax { Expression: not BaseExpressionSyntax } ||
                invocation.Expression.IsKind(SyntaxKind.PointerMemberAccessExpression)) {
                return null;
            }

            form = CallForm.Reduced;
        } else if(invocation.Expression is MemberAccessExpressionSyntax or SimpleNameSyntax) {
            form = CallForm.Static;
        } else {
            return null;
        }

        var typeDeclaration = invocation.FirstAncestorOrSelf<TypeDeclarationSyntax>();
        if(typeDeclaration is null || typeDeclaration is InterfaceDeclarationSyntax) {
            return null;
        }

        if(!TryGetInstanceContext(semanticModel, invocation, typeDeclaration, cancellationToken, out var inInitializer)) {
            return null;
        }

        return new CallSite(invocation, form, helperType, typeDeclaration, inInitializer);
    }

    /// <summary>
    /// Checks that the call runs with access to an instance of its containing type.
    /// </summary>
    private static bool TryGetInstanceContext(
            SemanticModel semanticModel,
            InvocationExpressionSyntax invocation,
            TypeDeclarationSyntax typeDeclaration,
            CancellationToken cancellationToken,
            out bool inInitializer) {
        inInitializer = false;

        var typeSymbol = semanticModel.GetDeclaredSymbol(typeDeclaration, cancellationToken);
        var symbol = semanticModel.GetEnclosingSymbol(invocation.SpanStart, cancellationToken);
        while(symbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction }) {
            if(symbol.IsStatic) {
                return false;
            }

            symbol = symbol.ContainingSymbol;
        }

        if(symbol is null || symbol.IsStatic || !SymbolEqualityComparer.Default.Equals(symbol.ContainingType, typeSymbol)) {
            return false;
        }

        // Field and property initializers and constructor initializers cannot use instance members,
        // only primary constructor parameters.
        inInitializer = symbol is IFieldSymbol or IPropertySymbol ||
            invocation.FirstAncestorOrSelf<ConstructorInitializerSyntax>() is not null ||
            invocation.FirstAncestorOrSelf<PrimaryConstructorBaseTypeSyntax>() is not null;

        return true;
    }

    private static void ApplyPlan(DocumentEditor editor, TypePlan plan) {
        foreach(var call in plan.Calls) {
            var helper = plan.Helpers[call.HelperType];
            editor.ReplaceNode(call.Invocation, (current, _) => RewriteCall((InvocationExpressionSyntax)current, call.Form, helper.AccessName));
        }

        var injected = plan.Helpers.Values.Where(helper => helper.Kind != InjectionKind.Existing).ToList();
        if(injected.Count == 0) {
            return;
        }

        var primaryParameters = injected.Where(helper => helper.Kind == InjectionKind.PrimaryConstructorParameter).ToList();
        if(primaryParameters.Count > 0 && plan.Declaration.ParameterList is { } parameterList) {
            editor.ReplaceNode(parameterList, (current, _) =>
                ((ParameterListSyntax)current).AddParameters(primaryParameters.Select(CreateParameter).ToArray()));
        }

        var fields = injected.Where(helper => helper.FieldName is not null).ToList();
        if(fields.Count == 0) {
            return;
        }

        var newMembers = fields.Select(helper => (SyntaxNode)CreateField(helper)).ToList();

        var constructorHelpers = fields.Where(helper => helper.Kind == InjectionKind.ConstructorParameter).ToList();
        if(constructorHelpers.Count > 0 && plan.Constructor is { } constructor) {
            editor.ReplaceNode(constructor, (current, _) => AddToConstructor((ConstructorDeclarationSyntax)current, constructorHelpers));
        }

        var newConstructorHelpers = fields.Where(helper => helper.Kind == InjectionKind.NewConstructor).ToList();
        if(newConstructorHelpers.Count > 0) {
            newMembers.Add(CreateConstructor(plan, newConstructorHelpers));
        }

        var insertIndex = 0;
        for(var i = 0; i < plan.Declaration.Members.Count; i++) {
            if(plan.Declaration.Members[i] is FieldDeclarationSyntax) {
                insertIndex = i + 1;
            }
        }

        editor.InsertMembers(plan.Declaration, insertIndex, newMembers);
    }

    private static ExpressionSyntax RewriteCall(InvocationExpressionSyntax invocation, CallForm form, string accessName) {
        SimpleNameSyntax name;
        var arguments = invocation.ArgumentList.Arguments;

        if(form == CallForm.Reduced) {
            var memberAccess = (MemberAccessExpressionSyntax)invocation.Expression;
            name = memberAccess.Name;
            arguments = arguments.Insert(0, Argument(memberAccess.Expression.WithoutTrivia()));
        } else {
            name = invocation.Expression switch {
                MemberAccessExpressionSyntax memberAccess => memberAccess.Name,
                SimpleNameSyntax simpleName => simpleName,
                _ => throw new InvalidOperationException("Unexpected invocation expression."),
            };
        }

        var target = MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            IdentifierName(accessName),
            name.WithoutTrivia());

        return invocation
            .WithExpression(target.WithTriviaFrom(invocation.Expression))
            .WithArgumentList(invocation.ArgumentList.WithArguments(arguments));
    }

    private static TypeSyntax CreateTypeSyntax(HelperPlan helper) {
        return ParseTypeName($"global::{FriendlyHelperMappings.HelperInterfaceNamespace}.{helper.HelperType.Name}")
            .WithAdditionalAnnotations(Simplifier.Annotation, Simplifier.AddImportsAnnotation);
    }

    private static ParameterSyntax CreateParameter(HelperPlan helper) {
        return Parameter(Identifier(helper.ParameterName))
            .WithType(CreateTypeSyntax(helper))
            .WithAdditionalAnnotations(Formatter.Annotation);
    }

    private static FieldDeclarationSyntax CreateField(HelperPlan helper) {
        return FieldDeclaration(
                VariableDeclaration(CreateTypeSyntax(helper))
                    .AddVariables(VariableDeclarator(helper.FieldName!)))
            .AddModifiers(Token(SyntaxKind.PrivateKeyword), Token(SyntaxKind.ReadOnlyKeyword))
            .WithAdditionalAnnotations(Formatter.Annotation);
    }

    private static StatementSyntax CreateAssignment(HelperPlan helper) {
        return ExpressionStatement(
                AssignmentExpression(
                    SyntaxKind.SimpleAssignmentExpression,
                    IdentifierName(helper.FieldName!),
                    IdentifierName(helper.ParameterName)))
            .WithAdditionalAnnotations(Formatter.Annotation);
    }

    private static ConstructorDeclarationSyntax AddToConstructor(ConstructorDeclarationSyntax constructor, List<HelperPlan> helpers) {
        var newParameters = helpers.Where(helper => !helper.ReusesConstructorParameter).Select(CreateParameter).ToArray();
        if(newParameters.Length > 0) {
            constructor = constructor.AddParameterListParameters(newParameters);
        }

        var assignments = helpers.Select(CreateAssignment).ToList();
        BlockSyntax body;
        if(constructor.Body is { } existingBody) {
            body = existingBody.WithStatements(existingBody.Statements.InsertRange(0, assignments));
        } else if(constructor.ExpressionBody is { } expressionBody) {
            body = Block(assignments.Append(ExpressionStatement(expressionBody.Expression)));
            constructor = constructor
                .WithExpressionBody(null)
                .WithSemicolonToken(default);
        } else {
            return constructor;
        }

        return constructor.WithBody(body).WithAdditionalAnnotations(Formatter.Annotation);
    }

    private static ConstructorDeclarationSyntax CreateConstructor(TypePlan plan, List<HelperPlan> helpers) {
        var accessibility = plan.Symbol.IsAbstract ? SyntaxKind.ProtectedKeyword : SyntaxKind.PublicKeyword;
        return ConstructorDeclaration(plan.Declaration.Identifier.WithoutTrivia())
            .AddModifiers(Token(accessibility))
            .AddParameterListParameters(helpers.Select(CreateParameter).ToArray())
            .WithBody(Block(helpers.Select(CreateAssignment)))
            .WithAdditionalAnnotations(Formatter.Annotation);
    }

    private static string CreateBaseName(INamedTypeSymbol helperType) {
        var name = helperType.Name;
        if(name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1])) {
            name = name.Substring(1);
        }

        return char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    private static string MakeUnique(string name, ISet<string> used) {
        var candidate = name;
        for(var i = 1; used.Contains(candidate); i++) {
            candidate = name + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        used.Add(candidate);
        return candidate;
    }

    private enum CallForm {
        Reduced,
        Static,
    }

    private enum InjectionKind {
        Existing,
        PrimaryConstructorParameter,
        ConstructorParameter,
        NewConstructor,
    }

    private sealed class CallSite(
            InvocationExpressionSyntax invocation,
            CallForm form,
            INamedTypeSymbol helperType,
            TypeDeclarationSyntax typeDeclaration,
            bool inInitializer) {
        public InvocationExpressionSyntax Invocation { get; } = invocation;
        public CallForm Form { get; } = form;
        public INamedTypeSymbol HelperType { get; } = helperType;
        public TypeDeclarationSyntax TypeDeclaration { get; } = typeDeclaration;
        public bool InInitializer { get; } = inInitializer;
    }

    private sealed class HelperPlan(INamedTypeSymbol helperType, InjectionKind kind, string accessName) {
        public INamedTypeSymbol HelperType { get; } = helperType;
        public InjectionKind Kind { get; } = kind;
        public string AccessName { get; } = accessName;
        public string ParameterName { get; init; } = accessName;
        public string? FieldName { get; init; }
        public bool ReusesConstructorParameter { get; init; }
        public bool IsPrimaryConstructorParameter { get; init; }
    }

    private sealed class TypePlan {
        private readonly HashSet<string> _usedMemberNames = new(StringComparer.Ordinal);
        private readonly HashSet<string> _usedParameterNames = new(StringComparer.Ordinal);
        private readonly IMethodSymbol? _primaryConstructor;
        private readonly IMethodSymbol? _constructorSymbol;
        private readonly bool _canInject;

        public TypePlan(TypeDeclarationSyntax declaration, INamedTypeSymbol symbol) {
            Declaration = declaration;
            Symbol = symbol;

            for(var type = symbol; type is not null; type = type.BaseType) {
                foreach(var memberName in type.MemberNames) {
                    _usedMemberNames.Add(memberName);
                }
            }

            var constructors = symbol.InstanceConstructors.Where(constructor => !constructor.IsImplicitlyDeclared).ToList();
            _primaryConstructor = constructors.FirstOrDefault(constructor =>
                constructor.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax() is TypeDeclarationSyntax));

            foreach(var parameter in constructors.SelectMany(constructor => constructor.Parameters)) {
                _usedParameterNames.Add(parameter.Name);
            }

            if(constructors.Count == 1 && _primaryConstructor is null) {
                var reference = constructors[0].DeclaringSyntaxReferences.SingleOrDefault();
                if(reference?.SyntaxTree == declaration.SyntaxTree &&
                    reference.GetSyntax() is ConstructorDeclarationSyntax constructor &&
                    constructor.Parent == declaration) {
                    Constructor = constructor;
                    _constructorSymbol = constructors[0];
                }
            }

            // Only edit declarations in this document, and never add positional record parameters
            // since they change the record's public shape.
            _canInject = constructors.Count switch {
                0 => true,
                1 when _primaryConstructor is not null =>
                    declaration.ParameterList is not null && declaration is not RecordDeclarationSyntax,
                1 => Constructor is not null,
                _ => false,
            };
        }

        public TypeDeclarationSyntax Declaration { get; }
        public INamedTypeSymbol Symbol { get; }
        public ConstructorDeclarationSyntax? Constructor { get; }
        public List<CallSite> Calls { get; } = [];
        public Dictionary<INamedTypeSymbol, HelperPlan> Helpers { get; } = new(SymbolEqualityComparer.Default);

        public HelperPlan? GetOrCreateHelper(INamedTypeSymbol helperType) {
            if(Helpers.TryGetValue(helperType, out var helper)) {
                return helper;
            }

            helper = FindExisting(helperType) ?? CreateInjected(helperType);
            if(helper is not null) {
                Helpers.Add(helperType, helper);
            }

            return helper;
        }

        private HelperPlan? FindExisting(INamedTypeSymbol helperType) {
            if(_primaryConstructor?.Parameters.FirstOrDefault(parameter => IsHelper(parameter.Type, helperType)) is { } primaryParameter) {
                return new HelperPlan(helperType, InjectionKind.Existing, primaryParameter.Name) {
                    IsPrimaryConstructorParameter = true,
                };
            }

            for(var type = Symbol; type is not null; type = type.BaseType) {
                foreach(var member in type.GetMembers()) {
                    if(member.IsStatic || member.IsImplicitlyDeclared ||
                        (!SymbolEqualityComparer.Default.Equals(type, Symbol) && member.DeclaredAccessibility == Accessibility.Private)) {
                        continue;
                    }

                    var memberType = member switch {
                        IFieldSymbol field => field.Type,
                        IPropertySymbol { IsIndexer: false, GetMethod: not null } property => property.Type,
                        _ => null,
                    };

                    if(memberType is not null && IsHelper(memberType, helperType)) {
                        return new HelperPlan(helperType, InjectionKind.Existing, member.Name);
                    }
                }
            }

            return null;
        }

        private HelperPlan? CreateInjected(INamedTypeSymbol helperType) {
            if(!_canInject) {
                return null;
            }

            var baseName = CreateBaseName(helperType);

            if(_primaryConstructor is not null) {
                var used = new HashSet<string>(_usedMemberNames.Concat(_usedParameterNames), StringComparer.Ordinal);
                var parameterName = MakeUnique(baseName, used);
                _usedParameterNames.Add(parameterName);
                return new HelperPlan(helperType, InjectionKind.PrimaryConstructorParameter, parameterName) {
                    IsPrimaryConstructorParameter = true,
                };
            }

            var fieldName = MakeUnique("_" + baseName, _usedMemberNames);

            if(Constructor is not null) {
                var existingParameter = _constructorSymbol?.Parameters.FirstOrDefault(parameter => IsHelper(parameter.Type, helperType));
                return new HelperPlan(helperType, InjectionKind.ConstructorParameter, fieldName) {
                    ParameterName = existingParameter?.Name ?? MakeUnique(baseName, _usedParameterNames),
                    FieldName = fieldName,
                    ReusesConstructorParameter = existingParameter is not null,
                };
            }

            return new HelperPlan(helperType, InjectionKind.NewConstructor, fieldName) {
                ParameterName = MakeUnique(baseName, _usedParameterNames),
                FieldName = fieldName,
            };
        }

        private static bool IsHelper(ITypeSymbol type, INamedTypeSymbol helperType) {
            return SymbolEqualityComparer.Default.Equals(type.WithNullableAnnotation(NullableAnnotation.NotAnnotated), helperType);
        }
    }
}
