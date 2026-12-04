using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Shorthand.UmbracoHelpers.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FriendlyExtensionUsageAnalyzer : DiagnosticAnalyzer {
    public const string DiagnosticId = "SUH0001";
    public const string HelperNameProperty = "HelperName";
    public const string DisableProperty = "build_property.DisableShorthandUmbracoHelpersBannedSymbols";

    internal static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        title: "Use the injectable friendly helper instead of the Umbraco extension method",
        messageFormat: "Use {0}.{1} instead of the static {2}.{1} extension method",
        category: "Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Umbraco's friendly extension methods resolve their services statically, which makes code hard to test. Inject the matching Shorthand.UmbracoHelpers helper interface and call it instead.",
        helpLinkUri: "https://github.com/karl-sjogren/Shorthand.UmbracoHelpers/blob/develop/docs/analyzers/SUH0001.md");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Rule];

    public override void Initialize(AnalysisContext context) {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(OnCompilationStart);
    }

    private static void OnCompilationStart(CompilationStartAnalysisContext context) {
        if(context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(DisableProperty, out var disabled) &&
            string.Equals(disabled.Trim(), "true", StringComparison.OrdinalIgnoreCase)) {
            return;
        }

        var extensionTypes = FriendlyHelperMappings.ResolveExtensionTypes(context.Compilation);
        if(extensionTypes.IsEmpty) {
            return;
        }

        context.RegisterOperationAction(
            operationContext => {
                var invocation = (IInvocationOperation)operationContext.Operation;
                Report(operationContext, invocation.TargetMethod, extensionTypes);
            },
            OperationKind.Invocation);

        context.RegisterOperationAction(
            operationContext => {
                var reference = (IMethodReferenceOperation)operationContext.Operation;
                Report(operationContext, reference.Method, extensionTypes);
            },
            OperationKind.MethodReference);
    }

    private static void Report(
            OperationAnalysisContext context,
            IMethodSymbol method,
            ImmutableDictionary<INamedTypeSymbol, string> extensionTypes) {
        var containingType = (method.ReducedFrom ?? method).ContainingType?.OriginalDefinition;
        if(containingType is null || !extensionTypes.TryGetValue(containingType, out var helperName)) {
            return;
        }

        var properties = ImmutableDictionary<string, string?>.Empty.Add(HelperNameProperty, helperName);
        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            context.Operation.Syntax.GetLocation(),
            properties,
            helperName,
            method.Name,
            containingType.Name));
    }
}
